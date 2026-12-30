using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Services;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.Documents;

namespace SamSync.Api.Controllers;

/// <summary>
/// What a customer agreed to in a project's statement of work, and its history (db/141). Lines can be added and nothing else:
/// there is no way here to change or delete one, and the database refuses it too. A mistake is put right with a "Taken back"
/// line that says why. ORBIT reads the same lines and compares them with what Snow Atlas says is there.
/// On a project that requires a SOW, the same lines make its tasks (SowRules).
/// </summary>
[ApiController]
[Route("api/consultancy/{projectId:guid}/sow")]
[Authorize]
[SowRefusals]
public sealed class SowController(IServiceProvider services) : ControllerBase
{
    public sealed record LineInput(string? Kind, string? ItemType, string? Item, int? Quantity, string? Reason, DateOnly? HappenedOn, Guid? AgreedByContactId, Guid? TakesBackId, decimal? Hours = null);
    public sealed record AddInput(LineInput[]? Lines);
    public sealed record OverrideInput(string? Reason);

    public const string LockedError = "Work has started, so start a new SOW version to change it.";
    public const string SignNeedsItem = "Add what they agreed to before marking the SOW as signed.";

    private const int MaxItem = 200, MaxReason = 500, MaxLines = 100, MaxQuantity = 10_000_000;
    private static readonly string[] WholeSow = [SamSowLine.Signed, SamSowLine.SignedOff, SamSowLine.TakenBack];
    // These are only worth keeping when they say who at the customer agreed
    private static readonly string[] NeedsContact = [SamSowLine.Signed, SamSowLine.Added, SamSowLine.LeftOut, SamSowLine.SignedOff];
    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    /// <summary>Lines that still count: not a "Taken back" line, and not one that was taken back.</summary>
    public static List<SamSowLine> Live(IReadOnlyCollection<SamSowLine> lines) => SowRules.Live(lines);

    private static bool SameItem(SamSowLine a, SamSowLine b) => a.ItemType == b.ItemType && string.Equals(a.Item, b.Item, StringComparison.OrdinalIgnoreCase);

    /// <summary>What's wrong with a new line, given everything already in its version. Null when it's fine. Where the SOW is
    /// required, what was agreed can be written down before it's signed.</summary>
    public static string? Problem(SamSowLine n, IReadOnlyCollection<SamSowLine> all, DateOnly today, bool required = false)
    {
        var live = Live(all);
        if (!SamSowLine.Kinds.Contains(n.Kind)) return "Say what happened: Signed, Agreed, Added, Left out, Not included, Signed off or Taken back.";
        if (n.HappenedOn == default || n.HappenedOn > today) return "Give the day it happened, today or earlier.";
        if (n.Reason.Length > MaxReason) return $"The reason must be {MaxReason} characters or fewer.";
        if (n.Item.Length > MaxItem) return $"A name must be {MaxItem} characters or fewer.";
        if (NeedsContact.Contains(n.Kind) && n.AgreedByContactId is null) return "Pick which of the customer's contacts agreed it.";
        if (n.Kind == SamSowLine.TakenBack)
        {
            if (n.Reason.Length == 0) return "Say why it's being taken back.";
            if (live.FirstOrDefault(l => l.Id == n.TakesBackId) is not { } was) return "That line isn't there, or was already taken back.";
            // Otherwise the rest would belong to a SOW nobody signed
            if (was.Kind != SamSowLine.Signed) return null;
            if (!required) return live.Count > 1 ? "Take back the other lines first." : null;
            return live.Any(l => l.Kind is SamSowLine.Added or SamSowLine.LeftOut or SamSowLine.SignedOff) ? "Take back what was added, left out or signed off first." : null;
        }
        if (n.TakesBackId is not null) return "Only a Taken back line can point at another line.";
        var signed = live.FirstOrDefault(l => l.Kind == SamSowLine.Signed);
        if (n.Kind == SamSowLine.Signed) return signed is null ? null : "This SOW has already been signed. Use Added for anything they agreed later.";
        if (signed is null && (!required || n.Kind == SamSowLine.SignedOff)) return "Start with when it was signed, and who signed it.";
        if (signed is not null && n.HappenedOn < signed.HappenedOn) return "That's before the SOW was signed.";
        if (n.Kind == SamSowLine.SignedOff) return live.Any(l => l.Kind == SamSowLine.SignedOff) ? "The work has already been signed off." : null;
        if (!SamSowLine.ItemTypes.Contains(n.ItemType)) return "Say what it is: Devices, Extenders, Connector, Platform, SSO or Other.";
        if (n.ItemType is "Connector" or "Other" or "Platform" or "SSO" && n.Item.Length == 0) return "Give it a name.";
        if (n.Quantity is < 1 or > MaxQuantity) return "Give a whole number above zero.";
        if (n.Hours is < 0 or > ProjectTime.MostTaken) return "Hours must be from 0 to 1000.";
        if (n.Kind is SamSowLine.Agreed or SamSowLine.Added)
        {
            if (n.ItemType is "Devices" or "Extenders") return n.Quantity is null ? $"Say how many {n.ItemType.ToLowerInvariant()}." : n.Kind == SamSowLine.Agreed && live.Any(l => l.Kind == n.Kind && l.ItemType == n.ItemType) ? $"{n.ItemType} are already in this SOW. Use Added for more." : null;
            return live.Any(l => l.Kind is SamSowLine.Agreed or SamSowLine.Added && SameItem(l, n)) ? $"{n.Item} is already in this SOW." : null;
        }
        if (n.Kind == SamSowLine.LeftOut)
        {
            if (n.Reason.Length == 0) return "Say why it was left out.";
            if (!live.Any(l => l.Kind is SamSowLine.Agreed or SamSowLine.Added && SameItem(l, n))) return "Only something in the SOW can be left out.";
            return live.Any(l => l.Kind == n.Kind && SameItem(l, n)) ? "That was already left out." : null;
        }
        return null;
    }

    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyRead)]
    public async Task<IActionResult> Get(Guid projectId, CancellationToken ct)
    {
        if (Db is not { } db || await AccountOfAsync(db, projectId, ct) is not Guid accountId) return NotFound();
        return Ok(await DetailAsync(db, projectId, accountId, ct));
    }

    /// <summary>Adds lines, all of them or none. A new SOW is sent as one list: signed, then everything in it.</summary>
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public async Task<IActionResult> Add(Guid projectId, [FromBody] AddInput input, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "The SOW needs the database." });
        if (await AccountOfAsync(db, projectId, ct) is not Guid accountId) return NotFound();
        if (input.Lines is not { Length: > 0 and <= MaxLines } sent) return BadRequest(new { error = $"Send between 1 and {MaxLines} lines." });
        // A history has to say who wrote it, so a key or an app can't add to one
        if (await ActorIdAsync(db, ct) is not Guid actorId)
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Only a person who is signed in can add to a SOW." });
        var templates = await TemplatesAsync(ct);
        return await SowRules.InTransactionAsync(db, async () =>
        {
            var project = (await SowRules.LockAsync(db, projectId, ct))!;
            var all = await SowRules.LinesAsync(db, projectId, ct);
            var version = SowRules.Version(all);
            var current = all.Where(l => l.Version == version).ToList();
            var contacts = await db.Contacts.AsNoTracking().Where(c => c.AccountId == accountId && c.ArchivedAt == null).Select(c => c.Id).ToListAsync(ct);
            var (now, today, added) = (DateTimeOffset.UtcNow, LondonClock.Today(), new List<SamSowLine>());
            foreach (var i in sent)
            {
                var kind = i.Kind ?? string.Empty;
                var line = new SamSowLine
                {
                    Id = Guid.NewGuid(), ProjectId = projectId, Version = version, Kind = kind,
                    ItemType = WholeSow.Contains(kind) ? string.Empty : i.ItemType ?? string.Empty,
                    Item = WholeSow.Contains(kind) || i.ItemType is "Devices" or "Extenders" ? string.Empty : (i.Item ?? string.Empty).Trim(),
                    Quantity = WholeSow.Contains(kind) ? null : i.Quantity, Reason = (i.Reason ?? string.Empty).Trim(), HappenedOn = i.HappenedOn ?? default,
                    Hours = kind is SamSowLine.Agreed or SamSowLine.Added && SowRules.DefaultHours.ContainsKey(i.ItemType ?? string.Empty) ? ProjectTime.Tidy(i.Hours) : null,
                    AgreedByContactId = i.AgreedByContactId, TakesBackId = i.TakesBackId, RecordedAt = now, RecordedByUserId = actorId,
                };
                if (line.AgreedByContactId is Guid who && !contacts.Contains(who)) return BadRequest(new { error = "Pick one of this customer's contacts." });
                if (project.SowLockedAt is not null && !AllowedWhenLocked(line, current)) return Conflict(new { error = LockedError });
                if (Problem(line, current, today, project.SowRequired) is { } wrong) return BadRequest(new { error = wrong });
                current.Add(line);
                added.Add(line);
            }
            var before = all.ToList();
            all.AddRange(added);
            if (project.SowRequired && SowRules.Signed(all) && !SowRules.Created(all)) return Conflict(new { error = SignNeedsItem });

            db.SowLines.AddRange(added);
            db.AuditLogs.AddRange(added.Select(l => Audit(actorId, "SowLineAdded", "sow_lines", l.Id,
                new { l.ProjectId, l.Version, l.Kind, l.ItemType, l.Item, l.Quantity, l.Hours, l.HappenedOn, l.TakesBackId }, now)));
            // Signing and signing off don't change what's in scope
            if (added.Any(l => l.Kind is not (SamSowLine.Signed or SamSowLine.SignedOff)))
                await SowRules.SyncTasksAsync(db, project, all, templates, actorId, now, before, ct);
            try { await db.SaveChangesAsync(ct); }
            // Two people took the same line back at the same moment
            catch (DbUpdateException) when (added.Any(l => l.TakesBackId is not null)) { return Conflict(new { error = "Somebody else has just taken that back. Open it again to see." }); }
            return (IActionResult)Ok(await DetailAsync(db, projectId, accountId, ct));
        }, ct);
    }

    private static bool AllowedWhenLocked(SamSowLine n, List<SamSowLine> current)
        => n.Kind is SamSowLine.Signed or SamSowLine.SignedOff
            || n.Kind == SamSowLine.TakenBack && current.Any(l => l.Id == n.TakesBackId && l.Kind == SamSowLine.SignedOff);

    /// <summary>
    /// A change after work has started: the live scope is agreed again as the next version, not yet signed, and every task
    /// that isn't done has to be confirmed against it.
    /// </summary>
    [HttpPost("versions")]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public async Task<IActionResult> NewVersion(Guid projectId, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "The SOW needs the database." });
        if (await AccountOfAsync(db, projectId, ct) is not Guid accountId) return NotFound();
        if (await ActorIdAsync(db, ct) is not Guid actorId)
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Only a person who is signed in can change a SOW." });
        return await SowRules.InTransactionAsync(db, async () =>
        {
            var project = (await SowRules.LockAsync(db, projectId, ct))!;
            if (project.SowLockedAt is null) return Conflict(new { error = "Work hasn't started, so change this SOW instead of starting a new version." });
            var now = DateTimeOffset.UtcNow;
            var next = SowRules.NextVersion(await SowRules.LinesAsync(db, projectId, ct), actorId, now);
            if (next.Count == 0) return Conflict(new { error = "There's nothing in this SOW to carry into a new version." });
            db.SowLines.AddRange(next);
            project.SowLockedAt = null;
            var open = await db.ConsultancyTasks.Where(t => t.ProjectId == projectId && t.ArchivedAt == null && t.StatusCode != SowRules.Completed && t.SowKey != SowRules.SowTaskKey).ToListAsync(ct);
            foreach (var task in open) (task.SowOutOfDate, task.UpdatedAt, task.UpdatedByUserId) = (true, now, actorId);
            db.AuditLogs.Add(Audit(actorId, "SowVersionStarted", "consultancy_projects", projectId, new { version = next[0].Version, flaggedTasks = open.Count }, now));
            await db.SaveChangesAsync(ct);
            return (IActionResult)Ok(await DetailAsync(db, projectId, accountId, ct));
        }, ct);
    }

    /// <summary>A Lead or Admin lets work go ahead without a created or signed SOW, and says why.</summary>
    [HttpPost("override")]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public async Task<IActionResult> Override(Guid projectId, [FromBody] OverrideInput input, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "The SOW needs the database." });
        if (!User.IsInRole(Roles.Admin) && !User.IsInRole(Roles.Lead))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Ask a Lead or an Admin to override the SOW." });
        if (await AccountOfAsync(db, projectId, ct) is not Guid accountId) return NotFound();
        var reason = (input.Reason ?? string.Empty).Trim();
        if (reason.Length is 0 or > MaxReason) return BadRequest(new { error = $"Say why, in {MaxReason} characters or fewer." });
        if (await ActorIdAsync(db, ct) is not Guid actorId)
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Only a person who is signed in can override a SOW." });
        var templates = await TemplatesAsync(ct);
        return await SowRules.InTransactionAsync(db, async () =>
        {
            var project = (await SowRules.LockAsync(db, projectId, ct))!;
            if (!project.SowRequired) return Conflict(new { error = "This project doesn't need a SOW, so there's nothing to override." });
            if (project.SowOverrideAt is not null) return Conflict(new { error = "The SOW has already been overridden on this project." });
            var now = DateTimeOffset.UtcNow;
            (project.SowOverrideReason, project.SowOverrideByUserId, project.SowOverrideAt) = (reason, actorId, now);
            db.AuditLogs.Add(Audit(actorId, "SowOverridden", "consultancy_projects", projectId, new { reason }, now));
            var lines = await SowRules.LinesAsync(db, projectId, ct);
            await SowRules.SyncTasksAsync(db, project, lines, templates, actorId, now, lines, ct);
            await db.SaveChangesAsync(ct);
            return (IActionResult)Ok(await DetailAsync(db, projectId, accountId, ct));
        }, ct);
    }

    private async Task<Guid?> ActorIdAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var email = ActorEmail;
        return email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email && u.ArchivedAt == null).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }

    private async Task<IReadOnlyList<ProjectTemplate>> TemplatesAsync(CancellationToken ct)
        => services.GetReferenceSamSyncDb() is { } reference ? await ProjectTemplate.ReadAsync(reference, ct) : [];

    private SharedAuditLog Audit(Guid actorId, string action, string table, Guid id, object data, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = "samsync", Action = action, EntitySchema = "samsync", EntityTable = table, EntityId = id,
        DiffJson = JsonSerializer.Serialize(new { actorEmail = ActorEmail, data }, JsonSerializerOptions.Web), OccurredAt = now,
    };

    private static Task<Guid?> AccountOfAsync(SamSyncDbContext db, Guid projectId, CancellationToken ct)
        => db.ConsultancyProjects.AsNoTracking().Where(p => p.Id == projectId && p.ArchivedAt == null).Select(p => (Guid?)p.AccountId).FirstOrDefaultAsync(ct);

    /// <summary>What the newest SOW document on the project says is in scope, to fill the form with. Null when there is none.</summary>
    private static async Task<object?> SuggestedAsync(SamSyncDbContext db, Guid projectId, CancellationToken ct)
    {
        var documents = await db.Documents.AsNoTracking().Where(d => d.ProjectId == projectId && d.ArchivedAt == null)
            .OrderByDescending(d => d.UpdatedAt).Select(d => d.AssessmentMetricsJson).ToListAsync(ct);
        foreach (var json in documents)
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(DocumentTabContentProjector.AnswersKey, out var answers)
                || answers.ValueKind != JsonValueKind.Object) continue;
            string[] Texts(string key) => !answers.TryGetProperty(key, out var v) ? []
                : (v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToArray() : [v])
                    .Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length is > 0 and <= MaxItem).ToArray();
            var (platforms, sso, connectors) = (Texts("products"), Texts("sso_provider").FirstOrDefault(), Texts("connectors"));
            if (platforms.Length > 0 || sso is not null || connectors.Length > 0) return new { platforms, sso, connectors };
        }
        return null;
    }

    private static async Task<object> DetailAsync(SamSyncDbContext db, Guid projectId, Guid accountId, CancellationToken ct)
    {
        var lines = await SowRules.LinesAsync(db, projectId, ct);
        var project = await db.ConsultancyProjects.AsNoTracking().FirstAsync(p => p.Id == projectId, ct);
        var (who, by) = (lines.Select(l => l.AgreedByContactId).OfType<Guid>().Distinct().ToList(), lines.Select(l => l.RecordedByUserId).Concat(project.SowOverrideByUserId is Guid o ? [o] : []).Distinct().ToList());
        // Anybody who ever agreed something is named, also once they've left. Only today's contacts can be picked
        var named = await db.Contacts.AsNoTracking().Where(c => who.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, ct);
        var contacts = await db.Contacts.AsNoTracking().Where(c => c.AccountId == accountId && c.ArchivedAt == null).OrderBy(c => c.FullName).Select(c => new { c.Id, c.FullName }).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => by.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var taken = lines.Where(l => l.TakesBackId is not null).Select(l => l.TakesBackId!.Value).ToHashSet();
        // The tasks this version calls for, and any added under it
        var version = SowRules.Version(lines);
        var wanted = project.SowRequired ? SowRules.Tasks(project.WorkTypeCode, null, lines, project.SowOverrideAt is not null).Select(t => t.Key).ToHashSet() : [];
        var totalHours = (await db.ConsultancyTasks.AsNoTracking().Where(t => t.ProjectId == projectId && t.ArchivedAt == null)
                .Select(t => new { t.SowKey, t.SowVersion, t.EstimatedHours }).ToListAsync(ct))
            .Where(t => t.SowVersion == version || wanted.Contains(t.SowKey)).Sum(t => t.EstimatedHours);
        return new
        {
            projectId,
            totalHours,
            defaultHours = SowRules.DefaultHours,
            contacts,
            version,
            state = SowRules.State(lines),
            required = project.SowRequired,
            locked = project.SowLockedAt is not null,
            @override = project.SowOverrideAt is null ? null : new { reason = project.SowOverrideReason, by = project.SowOverrideByUserId is Guid ob ? users.GetValueOrDefault(ob, "") : "", at = project.SowOverrideAt },
            suggested = await SuggestedAsync(db, projectId, ct),
            lines = lines.OrderBy(l => l.HappenedOn).ThenBy(l => l.RecordedAt).ThenBy(l => Array.IndexOf(SamSowLine.Kinds, l.Kind)).ThenBy(l => Array.IndexOf(SamSowLine.ItemTypes, l.ItemType)).ThenBy(l => l.Item, StringComparer.OrdinalIgnoreCase).Select(l => new
            {
                l.Id, l.Version, l.Kind, l.ItemType, l.Item, l.Quantity, l.Hours, l.Reason, l.HappenedOn, l.TakesBackId, l.RecordedAt,
                agreedBy = l.AgreedByContactId is Guid c ? named.GetValueOrDefault(c, "") : "",
                recordedBy = users.GetValueOrDefault(l.RecordedByUserId, ""),
                takenBack = taken.Contains(l.Id),
            }),
        };
    }
}
