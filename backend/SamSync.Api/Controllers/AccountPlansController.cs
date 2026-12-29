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
/// Issue #179: each account's plan (goals, objectives, risks, opportunities and key stakeholders, each with an owner and a
/// review date) and its QBR cadence, plus what is overdue for Home and the Accounts filter. Account rights: CJT can add and
/// change but not delete. Owners must be people who can be assigned work (#486). Every change is in the audit log.
/// </summary>
[ApiController]
[Route("api/account-plans")]
[Authorize]
public sealed class AccountPlansController(IServiceProvider services) : ControllerBase
{
    public sealed record PlanInput(int? QbrCadenceMonths, Guid? QbrOwnerUserId);

    public sealed record ItemInput(string? Kind, string? Title, string? Notes, Guid? OwnerUserId, DateOnly? ReviewDate, Guid? ConsultancyProjectId);

    private const int MaxNotes = 4000;
    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
    private static DateOnly Today => LondonClock.Today();
    private ConflictObjectResult NoDatabase() => Conflict(new { error = "Account plans need the database." });

    /// <summary>Overdue QBRs and plan reviews; only the signed-in person's with mine=true (Home).</summary>
    [HttpGet("overdue")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Overdue([FromQuery] bool mine, CancellationToken ct)
    {
        if (Db is not { } db) return Ok(Array.Empty<object>());
        Guid? owner = null;
        if (mine)
        {
            owner = await ActorIdAsync(db, ct);
            if (owner is null) return Ok(Array.Empty<object>());
        }
        var rows = await AccountPlans.OverdueAsync(db, Today, owner, ct);
        var names = await UserNamesAsync(db, rows.Select(r => r.OwnerUserId), ct);
        return Ok(rows.Select(r => new
        {
            accountId = r.AccountId,
            accountName = r.AccountName,
            kind = r.Kind,
            itemId = r.ItemId,
            title = r.Title,
            ownerUserId = r.OwnerUserId,
            ownerName = r.OwnerUserId is Guid o ? names.GetValueOrDefault(o) : null,
            dueDate = r.DueDate,
        }));
    }

    [HttpGet("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Get(Guid accountId, CancellationToken ct)
    {
        if (Db is not { } db) return NotFound();
        if (!await AccountExistsAsync(db, accountId, ct)) return NotFound();
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpPut("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> UpdatePlan(Guid accountId, [FromBody] PlanInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (!await AccountExistsAsync(db, accountId, ct)) return NotFound();
        if (input.QbrCadenceMonths is < 1 or > 24) return BadRequest(new { error = "The QBR cadence must be between 1 and 24 months." });
        var plan = await db.AccountPlans.FirstOrDefaultAsync(p => p.AccountId == accountId, ct);
        if (await OwnerErrorAsync(db, input.QbrOwnerUserId, plan?.QbrOwnerUserId, ct) is { } error) return BadRequest(new { error });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        object? before = plan is null ? null : PlanFields(plan);
        if (plan is null)
        {
            plan = new SamAccountPlan { AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
            db.AccountPlans.Add(plan);
        }
        // With no QBR yet, the first is due a cadence after it was set
        if (plan.QbrCadenceMonths != input.QbrCadenceMonths) plan.QbrCadenceSetOn = input.QbrCadenceMonths is null ? null : Today;
        plan.QbrCadenceMonths = input.QbrCadenceMonths;
        plan.QbrOwnerUserId = input.QbrOwnerUserId;
        plan.UpdatedAt = now;
        plan.UpdatedByUserId = actorId;
        Audit(db, actorId, "AccountPlanUpdated", "account_plans", accountId, new { before, after = PlanFields(plan) }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpPost("{accountId:guid}/items")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> CreateItem(Guid accountId, [FromBody] ItemInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (!await AccountExistsAsync(db, accountId, ct)) return NotFound();
        if (await ItemErrorAsync(db, accountId, input, null, ct) is { } error) return BadRequest(new { error });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var item = new SamAccountPlanItem { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
        Apply(item, input, actorId, now);
        db.AccountPlanItems.Add(item);
        Audit(db, actorId, "AccountPlanItemCreated", "account_plan_items", item.Id, new { accountId, after = ItemFields(item) }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpPut("{accountId:guid}/items/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> UpdateItem(Guid accountId, Guid id, [FromBody] ItemInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var item = await db.AccountPlanItems.FirstOrDefaultAsync(i => i.Id == id && i.AccountId == accountId && i.ArchivedAt == null, ct);
        if (item is null) return NotFound();
        if (await ItemErrorAsync(db, accountId, input, item, ct) is { } error) return BadRequest(new { error });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var before = ItemFields(item);
        Apply(item, input, actorId, now);
        Audit(db, actorId, "AccountPlanItemUpdated", "account_plan_items", item.Id, new { accountId, before, after = ItemFields(item) }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpDelete("{accountId:guid}/items/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsDelete)]
    public async Task<IActionResult> DeleteItem(Guid accountId, Guid id, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var item = await db.AccountPlanItems.FirstOrDefaultAsync(i => i.Id == id && i.AccountId == accountId && i.ArchivedAt == null, ct);
        if (item is null) return NotFound();
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        item.ArchivedAt = item.UpdatedAt = now;
        item.UpdatedByUserId = actorId;
        Audit(db, actorId, "AccountPlanItemDeleted", "account_plan_items", item.Id, new { accountId, before = ItemFields(item) }, now);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static async Task<string?> ItemErrorAsync(SamSyncDbContext db, Guid accountId, ItemInput input, SamAccountPlanItem? saved, CancellationToken ct)
    {
        if (input.Kind is null || !SamAccountPlanItem.Kinds.Contains(input.Kind)) return $"Kind must be one of: {string.Join(", ", SamAccountPlanItem.Kinds)}.";
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 200) return "Give it a title of 200 characters or fewer.";
        if (input.Notes is { Length: > MaxNotes }) return $"Notes must be {MaxNotes} characters or fewer.";
        if (input.ConsultancyProjectId is Guid project && project != saved?.ConsultancyProjectId
            && !await db.ConsultancyProjects.AnyAsync(p => p.Id == project && p.AccountId == accountId, ct))
            return "That consultancy project wasn't found for this customer.";
        return await OwnerErrorAsync(db, input.OwnerUserId, saved?.OwnerUserId, ct);
    }

    // Issue #486: someone who can be assigned work; the one already saved may stay even if they no longer can
    private static async Task<string?> OwnerErrorAsync(SamSyncDbContext db, Guid? owner, Guid? saved, CancellationToken ct)
        => owner is Guid o && o != saved
           && !(await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == o && u.IsActive && u.ArchivedAt == null && u.CanBeAssigned, ct) is { } person
                && TeamWork.Allows(person.TeamName, TeamWork.AccountPlans))
            ? "The owner must be someone who can be assigned work."
            : null;

    private static void Apply(SamAccountPlanItem item, ItemInput input, Guid? actorId, DateTimeOffset now)
    {
        item.Kind = input.Kind!;
        item.Title = input.Title!.Trim();
        item.Notes = input.Notes?.Trim() ?? string.Empty;
        item.OwnerUserId = input.OwnerUserId;
        item.ReviewDate = input.ReviewDate;
        item.ConsultancyProjectId = input.ConsultancyProjectId;
        item.UpdatedAt = now;
        item.UpdatedByUserId = actorId;
    }

    private static object PlanFields(SamAccountPlan p) => new { p.QbrCadenceMonths, p.QbrOwnerUserId };

    private static object ItemFields(SamAccountPlanItem i) => new { i.Kind, i.Title, i.Notes, i.OwnerUserId, i.ReviewDate, i.ConsultancyProjectId };

    private static Task<bool> AccountExistsAsync(SamSyncDbContext db, Guid accountId, CancellationToken ct)
        => db.Accounts.AnyAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);

    private async Task<Guid?> ActorIdAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var email = ActorEmail;
        return email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }

    private void Audit(SamSyncDbContext db, Guid? actorId, string action, string table, Guid entityId, object diff, DateTimeOffset now)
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

    private static async Task<Dictionary<Guid, string>> UserNamesAsync(SamSyncDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    private static async Task<object> DetailAsync(SamSyncDbContext db, Guid accountId, CancellationToken ct)
    {
        var today = Today;
        var plan = await db.AccountPlans.AsNoTracking().FirstOrDefaultAsync(p => p.AccountId == accountId, ct);
        var items = await db.AccountPlanItems.AsNoTracking().Where(i => i.AccountId == accountId && i.ArchivedAt == null)
            .OrderBy(i => i.Kind).ThenBy(i => i.ReviewDate == null).ThenBy(i => i.ReviewDate).ThenBy(i => i.Title).ToListAsync(ct);
        var last = (await AccountPlans.LastQbrsAsync(db, [accountId], today, ct)).TryGetValue(accountId, out var d) ? d : (DateOnly?)null;
        var next = AccountPlans.NextQbrDue(last, plan?.QbrCadenceSetOn, plan?.QbrCadenceMonths);
        var names = await UserNamesAsync(db, items.Select(i => i.OwnerUserId).Append(plan?.QbrOwnerUserId), ct);
        var projectIds = items.Select(i => i.ConsultancyProjectId).OfType<Guid>().ToList();
        var projects = await db.ConsultancyProjects.AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.ProjectName, ct);
        return new
        {
            accountId,
            qbrCadenceMonths = plan?.QbrCadenceMonths,
            qbrOwnerUserId = plan?.QbrOwnerUserId,
            qbrOwnerName = plan?.QbrOwnerUserId is Guid o ? names.GetValueOrDefault(o) : null,
            lastQbr = last,
            nextQbrDue = next,
            qbrOverdue = AccountPlans.IsOverdue(next, today),
            items = items.Select(i => new
            {
                id = i.Id,
                kind = i.Kind,
                title = i.Title,
                notes = i.Notes,
                ownerUserId = i.OwnerUserId,
                ownerName = i.OwnerUserId is Guid io ? names.GetValueOrDefault(io) : null,
                reviewDate = i.ReviewDate,
                reviewOverdue = AccountPlans.IsOverdue(i.ReviewDate, today),
                consultancyProjectId = i.ConsultancyProjectId,
                consultancyProjectName = i.ConsultancyProjectId is Guid p ? projects.GetValueOrDefault(p) : null,
            }),
        };
    }
}
