using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>Issue #292: which records each job acts on. The run and the test run both read these, so they cannot disagree.</summary>
public static class RuleRecords
{
    public static async Task<IReadOnlyDictionary<Guid, string>> AccountNamesAsync(PlatformDbContext db, CancellationToken ct)
        => await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);

    public static async Task<List<SharedAccountRenewal>> DueRenewalsAsync(PlatformDbContext db, string conditionsJson, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var due = await db.AccountRenewals
            .Where(r => !r.IsExpired && r.ArchivedAt == null && r.EndDate < today)
            .ToListAsync(ct);
        if (RuleFilter.Read(conditionsJson) is not { } filter) return due;

        var names = await AccountNamesAsync(db, ct);
        return due.Where(r => RuleFilter.Matches(filter, RuleFilter.Renewal, new Dictionary<string, object?>
        {
            ["customer"] = names.GetValueOrDefault(r.AccountId),
            ["billingSchedule"] = r.BillingSchedule,
            ["licenseCount"] = r.LicenseCount,
            ["daysOverdue"] = today.DayNumber - r.EndDate.DayNumber,
            ["isNoticeServed"] = r.IsNoticeServed
        })).ToList();
    }

    public static async Task<List<SamConsultancyProject>> ProjectsAsync(PlatformDbContext db, string conditionsJson, CancellationToken ct)
    {
        var projects = await db.ConsultancyProjects.AsNoTracking().Where(p => p.ArchivedAt == null).ToListAsync(ct);
        if (RuleFilter.Read(conditionsJson) is not { } filter) return projects;

        var names = await AccountNamesAsync(db, ct);
        return projects.Where(p => RuleFilter.Matches(filter, RuleFilter.Project, new Dictionary<string, object?>
        {
            ["customer"] = names.GetValueOrDefault(p.AccountId),
            ["workType"] = p.WorkTypeCode,
            ["status"] = p.StatusCode,
            ["isChargeable"] = p.IsChargeable,
            ["isInvoiced"] = p.IsInvoiced
        })).ToList();
    }

    public static async Task<HashSet<Guid>> ProjectsWithTasksAsync(PlatformDbContext db, CancellationToken ct)
        => (await db.ConsultancyTasks.AsNoTracking()
            .Where(t => t.ArchivedAt == null && t.ProjectId != null)
            .Select(t => t.ProjectId!.Value)
            .Distinct()
            .ToListAsync(ct)).ToHashSet();

    public static (List<SamConsultancyProject> Overdue, List<SamConsultancyProject> Uninvoiced) Chase(
        IReadOnlyList<SamConsultancyProject> projects, bool onlyChargeable, DateTimeOffset now)
        => (projects.Where(p => p.StatusCode != "Completed" && p.BookedAt <= now).ToList(),
            projects.Where(p => p.StatusCode == "Completed" && !p.IsInvoiced && (!onlyChargeable || p.IsChargeable)).ToList());

    public static IEnumerable<SamConsultancyProject> ReadyToClose(IEnumerable<SamConsultancyProject> projects)
        => projects.Where(p => p.StatusCode == "Completed" && (p.IsInvoiced || !p.IsChargeable));

    public static async Task<(IReadOnlyList<EscalationItem> Quiet, List<EscalationItem> ForOwners, List<EscalationItem> ForLeads)> EscalationsAsync(
        PlatformDbContext db, string conditionsJson, DateTimeOffset now, CancellationToken ct)
    {
        var thresholds = EscalationThresholds.Parse(conditionsJson);
        var filter = RuleFilter.Read(conditionsJson);
        var items = (await Escalations.ReadAsync(db, thresholds, now, ct))
            .Where(i => RuleFilter.Matches(filter, RuleFilter.Escalation, new Dictionary<string, object?>
            {
                ["customer"] = i.AccountName,
                ["kind"] = i.Kind,
                ["priority"] = i.Priority,
                ["source"] = i.Source,
                ["owner"] = i.OwnerName,
                ["daysIdle"] = i.IdleDays
            })).ToList();

        var forOwners = items.Where(i => i.OwnerUserId is not null && i.OwnerNotifiedAt is null && i.EscalatedAt is null).ToList();
        // Nobody to tell first: straight to the Leads
        var forLeads = items.Where(i => i.EscalatedAt is null
            && (i.OwnerUserId is null || i.OwnerNotifiedAt <= now.AddDays(-thresholds.EscalateAfterDays))).ToList();
        return (items, forOwners, forLeads);
    }
}
