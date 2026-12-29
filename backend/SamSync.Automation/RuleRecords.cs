using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>Issue #292: which records each job acts on. The run and the test run both read these, so they cannot disagree.</summary>
public static class RuleRecords
{
    public static async Task<IReadOnlyDictionary<Guid, string>> AccountNamesAsync(SamSyncDbContext db, CancellationToken ct)
        => await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);

    public static async Task<List<SharedAccountRenewal>> DueRenewalsAsync(SamSyncDbContext db, string conditionsJson, CancellationToken ct)
    {
        var today = LondonClock.Today();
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

    public static async Task<List<SamConsultancyProject>> ProjectsAsync(SamSyncDbContext db, string conditionsJson, CancellationToken ct)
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

    public static async Task<HashSet<Guid>> ProjectsWithTasksAsync(SamSyncDbContext db, CancellationToken ct)
        => (await db.ConsultancyTasks.AsNoTracking()
            .Where(t => t.ArchivedAt == null && t.ProjectId != null)
            .Select(t => t.ProjectId!.Value)
            .Distinct()
            .ToListAsync(ct)).ToHashSet();

    public static (List<SamConsultancyProject> Overdue, List<SamConsultancyProject> Uninvoiced) Chase(
        IReadOnlyList<SamConsultancyProject> projects, bool onlyChargeable, DateTimeOffset now)
        => (projects.Where(p => p.StatusCode != "Completed" && p.BookedAt is { } b && LondonClock.BookedDate(b) <= LondonClock.Date(now)).ToList(),
            projects.Where(p => p.StatusCode == "Completed" && !p.IsInvoiced && (!onlyChargeable || p.IsChargeable)).ToList());

    public static IEnumerable<SamConsultancyProject> ReadyToClose(IEnumerable<SamConsultancyProject> projects)
        => projects.Where(p => p.StatusCode == "Completed" && (p.IsInvoiced || !p.IsChargeable));

    /// <summary>Issue #150: the cases past their limit that the rule's filter keeps, and those due a notice to the Leads.</summary>
    public static async Task<(IReadOnlyList<EscalationItem> Overdue, List<EscalationItem> Due)> EscalationsAsync(
        SamSyncDbContext db, string conditionsJson, DateTimeOffset now, CancellationToken ct)
    {
        var filter = RuleFilter.Read(conditionsJson);
        var items = (await Escalations.ReadAsync(db, EscalationThresholds.Parse(conditionsJson), now, ct))
            .Where(i => RuleFilter.Matches(filter, RuleFilter.Escalation, new Dictionary<string, object?>
            {
                ["customer"] = i.AccountName,
                ["kind"] = i.Kind,
                ["priority"] = i.Priority,
                ["source"] = i.Source,
                ["owner"] = i.OwnerName,
                ["daysIdle"] = i.IdleDays
            })).ToList();
        return (items, items.Where(i => i.NeedsNotice(now)).ToList());
    }
}
