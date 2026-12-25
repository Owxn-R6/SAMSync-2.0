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
/// Issue #555: vendor audit cases on an account's Plan tab, with their key dates, and every open audit for Reporting.
/// Account rights; the exposure and settled pounds are finance data (FinanceAccess): other roles get null and can't change
/// them. Creating one may start a playbook (#551). Every change is in the audit log. Sync only: nothing goes to ServiceNow.
/// </summary>
[ApiController]
[Route("api/vendor-audits")]
[Authorize]
public sealed class VendorAuditsController(IServiceProvider services) : ControllerBase
{
    public sealed record MilestoneInput(Guid? Id, string? Title, DateOnly? DueDate, DateOnly? DoneOn);

    public sealed record AuditInput(string? Publisher, string? Auditor, DateOnly? NoticeDate, string? Scope, string? Status,
        decimal? ExposureValue, decimal? SettledValue, IReadOnlyList<MilestoneInput>? Milestones, Guid? PlaybookId = null);

    private const int MaxScope = 4000;
    private const int MaxMilestones = 30;
    private const decimal MaxValue = 9_999_999_999.99m;   // numeric(12,2)
    private PlatformDbContext? Db => services.GetService<PlatformDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
    private bool CanSeeMoney => FinanceAccess.Allowed(User);
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private ConflictObjectResult NoDatabase() => Conflict(new { error = "Vendor audits need the database." });

    /// <summary>Every open audit on an active customer, the soonest open milestone first (Reporting).</summary>
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Open(CancellationToken ct)
    {
        if (Db is not { } db) return Ok(Array.Empty<object>());
        var audits = await (from v in db.VendorAudits.AsNoTracking()
                            join a in db.Accounts on v.AccountId equals a.Id
                            where v.ArchivedAt == null && v.Status != "Closed" && a.ArchivedAt == null
                            select new { Audit = v, a.Name }).ToListAsync(ct);
        var shown = await ShapeAsync(db, audits.Select(x => x.Audit).ToList(), ct);
        var names = audits.ToDictionary(x => x.Audit.Id, x => x.Name);
        return Ok(shown.Select(s => new { accountName = names[s.Id], audit = s })
            .OrderBy(x => x.audit.NextDue ?? DateOnly.MaxValue).ThenBy(x => x.accountName));
    }

    [HttpGet("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Get(Guid accountId, CancellationToken ct)
    {
        if (Db is not { } db) return NotFound();
        if (await AccountAsync(db, accountId, ct) is null) return NotFound();
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpPost("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> Create(Guid accountId, [FromBody] AuditInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        if (await AccountAsync(db, accountId, ct) is not { } account) return NotFound();
        if (Error(input, null) is { } error) return BadRequest(new { error });
        Playbook? playbook = null;
        if (input.PlaybookId is Guid pid)
        {
            playbook = (await ReadPlaybooksAsync(ct)).FirstOrDefault(p => p.Id == pid);
            if (playbook is null) return BadRequest(new { error = "That playbook wasn't found. An Admin may have removed it." });
            if (account.RetiredAt is not null) return BadRequest(new { error = "Playbooks can't start on a retired customer." });
        }

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var audit = new SamVendorAudit { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actorId };
        Apply(audit, input, actorId, now);
        db.VendorAudits.Add(audit);
        var milestones = new List<SamVendorAuditMilestone>();
        SetMilestones(db, audit.Id, milestones, input.Milestones);
        Audit(db, actorId, "VendorAuditCreated", audit.Id, new { accountId, after = Fields(audit, milestones) }, now);
        await db.SaveChangesAsync(ct);

        string? started = null;
        if (playbook is not null)
            // Refused (already running) is said, not an error: the audit is saved either way
            (started, _) = await Playbooks.StartAsync(db, account, playbook, actorId, null, "samsync", dryRun: false, ct);
        return Ok(new { playbook = started, detail = await DetailAsync(db, accountId, ct) });
    }

    [HttpPut("{accountId:guid}/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> Update(Guid accountId, Guid id, [FromBody] AuditInput input, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var audit = await db.VendorAudits.FirstOrDefaultAsync(v => v.Id == id && v.AccountId == accountId && v.ArchivedAt == null, ct);
        if (audit is null) return NotFound();
        var milestones = await db.VendorAuditMilestones.Where(m => m.AuditId == id).ToListAsync(ct);
        if (Error(input, milestones) is { } error) return BadRequest(new { error });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var before = Fields(audit, milestones);
        Apply(audit, input, actorId, now);
        SetMilestones(db, audit.Id, milestones, input.Milestones);
        Audit(db, actorId, "VendorAuditUpdated", audit.Id, new { accountId, before, after = Fields(audit, milestones) }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpDelete("{accountId:guid}/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsDelete)]
    public async Task<IActionResult> Delete(Guid accountId, Guid id, CancellationToken ct)
    {
        if (Db is not { } db) return NoDatabase();
        var audit = await db.VendorAudits.FirstOrDefaultAsync(v => v.Id == id && v.AccountId == accountId && v.ArchivedAt == null, ct);
        if (audit is null) return NotFound();
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        audit.ArchivedAt = audit.UpdatedAt = now;
        audit.UpdatedByUserId = actorId;
        var milestones = await db.VendorAuditMilestones.AsNoTracking().Where(m => m.AuditId == id).ToListAsync(ct);
        Audit(db, actorId, "VendorAuditDeleted", audit.Id, new { accountId, before = Fields(audit, milestones) }, now);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private string? Error(AuditInput input, IReadOnlyCollection<SamVendorAuditMilestone>? saved)
    {
        if (string.IsNullOrWhiteSpace(input.Publisher) || input.Publisher.Trim().Length > 200) return "Give the publisher, in 200 characters or fewer.";
        if (input.Auditor is { Length: > 200 }) return "The auditor must be 200 characters or fewer.";
        if (input.NoticeDate is null) return "Give the day the notice arrived.";
        if (input.Scope is { Length: > MaxScope }) return $"The scope must be {MaxScope} characters or fewer.";
        if (input.Status is null || !SamVendorAudit.Statuses.Contains(input.Status)) return $"Status must be one of: {string.Join(", ", SamVendorAudit.Statuses)}.";
        if (CanSeeMoney && (input.ExposureValue is < 0 or > MaxValue || input.SettledValue is < 0 or > MaxValue)) return "Values must be pounds of zero or more.";
        var list = input.Milestones ?? [];
        if (list.Count > MaxMilestones) return $"Keep it to {MaxMilestones} key dates.";
        if (list.Any(m => m is null || string.IsNullOrWhiteSpace(m.Title) || m.Title.Trim().Length > 200 || m.DueDate is null))
            return "Every key date needs a name of up to 200 characters and a due date.";
        // An id must be one of this audit's own key dates
        if (list.Any(m => m.Id is Guid mid && saved?.Any(s => s.Id == mid) != true)) return "That key date isn't on this audit.";
        return null;
    }

    private static string? Trimmed(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private void Apply(SamVendorAudit audit, AuditInput input, Guid? actorId, DateTimeOffset now)
    {
        audit.Publisher = input.Publisher!.Trim();
        audit.Auditor = Trimmed(input.Auditor);
        audit.NoticeDate = input.NoticeDate!.Value;
        audit.Scope = input.Scope?.Trim() ?? string.Empty;
        audit.Status = input.Status!;
        if (CanSeeMoney)
        {
            audit.ExposureValue = input.ExposureValue;
            audit.SettledValue = input.SettledValue;
        }
        audit.UpdatedAt = now;
        audit.UpdatedByUserId = actorId;
    }

    /// <summary>Makes the audit's key dates the given list: matched by id, new ones added, missing ones deleted.</summary>
    private static void SetMilestones(PlatformDbContext db, Guid auditId, List<SamVendorAuditMilestone> saved, IReadOnlyList<MilestoneInput>? input)
    {
        var wanted = input ?? [];
        foreach (var gone in saved.Where(s => !wanted.Any(m => m.Id == s.Id)).ToList())
        {
            db.VendorAuditMilestones.Remove(gone);
            saved.Remove(gone);
        }
        foreach (var m in wanted)
        {
            var row = saved.FirstOrDefault(s => s.Id == m.Id);
            if (row is null)
            {
                row = new SamVendorAuditMilestone { Id = Guid.NewGuid(), AuditId = auditId };
                db.VendorAuditMilestones.Add(row);
                saved.Add(row);
            }
            row.Title = m.Title!.Trim();
            row.DueDate = m.DueDate!.Value;
            row.DoneOn = m.DoneOn;
        }
    }

    private static object Fields(SamVendorAudit v, IEnumerable<SamVendorAuditMilestone> milestones) => new
    {
        v.Publisher, v.Auditor, v.NoticeDate, v.Scope, v.Status, v.ExposureValue, v.SettledValue,
        milestones = milestones.OrderBy(m => m.DueDate).Select(m => new { m.Title, m.DueDate, m.DoneOn }).ToList(),
    };

    private async Task<IReadOnlyList<Playbook>> ReadPlaybooksAsync(CancellationToken ct)
        => services.GetReferencePlatformDb() is { } reference ? await Playbook.ReadAsync(reference, ct) : [];

    private static Task<SharedAccount?> AccountAsync(PlatformDbContext db, Guid accountId, CancellationToken ct)
        => db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);

    private async Task<Guid?> ActorIdAsync(PlatformDbContext db, CancellationToken ct)
    {
        var email = ActorEmail;
        return email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }

    private void Audit(PlatformDbContext db, Guid? actorId, string action, Guid entityId, object diff, DateTimeOffset now)
        => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = "samsync",
            EntityTable = "vendor_audits",
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail = ActorEmail, data = diff }, JsonSerializerOptions.Web),
            OccurredAt = now,
        });

    public sealed record MilestoneView(Guid Id, string Title, DateOnly DueDate, DateOnly? DoneOn, bool Overdue);

    public sealed record AuditView(Guid Id, Guid AccountId, string Publisher, string? Auditor, DateOnly NoticeDate, string Scope, string Status,
        decimal? ExposureValue, decimal? SettledValue, DateOnly? NextDue, int Overdue, IReadOnlyList<MilestoneView> Milestones);

    private async Task<List<AuditView>> ShapeAsync(PlatformDbContext db, List<SamVendorAudit> audits, CancellationToken ct)
    {
        var ids = audits.Select(a => a.Id).ToList();
        var milestones = (await db.VendorAuditMilestones.AsNoTracking().Where(m => ids.Contains(m.AuditId)).ToListAsync(ct)).ToLookup(m => m.AuditId);
        var (today, money) = (Today, CanSeeMoney);
        return audits.Select(v =>
        {
            var mine = milestones[v.Id].OrderBy(m => m.DueDate).ThenBy(m => m.Title)
                .Select(m => new MilestoneView(m.Id, m.Title, m.DueDate, m.DoneOn, m.DoneOn is null && m.DueDate < today)).ToList();
            return new AuditView(v.Id, v.AccountId, v.Publisher, v.Auditor, v.NoticeDate, v.Scope, v.Status,
                money ? v.ExposureValue : null, money ? v.SettledValue : null,
                mine.Where(m => m.DoneOn is null).Select(m => (DateOnly?)m.DueDate).FirstOrDefault(), mine.Count(m => m.Overdue), mine);
        }).ToList();
    }

    private async Task<object> DetailAsync(PlatformDbContext db, Guid accountId, CancellationToken ct)
    {
        var audits = await db.VendorAudits.AsNoTracking().Where(v => v.AccountId == accountId && v.ArchivedAt == null).ToListAsync(ct);
        return new
        {
            accountId,
            canSeeMoney = CanSeeMoney,
            playbooks = (await ReadPlaybooksAsync(ct)).Select(p => new { id = p.Id, name = p.Name }),
            // Open ones first, newest notice first
            audits = (await ShapeAsync(db, audits, ct)).OrderBy(a => a.Status == "Closed").ThenByDescending(a => a.NoticeDate),
        };
    }
}
