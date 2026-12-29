using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #485: problem records, one issue that may affect several customers, with their linked customer and vendor
/// cases, and the suggestions from <see cref="ProblemSuggestions"/> to accept or dismiss. Problems live in Sync only:
/// nothing here changes a case or sends anything to ServiceNow. Same rights as cases, so CJT can create and update but
/// not delete. Every change is in the audit log.
/// </summary>
[ApiController]
[Route("api/problems")]
[Authorize]
public sealed class ProblemsController(IServiceProvider services) : ControllerBase
{
    public sealed record ProblemInput(
        string? Title, string? Description, string? Status, Guid? OwnerUserId, string? Product, string? RootCause, string? Workaround, List<Guid>? CaseIds = null);

    public sealed record LinkInput(Guid CaseId);

    /// <summary>Link the suggestion's cases to ProblemId, or to a new problem called Title (the suggestion's label when blank).</summary>
    public sealed record AcceptInput(Guid? ProblemId, string? Title);

    private sealed record LinkedCase(
        Guid ProblemId, Guid Id, string? CaseNumber, Guid? AccountId, string? ShortDescription, string State, bool IsActive, bool IsVendorCase, string? VendorName, string? VendorCaseRef);

    private const int MaxText = 8000;
    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
    private ConflictObjectResult NoDatabase() => Conflict(new { error = "Problems need the database." });

    /// <summary>Problems, newest change first; only those linked to a case, or affecting a customer, when given.</summary>
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<IActionResult> List([FromQuery] Guid? caseId, [FromQuery] Guid? accountId, CancellationToken ct)
    {
        if (Db is not { } db) return Ok(Array.Empty<object>());
        var query = db.Problems.AsNoTracking().Where(p => p.ArchivedAt == null);
        if (caseId is Guid c) query = query.Where(p => db.ProblemCases.Any(l => l.ProblemId == p.Id && l.CaseId == c));
        if (accountId is Guid a)
            query = query.Where(p => db.ProblemCases.Any(l => l.ProblemId == p.Id
                && db.Cases.Any(x => x.Id == l.CaseId && x.AccountId == a && !x.IsVendorCase && x.ArchivedAt == null)));
        var problems = await query.OrderByDescending(p => p.UpdatedAt).ToListAsync(ct);
        var links = await LinkedCasesAsync(db, problems.Select(p => p.Id).ToList(), ct);
        var owners = await UserNamesAsync(db, problems.Select(p => p.OwnerUserId), ct);
        return Ok(problems.Select(p =>
        {
            var mine = links.Where(l => l.ProblemId == p.Id).ToList();
            return new
            {
                id = p.Id,
                title = p.Title,
                status = p.Status,
                product = p.Product,
                ownerUserId = p.OwnerUserId,
                ownerName = p.OwnerUserId is Guid o ? owners.GetValueOrDefault(o) : null,
                caseCount = mine.Count(l => !l.IsVendorCase),
                vendorCaseCount = mine.Count(l => l.IsVendorCase),
                customerCount = mine.Where(l => !l.IsVendorCase && l.AccountId != null).Select(l => l.AccountId).Distinct().Count(),
                updatedAt = p.UpdatedAt,
            };
        }));
    }

    [HttpGet("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        if (Db is not { } db) return NotFound();
        var problem = await db.Problems.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.ArchivedAt == null, ct);
        return problem is null ? NotFound() : Ok(await DetailAsync(db, problem, ct));
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<IActionResult> Create([FromBody] ProblemInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (await ValidateAsync(db, input, null, ct) is { } error) return BadRequest(new { error });
        var caseIds = input.CaseIds?.Distinct().ToList() ?? [];
        if (await MissingCaseAsync(db, caseIds, ct)) return BadRequest(new { error = "One of the cases wasn't found." });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var problem = new SamProblem { Id = Guid.NewGuid(), CreatedAt = now, CreatedByUserId = actorId };
        Apply(problem, input, actorId, now);
        db.Problems.Add(problem);
        Audit(db, actorId, "ProblemCreated", problem.Id, Fields(problem), now);
        Link(db, problem.Id, caseIds, actorId, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, problem, ct));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<IActionResult> Update(Guid id, [FromBody] ProblemInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var problem = await db.Problems.FirstOrDefaultAsync(p => p.Id == id && p.ArchivedAt == null, ct);
        if (problem is null) return NotFound();
        if (await ValidateAsync(db, input, problem.OwnerUserId, ct) is { } error) return BadRequest(new { error });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var before = Fields(problem);
        Apply(problem, input, actorId, now);
        Audit(db, actorId, "ProblemUpdated", problem.Id, new { before, after = Fields(problem) }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, problem, ct));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CasesDelete)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var problem = await db.Problems.FirstOrDefaultAsync(p => p.Id == id && p.ArchivedAt == null, ct);
        if (problem is null) return NotFound();
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        problem.ArchivedAt = problem.UpdatedAt = now;
        problem.UpdatedByUserId = actorId;
        Audit(db, actorId, "ProblemDeleted", problem.Id, new { problem.Title }, now);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/cases")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<IActionResult> LinkCase(Guid id, [FromBody] LinkInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var problem = await db.Problems.FirstOrDefaultAsync(p => p.Id == id && p.ArchivedAt == null, ct);
        if (problem is null) return NotFound();
        if (await MissingCaseAsync(db, [input.CaseId], ct)) return BadRequest(new { error = "The case wasn't found." });
        if (!await db.ProblemCases.AnyAsync(l => l.ProblemId == id && l.CaseId == input.CaseId, ct))
        {
            var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
            Link(db, id, [input.CaseId], actorId, now);
            Touch(problem, actorId, now);
            await db.SaveChangesAsync(ct);
        }
        return Ok(await DetailAsync(db, problem, ct));
    }

    // Removing a link is a delete, so CJT can't (owner decision: CJT never delete)
    [HttpDelete("{id:guid}/cases/{caseId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.CasesDelete)]
    public async Task<IActionResult> UnlinkCase(Guid id, Guid caseId, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var problem = await db.Problems.FirstOrDefaultAsync(p => p.Id == id && p.ArchivedAt == null, ct);
        var link = await db.ProblemCases.FirstOrDefaultAsync(l => l.ProblemId == id && l.CaseId == caseId, ct);
        if (problem is null || link is null) return NotFound();
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        db.ProblemCases.Remove(link);
        Touch(problem, actorId, now);
        Audit(db, actorId, "ProblemCaseUnlinked", id, new { caseId }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, problem, ct));
    }

    /// <summary>
    /// The open suggestions with their cases, biggest spread of customers first. With a case, only the problems that
    /// case looks like. Every role that can read cases reads all of them, so the customer counts show nothing new.
    /// </summary>
    [HttpGet("suggestions")]
    [Authorize(Policy = AuthorizationPolicies.CasesRead)]
    public async Task<IActionResult> Suggestions([FromQuery] Guid? caseId, CancellationToken ct)
    {
        if (Db is not { } db) return Ok(Array.Empty<object>());
        var open = await db.ProblemSuggestions.AsNoTracking().Where(s => s.Status == "Open").ToListAsync(ct);
        var idsOf = open.ToDictionary(s => s.Id, s => CaseIds(s.CaseIdsJson));
        if (caseId is Guid wanted)
            open = open.Where(s => s.ProblemId != null && idsOf[s.Id].Contains(wanted)).ToList();
        var problemIds = open.Select(s => s.ProblemId).OfType<Guid>().Distinct().ToList();
        var titles = await db.Problems.AsNoTracking().Where(p => problemIds.Contains(p.Id) && p.ArchivedAt == null)
            .ToDictionaryAsync(p => p.Id, p => p.Title, ct);
        var linked = await LinkedCasesAsync(db, problemIds, ct);
        var allIds = idsOf.Values.SelectMany(x => x).Distinct().ToList();
        var cases = await db.Cases.AsNoTracking().Where(c => allIds.Contains(c.Id) && c.ArchivedAt == null)
            .Select(c => new { c.Id, c.CaseNumber, c.AccountId, c.ShortDescription, c.Category, c.Subcategory, c.OpenedAt })
            .ToDictionaryAsync(c => c.Id, ct);
        var accounts = await AccountNamesAsync(db, cases.Values.Select(c => c.AccountId), ct);
        return Ok(open.Select(s =>
            {
                var mine = idsOf[s.Id].Where(cases.ContainsKey).Select(i => cases[i]).OrderBy(c => c.OpenedAt).ToList();
                // A link to a problem: gone once the case is linked or the problem deleted
                var forProblem = s.ProblemId is Guid p && titles.ContainsKey(p);
                if (s.ProblemId is Guid pid) mine = forProblem ? mine.Where(c => !linked.Any(l => l.ProblemId == pid && l.Id == c.Id)).ToList() : [];
                return new
                {
                    id = s.Id,
                    rule = s.Rule,
                    label = forProblem ? titles[s.ProblemId!.Value] : s.Label,
                    problemId = s.ProblemId,
                    alsoSeenAt = linked.Where(l => l.ProblemId == s.ProblemId && !l.IsVendorCase && l.AccountId != null && !mine.Any(c => c.AccountId == l.AccountId))
                        .Select(l => l.AccountId).Distinct().Count(),
                    createdAt = s.CreatedAt,
                    customerCount = mine.Select(c => c.AccountId).Distinct().Count(),
                    cases = mine.Select(c => new
                    {
                        id = c.Id,
                        caseNumber = c.CaseNumber,
                        accountId = c.AccountId,
                        accountName = c.AccountId is Guid a ? accounts.GetValueOrDefault(a) : null,
                        shortDescription = c.ShortDescription,
                    }),
                };
            })
            .Where(s => s.problemId == null ? s.customerCount >= 2 : s.customerCount >= 1)
            .OrderByDescending(s => s.customerCount).ThenByDescending(s => s.createdAt));
    }

    /// <summary>Runs the suggestion rules now, as the automation engine does on its schedule.</summary>
    [HttpPost("suggestions/refresh")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var (open, added) = await ProblemSuggestions.RefreshAsync(db, DateTimeOffset.UtcNow, ct);
        return Ok(new { open, added });
    }

    [HttpPost("suggestions/{id:guid}/accept")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<IActionResult> Accept(Guid id, [FromBody] AcceptInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var suggestion = await db.ProblemSuggestions.FirstOrDefaultAsync(s => s.Id == id && s.Status == "Open", ct);
        if (suggestion is null) return NotFound();
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);

        SamProblem? problem;
        if ((input.ProblemId ?? suggestion.ProblemId) is Guid pid)
        {
            problem = await db.Problems.FirstOrDefaultAsync(p => p.Id == pid && p.ArchivedAt == null, ct);
            if (problem is null) return BadRequest(new { error = "That problem wasn't found." });
            Touch(problem, actorId, now);
        }
        else
        {
            var title = string.IsNullOrWhiteSpace(input.Title) ? suggestion.Label : input.Title.Trim();
            if (title.Length is 0 or > 200) return BadRequest(new { error = "Give the problem a title of 200 characters or fewer." });
            problem = new SamProblem { Id = Guid.NewGuid(), Title = title, CreatedAt = now, CreatedByUserId = actorId, UpdatedAt = now, UpdatedByUserId = actorId };
            db.Problems.Add(problem);
            Audit(db, actorId, "ProblemCreated", problem.Id, Fields(problem), now);
        }

        var ids = CaseIds(suggestion.CaseIdsJson);
        var present = await db.Cases.Where(c => ids.Contains(c.Id) && c.ArchivedAt == null).Select(c => c.Id).ToListAsync(ct);
        var linked = await db.ProblemCases.Where(l => l.ProblemId == problem.Id).Select(l => l.CaseId).ToListAsync(ct);
        Link(db, problem.Id, present.Except(linked).ToList(), actorId, now);
        suggestion.Status = "Accepted";
        suggestion.ProblemId = problem.Id;
        suggestion.DecidedAt = now;
        suggestion.DecidedByUserId = actorId;
        Audit(db, actorId, "ProblemSuggestionAccepted", problem.Id, new { suggestionId = id, suggestion.Rule, suggestion.Label }, now);
        await db.SaveChangesAsync(ct);
        return Ok(new { problemId = problem.Id });
    }

    [HttpPost("suggestions/{id:guid}/dismiss")]
    [Authorize(Policy = AuthorizationPolicies.CasesWrite)]
    public async Task<IActionResult> Dismiss(Guid id, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var suggestion = await db.ProblemSuggestions.FirstOrDefaultAsync(s => s.Id == id && s.Status == "Open", ct);
        if (suggestion is null) return NotFound();
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        suggestion.Status = "Dismissed";
        suggestion.DecidedAt = now;
        suggestion.DecidedByUserId = actorId;
        Audit(db, actorId, "ProblemSuggestionDismissed", null, new { suggestionId = id, suggestion.Rule, suggestion.Label }, now, "problem_suggestions");
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static async Task<string?> ValidateAsync(SamSyncDbContext db, ProblemInput input, Guid? savedOwner, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 200) return "Give the problem a title of 200 characters or fewer.";
        if (input.Status is not null && !SamProblem.Statuses.Contains(input.Status)) return $"Status must be one of: {string.Join(", ", SamProblem.Statuses)}.";
        if (input.Product is { Length: > 200 }) return "The product or platform must be 200 characters or fewer.";
        if (new[] { input.Description, input.RootCause, input.Workaround }.Any(t => t is { Length: > MaxText }))
            return $"The description, root cause and workaround must each be {MaxText} characters or fewer.";
        if (input.OwnerUserId is Guid owner)
        {
            var person = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == owner, ct);
            if (person is null) return "The owner wasn't found.";
            if (owner != savedOwner && !TeamWork.Allows(person.TeamName, TeamWork.Problems)) return "The owner's team doesn't own problems.";
        }
        return null;
    }

    private static void Apply(SamProblem p, ProblemInput input, Guid? actorId, DateTimeOffset now)
    {
        p.Title = input.Title!.Trim();
        p.Description = input.Description?.Trim() ?? string.Empty;
        p.Status = input.Status ?? p.Status;
        p.ResolvedAt = p.Status == "Resolved" ? p.ResolvedAt ?? now : null;
        p.OwnerUserId = input.OwnerUserId;
        p.Product = string.IsNullOrWhiteSpace(input.Product) ? null : input.Product.Trim();
        p.RootCause = input.RootCause?.Trim() ?? string.Empty;
        p.Workaround = input.Workaround?.Trim() ?? string.Empty;
        Touch(p, actorId, now);
    }

    private static void Touch(SamProblem p, Guid? actorId, DateTimeOffset now)
    {
        p.UpdatedAt = now;
        p.UpdatedByUserId = actorId;
    }

    private static object Fields(SamProblem p) => new { p.Title, p.Description, p.Status, p.OwnerUserId, p.Product, p.RootCause, p.Workaround };

    private void Link(SamSyncDbContext db, Guid problemId, IReadOnlyList<Guid> caseIds, Guid? actorId, DateTimeOffset now)
    {
        foreach (var caseId in caseIds)
        {
            db.ProblemCases.Add(new SamProblemCase { ProblemId = problemId, CaseId = caseId, LinkedAt = now, LinkedByUserId = actorId });
            Audit(db, actorId, "ProblemCaseLinked", problemId, new { caseId }, now);
        }
    }

    private static async Task<bool> MissingCaseAsync(SamSyncDbContext db, IReadOnlyList<Guid> ids, CancellationToken ct)
        => ids.Count > 0 && await db.Cases.CountAsync(c => ids.Contains(c.Id) && c.ArchivedAt == null, ct) != ids.Count;

    private async Task<Guid?> ActorIdAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var email = ActorEmail;
        return email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }

    private void Audit(SamSyncDbContext db, Guid? actorId, string action, Guid? entityId, object diff, DateTimeOffset now, string table = "problems")
        => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = "samsync",
            EntityTable = table,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail = ActorEmail, data = diff }, JsonSerializerOptions.Web),
            OccurredAt = now,
        });

    private static List<Guid> CaseIds(string json)
    {
        try { return JsonSerializer.Deserialize<List<Guid>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    private static async Task<List<LinkedCase>> LinkedCasesAsync(SamSyncDbContext db, List<Guid> problemIds, CancellationToken ct)
        => await (from l in db.ProblemCases.AsNoTracking()
                  join c in db.Cases.AsNoTracking() on l.CaseId equals c.Id
                  where problemIds.Contains(l.ProblemId) && c.ArchivedAt == null
                  select new LinkedCase(l.ProblemId, c.Id, c.CaseNumber, c.AccountId, c.ShortDescription, c.State, c.IsActive, c.IsVendorCase, c.VendorName, c.VendorCaseRef))
            .ToListAsync(ct);

    private static async Task<Dictionary<Guid, string>> UserNamesAsync(SamSyncDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    private static async Task<Dictionary<Guid, string>> AccountNamesAsync(SamSyncDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return await db.Accounts.AsNoTracking().Where(a => list.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
    }

    private static async Task<object> DetailAsync(SamSyncDbContext db, SamProblem p, CancellationToken ct)
    {
        var links = await LinkedCasesAsync(db, [p.Id], ct);
        var accounts = await AccountNamesAsync(db, links.Select(l => l.AccountId), ct);
        var owners = await UserNamesAsync(db, [p.OwnerUserId], ct);
        object Row(LinkedCase l) => new
        {
            id = l.Id,
            caseNumber = l.CaseNumber,
            accountId = l.AccountId,
            accountName = l.AccountId is Guid a ? accounts.GetValueOrDefault(a) : null,
            shortDescription = l.ShortDescription,
            state = l.State,
            isActive = l.IsActive,
            vendorName = l.VendorName,
            vendorCaseRef = l.VendorCaseRef,
        };
        return new
        {
            id = p.Id,
            title = p.Title,
            description = p.Description,
            status = p.Status,
            ownerUserId = p.OwnerUserId,
            ownerName = p.OwnerUserId is Guid o ? owners.GetValueOrDefault(o) : null,
            product = p.Product,
            rootCause = p.RootCause,
            workaround = p.Workaround,
            createdAt = p.CreatedAt,
            updatedAt = p.UpdatedAt,
            cases = links.Where(l => !l.IsVendorCase).OrderBy(l => l.CaseNumber).Select(Row),
            vendorCases = links.Where(l => l.IsVendorCase).OrderBy(l => l.CaseNumber).Select(Row),
            // Affected customers come from the linked customer cases, never typed in
            customers = links.Where(l => !l.IsVendorCase && l.AccountId != null).GroupBy(l => l.AccountId!.Value)
                .Select(g => new { id = g.Key, name = accounts.GetValueOrDefault(g.Key), caseCount = g.Count() })
                .OrderBy(c => c.name),
        };
    }
}
