using System.Globalization;
using System.Text.RegularExpressions;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Data;

/// <summary>
/// Works out which ORBIT Customer Journey stage an account is in, with exact parity to ORBIT's journey.js.
/// KEEP IN STEP with JN, JN_STAGES, jnLive, jnEnds and jnStage in orbit/web/northstar/teams/customer-journey/journey.js,
/// and inSetup / NOT_SETUP in orbit/web/northstar/teams/sam-technical/projects.js.
/// </summary>
public static class CustomerJourneyStage
{
    public const int FreshDays = 90;
    public const int RenewingDays = 120;

    public static readonly OrbitCustomerJourneyStage Set = new("set", "Being set up");
    public static readonly OrbitCustomerJourneyStage New = new("new", "First 90 days");
    public static readonly OrbitCustomerJourneyStage Settled = new("on", "Settled");
    public static readonly OrbitCustomerJourneyStage Renewing = new("ren", "Renewing");

    private static readonly TimeZoneInfo UkZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    private static readonly Regex NotSetup = new("^(healthcheck|scoping|upgrade)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> ClosedStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Completed", "Closed", "Cancelled", "Canceled", "Signed off", "SignedOff"
    };

    public sealed record ProjectInput(string? Status, string? WorkType, DateOnly? FinishedDateUk);
    public sealed record DealInput(string Id, DateOnly EndDate, string? ServiceId, string? ServiceIfSilent, DateOnly? DecideBy, DateOnly? ToldOn, string? Answer);

    public static DateOnly UkToday(DateTimeOffset now) => UkDate(now);
    public static DateOnly UkDate(DateTimeOffset timestamp) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timestamp, UkZone).DateTime);

    public static DateOnly? DecideBy(DateOnly endDate, int? noticeAmount, string? noticeUnit)
        => NoticeDays.LastDay(endDate.ToDateTime(TimeOnly.MinValue), noticeAmount, noticeUnit ?? "days") is DateTime d
            ? DateOnly.FromDateTime(d)
            : null;

    public static OrbitCustomerJourneyStage Compute(
        bool hasHealth,
        IReadOnlyList<ProjectInput> projects,
        IReadOnlyList<DealInput> deals,
        DateOnly? accountRenewalDate,
        DateOnly todayUk)
    {
        if (!hasHealth && projects.Any(p => !IsClosed(p.Status) && !IsNotSetup(p.WorkType)))
            return Set;

        int? live = null;
        foreach (var p in projects)
        {
            if (!IsClosed(p.Status) || p.FinishedDateUk is not DateOnly finished || IsNotSetup(p.WorkType)) continue;
            var days = todayUk.DayNumber - finished.DayNumber;
            if (live is null || days < live) live = days;
        }
        if (live is < FreshDays) return New;

        var best = new Dictionary<string, (int End, int At, bool Ok)>(StringComparer.Ordinal);
        foreach (var deal in deals)
        {
            var end = deal.EndDate.DayNumber - todayUk.DayNumber;
            var at = deal.DecideBy is DateOnly by ? by.DayNumber - todayUk.DayNumber : end;
            var ok = deal.Answer == "Staying"
                || (string.IsNullOrEmpty(deal.Answer) && deal.ToldOn is not null && deal.ServiceIfSilent == "Renews");
            var key = !string.IsNullOrEmpty(deal.ServiceId) ? deal.ServiceId! : end >= 0 ? deal.Id : string.Empty;
            if (!best.TryGetValue(key, out var existing) || existing.End < end)
                best[key] = (end, at, ok);
        }
        if (best.Count > 1) best.Remove(string.Empty);

        var earliest = best.Count > 0
            ? best.Values.OrderBy(e => e.At).Select(e => ((int At, bool Ok)?)(e.At, e.Ok)).First()
            : accountRenewalDate is DateOnly rd
                ? (rd.DayNumber - todayUk.DayNumber, false)
                : null;

        return earliest is { At: <= RenewingDays, Ok: false } ? Renewing : Settled;
    }

    public static OrbitCustomerJourneyStage? FromInMemory(Account account, InMemoryStore store, bool hasHealth, DateOnly todayUk)
    {
        if (account.IsRetired) return null;

        var projects = store.Projects
            .Where(p => p.AccountId == account.Id)
            .Select(p => new ProjectInput(
                p.Status,
                p.WorkType,
                DateTimeOffset.TryParse(p.CompletedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt) ? UkDate(dt) : null))
            .ToList();

        var cutoff = todayUk.AddDays(-RenewingDays);
        var services = store.Services.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var deals = store.Renewals
            .Where(r => r.AccountId == account.Id && !r.Expired && TryDay(r.EndDate, out var ed) && ed >= cutoff)
            .Select(r => (Renewal: r, End: DateOnly.ParseExact(r.EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture)))
            .OrderBy(x => x.End).ThenBy(x => x.Renewal.Id, StringComparer.Ordinal)
            .Take(12)
            .Select(x =>
            {
                var svc = !string.IsNullOrEmpty(x.Renewal.ServiceId) && services.TryGetValue(x.Renewal.ServiceId, out var found) ? found : null;
                DateOnly? told = TryDay(x.Renewal.ToldOn, out var t) ? t : null;
                return new DealInput(
                    x.Renewal.Id,
                    x.End,
                    svc?.Id,
                    svc?.IfSilent,
                    svc is null ? null : DecideBy(x.End, svc.NoticeAmount, svc.NoticeUnit),
                    told,
                    x.Renewal.Answer);
            })
            .ToList();

        DateOnly? accountRenewal = TryDay(account.RenewalDate, out var ar) ? ar : null;
        return Compute(hasHealth, projects, deals, accountRenewal, todayUk);
    }

    private static bool IsClosed(string? status) => !string.IsNullOrWhiteSpace(status) && ClosedStatuses.Contains(status.Trim());
    private static bool IsNotSetup(string? workType) => NotSetup.IsMatch(workType ?? string.Empty);
    private static bool TryDay(string? s, out DateOnly day) => DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
}
