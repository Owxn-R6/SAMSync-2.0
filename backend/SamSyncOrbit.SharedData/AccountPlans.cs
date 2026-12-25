using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #179: QBR due dates and what is overdue on account plans, for the account page, Home, the Accounts filter and the
/// engine's reminders. The last QBR is the latest QBR or ORBIT review pack in the activity log (#533), or an ORBIT review pack
/// filed before ORBIT logged them (#151); the next is due
/// <c>cadence</c> months after it, or after the day the cadence was set when there has been none yet. Plan items are due on
/// their review date. Nothing here touches the health score: that is ORBIT's alone.
/// </summary>
public static class AccountPlans
{
    public const string JobKey = "account_plans.reminders";
    public const string Qbr = "QBR";

    /// <summary>Owner decision: QBR and plan review reminders go this many days before the due date.</summary>
    public const int ReminderDays = 14;

    /// <summary>How ORBIT titles the review packs it files in shared.document_snapshots (the customer name then this, OrbitStore.cs).</summary>
    public const string ReviewPackTitleEnd = ": technical health review";

    /// <summary>The activity type ORBIT logs a review pack as (issue #533, OrbitStore.cs SavePack). KEEP IN STEP.</summary>
    public const string ReviewPack = "Review pack";

    public sealed record Overdue(Guid AccountId, string AccountName, string Kind, Guid? ItemId, string Title, Guid? OwnerUserId, DateOnly DueDate);

    /// <summary>Null when the account has no cadence. AddMonths keeps month ends real: 31 January plus one month is 28 or 29 February.</summary>
    public static DateOnly? NextQbrDue(DateOnly? lastQbr, DateOnly? cadenceSetOn, int? cadenceMonths)
        => cadenceMonths is int months && (lastQbr ?? cadenceSetOn) is DateOnly from ? from.AddMonths(months) : null;

    public static bool IsOverdue(DateOnly? due, DateOnly today) => due is DateOnly d && d < today;

    /// <summary>The latest QBR per account up to today, from logged QBR and ORBIT review pack activities, and ORBIT's filed review packs
    /// as the fallback for packs made before ORBIT logged them.</summary>
    public static async Task<Dictionary<Guid, DateOnly>> LastQbrsAsync(PlatformDbContext db, IReadOnlyCollection<Guid> accountIds, DateOnly today, CancellationToken ct)
    {
        var logged = await db.AccountActivities.AsNoTracking()
            .Where(a => accountIds.Contains(a.AccountId) && (a.ActivityType == Qbr || a.ActivityType == ReviewPack && a.SourceApp == "orbit") && a.ArchivedAt == null && a.ActivityDate <= today)
            .GroupBy(a => a.AccountId).Select(g => new { g.Key, Date = g.Max(a => a.ActivityDate) })
            .ToListAsync(ct);
        var packs = await db.DocumentSnapshots.AsNoTracking()
            .Where(s => s.SourceApp == "orbit" && s.AccountId != null && accountIds.Contains(s.AccountId.Value) && s.Title.EndsWith(ReviewPackTitleEnd))
            .GroupBy(s => s.AccountId!.Value).Select(g => new { g.Key, At = g.Max(s => s.CreatedAt) })
            .ToListAsync(ct);
        var last = logged.ToDictionary(x => x.Key, x => x.Date);
        foreach (var p in packs)
        {
            var day = DateOnly.FromDateTime(p.At.UtcDateTime);
            if (!last.TryGetValue(p.Key, out var seen) || day > seen) last[p.Key] = day;
        }
        return last;
    }

    /// <summary>QBRs on active accounts due on or before <paramref name="dueBy"/> (overdue ones included); one owner's when given.</summary>
    public static async Task<List<Overdue>> QbrsDueByAsync(PlatformDbContext db, DateOnly dueBy, DateOnly today, Guid? ownerUserId, CancellationToken ct)
    {
        var plans = await (from p in db.AccountPlans.AsNoTracking()
                           join a in db.Accounts on p.AccountId equals a.Id
                           where a.ArchivedAt == null && a.RetiredAt == null
                               && p.QbrCadenceMonths != null && (ownerUserId == null || p.QbrOwnerUserId == ownerUserId)
                           select new { Plan = p, a.Name }).ToListAsync(ct);
        var last = await LastQbrsAsync(db, plans.Select(p => p.Plan.AccountId).ToList(), today, ct);
        return plans
            .Select(p => new { p, Due = NextQbrDue(last.TryGetValue(p.Plan.AccountId, out var d) ? d : null, p.Plan.QbrCadenceSetOn, p.Plan.QbrCadenceMonths) })
            .Where(x => x.Due <= dueBy)
            .Select(x => new Overdue(x.p.Plan.AccountId, x.p.Name, Qbr, null, "QBR", x.p.Plan.QbrOwnerUserId, x.Due!.Value))
            .ToList();
    }

    /// <summary>Plan item reviews on active accounts due on or before <paramref name="dueBy"/> (overdue ones included); one owner's when given.</summary>
    public static Task<List<Overdue>> ReviewsDueByAsync(PlatformDbContext db, DateOnly dueBy, Guid? ownerUserId, CancellationToken ct)
        => (from i in db.AccountPlanItems.AsNoTracking()
            join a in db.Accounts on i.AccountId equals a.Id
            where a.ArchivedAt == null && a.RetiredAt == null
                && i.ArchivedAt == null && i.ReviewDate != null && i.ReviewDate <= dueBy && (ownerUserId == null || i.OwnerUserId == ownerUserId)
            select new Overdue(i.AccountId, a.Name, i.Kind, i.Id, i.Title, i.OwnerUserId, i.ReviewDate!.Value)).ToListAsync(ct);

    /// <summary>Overdue QBRs and plan reviews on active accounts, oldest first; only one person's when <paramref name="ownerUserId"/> is given.</summary>
    public static async Task<List<Overdue>> OverdueAsync(PlatformDbContext db, DateOnly today, Guid? ownerUserId, CancellationToken ct)
    {
        var result = await QbrsDueByAsync(db, today.AddDays(-1), today, ownerUserId, ct);
        result.AddRange(await ReviewsDueByAsync(db, today.AddDays(-1), ownerUserId, ct));
        return result.OrderBy(o => o.DueDate).ThenBy(o => o.AccountName).ToList();
    }
}
