using System.Globalization;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Data;

/// <summary>One warning sign on an account, from data SAMSync holds: whether it fired and what was measured.</summary>
public sealed record HealthSignal(string Key, string Label, bool Fired, string Value);

/// <summary>
/// An account's health. Score, Rag, CheckedAt and Trend (the change since last week) are ORBIT's, exactly as ORBIT saved them, and
/// all null until ORBIT has scored the customer. Signals are SAMSync's warning signs beside it; they never change the score.
/// </summary>
public sealed record AccountHealth(string AccountId, int? Score, string? Rag, string? CheckedAt, IReadOnlyList<HealthSignal> Signals, int? Trend = null);

/// <summary>
/// There is one health score and it's ORBIT's (22 Dec 2026): SAMSync shows it everywhere and never works out its own.
/// Issue #172's signals stay as warning signs, from data SAMSync already holds. Their thresholds come from
/// <see cref="HealthScoreSettings"/> (defaults documented there). A person still decides when a customer is HOT.
/// </summary>
public static class AccountHealthRules
{
    public const string Green = "Green", Amber = "Amber", Red = "Red";

    public static IReadOnlyList<AccountHealth> Compute(
        IReadOnlyList<Account> accounts, IReadOnlyList<SupportCase> cases, IReadOnlyList<AccountRenewal> renewals,
        IReadOnlyList<AccountContact> contacts, IReadOnlyList<HotCustomerPeriod> hotPeriods, IReadOnlyList<OrbitIndicatorRow> orbit,
        HealthScoreSettings s, DateTimeOffset now,
        IReadOnlyDictionary<string, string> lastTouch,
        IReadOnlyList<MasterServer>? servers = null)
    {
        var orbitFor = OrbitIndicatorReader.ById(orbit);
        var casesBy = cases.ToLookup(c => c.AccountId);
        var renewalsBy = renewals.ToLookup(r => r.AccountId);
        var contactsBy = contacts.ToLookup(c => c.AccountId);
        var hotBy = hotPeriods.ToLookup(p => p.AccountId);
        return accounts.Select(a =>
        {
            var matchedServers = servers is null ? null : MatchServers(servers, a);
            return ComputeOne(a, casesBy[a.Id].ToList(), renewalsBy[a.Id].ToList(), contactsBy[a.Id].ToList(), hotBy[a.Id].ToList(),
                OrbitIndicatorReader.Map(orbitFor(a.Id)).TechnicalHealth, s, now, lastTouch.GetValueOrDefault(a.Id), matchedServers);
        }).ToList();
    }

    /// <summary>The one spike rule (the card's warning sign and Case analytics' drivers): this month's cases against the average month of the 90 days before it.</summary>
    public static bool IsSpike(int thisMonth, double average, HealthScoreSettings s)
        => thisMonth >= s.SpikeMinCases && thisMonth * 100.0 >= average * s.SpikePercent;

    /// <summary>This calendar month's cases so far, and the average month of the 90 days before it.</summary>
    public static (List<SupportCase> ThisMonth, double Average) MonthSoFar(IReadOnlyList<SupportCase> cases, DateOnly today)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var thisMonth = cases.Where(c => Date(c.OpenedAt) is { } d && d >= monthStart && d <= today).ToList();
        var prior = cases.Count(c => Date(c.OpenedAt) is { } d && d < monthStart && d >= monthStart.AddDays(-90));
        return (thisMonth, prior / 3.0);
    }

    private static List<MasterServer> MatchServers(IReadOnlyList<MasterServer> servers, Account account) =>
        servers.Where(srv =>
            srv.AccountId == account.Id
            || (srv.ImpactedAccounts?.Any(i => i.Id == account.Id) ?? false)
            || (srv.LinkedAccountIds?.Contains(account.Id) ?? false)
            || (srv.HostingType == "SPE"
                && !string.IsNullOrEmpty(srv.SpeEnvironment)
                && string.Equals(account.Platform, "SPE", StringComparison.OrdinalIgnoreCase)
                && string.Equals(account.PlatformLocation, srv.SpeEnvironment, StringComparison.Ordinal)))
            .ToList();

    public static AccountHealth ComputeOne(
        Account account, IReadOnlyList<SupportCase> cases, IReadOnlyList<AccountRenewal> renewals,
        IReadOnlyList<AccountContact> contacts, IReadOnlyList<HotCustomerPeriod> hotPeriods, OrbitTechnicalHealth? orbit,
        HealthScoreSettings s, DateTimeOffset now, string? lastTouch,
        IReadOnlyList<MasterServer>? accountServers = null)
    {
        var today = LondonClock.Date(now);
        var open = cases.Where(c => c.IsActive).ToList();

        var highPriority = open.Count(c => c.Priority is "P1" or "P2");
        var aged = open.Count(c => Date(c.OpenedAt) is { } d && today.DayNumber - d.DayNumber >= s.AgedCaseDays);

        var (monthCases, average) = MonthSoFar(cases, today);
        var thisMonth = monthCases.Count;
        var spike = IsSpike(thisMonth, average, s);

        var nextRenewal = renewals
            .Where(r => !r.Expired && Date(r.EndDate) is { } d && d >= today)
            .OrderBy(r => Date(r.EndDate))
            .FirstOrDefault();
        var renewalDays = nextRenewal is null ? (int?)null : Date(nextRenewal.EndDate)!.Value.DayNumber - today.DayNumber;
        var renewalFires = nextRenewal is { NoticeServed: false, Outcome: "Open" } && renewalDays <= s.RenewalWindowDays;

        // A lost or at-risk renewal stays a warning until a year after its end date
        var badRenewal = renewals
            .Where(r => r.Outcome is "At risk" or "Lost" && !(Date(r.EndDate) is { } d && d < today.AddDays(-365)))
            .OrderByDescending(r => r.Outcome == "Lost")
            .FirstOrDefault();

        var quietDays = Date(lastTouch) is { } touched ? today.DayNumber - touched.DayNumber : (int?)null;

        var main = contacts.FirstOrDefault(c => c.ContactRole == ContactRoles.Main) ?? contacts.FirstOrDefault(c => c.IsLeadContact);
        var inactiveDays = main is not null && Date(main.LastActivityDate) is { } last ? today.DayNumber - last.DayNumber : (int?)null;

        // Removed contacts aren't in the list, so a champion who was removed reads as none recorded.
        // No activity date means we can't tell, so it doesn't count as quiet.
        int? QuietFor(AccountContact c) => Date(c.LastActivityDate) is { } d ? today.DayNumber - d.DayNumber : null;
        HealthSignal AtRisk(string key, string role)
        {
            var people = contacts.Where(c => c.StakeholderRole == role).ToList();
            var fired = people.All(c => QuietFor(c) >= s.ChampionQuietDays);
            return Signal(key, $"{role} at risk", fired,
                people.Count == 0 ? $"No {role.ToLowerInvariant()} recorded"
                : fired ? string.Join(", ", people.Select(c => $"{c.FullName}: {QuietFor(c)} days"))
                : $"{role} active");
        }

        var cutoff = now.AddDays(-365);
        var hotSpells = hotPeriods.Count(p => HotCustomerRules.ParseSince(p.EndedAt) is not { } ended || ended >= cutoff);

        var signals = new List<HealthSignal>
        {
            Signal("highPriorityCases", "Open P1/P2 cases", highPriority > 0, $"{highPriority} open"),
            Signal("agedCases", $"Cases open {s.AgedCaseDays}+ days", aged > 0, $"{aged} open"),
            Signal("caseSpike", "Case spike this month", spike,
                $"{thisMonth} this month vs {average.ToString("0.#", CultureInfo.InvariantCulture)} a month"),
            Signal("renewalNoNotice", "Renewal due, no notice served", renewalFires,
                renewalDays is null ? "No upcoming renewal" : $"{renewalDays} days to renewal{(nextRenewal!.NoticeServed ? ", notice served" : "")}"),
            Signal("renewalOutcome", "Renewal at risk or lost", badRenewal is not null,
                badRenewal is null ? "No" : Date(badRenewal.EndDate) is { } end ? $"{badRenewal.Outcome} (ends {end:yyyy-MM-dd})" : badRenewal.Outcome),
            Signal("noRecentContact", "No recent contact logged", quietDays is null || quietDays >= s.NoContactDays,
                quietDays is null ? "Nothing logged" : $"Last logged {quietDays} days ago"),
            Signal("scoreFalling", "ORBIT score falling", orbit?.Trend <= -s.ScoreDropPoints,
                orbit?.Trend is int change ? $"{change:+0;-0;0} since last week" : "No trend yet"),
            Signal("inactiveContact", "Main contact inactive", inactiveDays >= s.InactiveContactDays,
                main is null ? "No main contact" : inactiveDays is null ? $"{main.FullName}: no activity date" : $"{main.FullName}: {inactiveDays} days"),
            AtRisk("championAtRisk", AccountItemValidation.Champion),
            AtRisk("decisionMakerAtRisk", AccountItemValidation.DecisionMaker),
            Signal("currentlyHot", "Currently HOT", account.IsHotCustomer, account.IsHotCustomer ? account.HotEscalationLevel ?? "HOT" : "No"),
            Signal("repeatHot", "HOT repeatedly in 12 months", hotSpells >= s.RepeatHotCount, $"{hotSpells} times"),
        };

        if (accountServers is not null)
        {
            var alerting = accountServers
                .Where(srv => srv.MonitorRag is "Red" or "Amber"
                    || srv.HardwareSpecStatus == "Red"
                    || srv.ApplicationVersionStatus == "Red")
                .ToList();
            if (alerting.Count > 0)
            {
                var summary = string.Join(", ", alerting.Take(3).Select(srv =>
                {
                    var label = srv.HostingType == "SPE" && !string.IsNullOrEmpty(srv.SpeEnvironment)
                        ? $"{srv.ServerName} (SPE {srv.SpeEnvironment})"
                        : srv.ServerName;
                    var worst = ServerMonitorRules.Worst(srv.MonitorRag ?? "Green", srv.HardwareSpecStatus, srv.ApplicationVersionStatus);
                    return $"{label}: {worst}";
                }));
                if (alerting.Count > 3) summary += $" (+{alerting.Count - 3} more)";
                signals.Add(Signal("hostedServerAlert", "Hosted server alert", true, summary));
            }
            else if (accountServers.Count > 0)
            {
                signals.Add(Signal("hostedServerAlert", "Hosted server alert", false, $"{accountServers.Count} healthy"));
            }
        }

        // The score and its colour come together or not at all, so a number never shows without ORBIT's own band beside it
        var rag = orbit?.Score is null ? null : orbit.Band switch { "green" => Green, "amber" => Amber, "red" => Red, _ => null };
        return new AccountHealth(account.Id, rag is null ? null : orbit!.Score, rag, rag is null ? null : orbit!.CheckedAt, signals,
            rag is null ? null : orbit!.Trend);
    }

    private static HealthSignal Signal(string key, string label, bool fired, string value) => new(key, label, fired, value);

    private static DateOnly? Date(string? value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)
            ? LondonClock.Date(d)
            : null;
}
