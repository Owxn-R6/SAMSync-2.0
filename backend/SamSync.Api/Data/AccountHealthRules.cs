using System.Globalization;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Data;

/// <summary>One signal behind an account's health: whether it fired, what was measured and the points it took off.</summary>
public sealed record HealthSignal(string Key, string Label, bool Fired, string Value, int Points);

public sealed record AccountHealth(string AccountId, int Score, string Rag, IReadOnlyList<HealthSignal> Signals);

/// <summary>
/// Issue #172: a Red/Amber/Green health score per account from data SAMSync already holds. Thresholds and weights come
/// from <see cref="HealthScoreSettings"/> (defaults documented there). A person still decides when a customer is HOT.
/// shortcut: ORBIT and Snow Atlas scores are left out because they're read one account at a time; add a bulk read when wanted.
/// </summary>
public static class AccountHealthRules
{
    public const string Green = "Green", Amber = "Amber", Red = "Red";

    public static IReadOnlyList<AccountHealth> Compute(
        IReadOnlyList<Account> accounts, IReadOnlyList<SupportCase> cases, IReadOnlyList<AccountRenewal> renewals,
        IReadOnlyList<AccountContact> contacts, IReadOnlyList<HotCustomerPeriod> hotPeriods, HealthScoreSettings s, DateTimeOffset now)
    {
        var casesBy = cases.ToLookup(c => c.AccountId);
        var renewalsBy = renewals.ToLookup(r => r.AccountId);
        var contactsBy = contacts.ToLookup(c => c.AccountId);
        var hotBy = hotPeriods.ToLookup(p => p.AccountId);
        return accounts.Select(a => ComputeOne(a, casesBy[a.Id].ToList(), renewalsBy[a.Id].ToList(), contactsBy[a.Id].ToList(), hotBy[a.Id].ToList(), s, now)).ToList();
    }

    public static AccountHealth ComputeOne(
        Account account, IReadOnlyList<SupportCase> cases, IReadOnlyList<AccountRenewal> renewals,
        IReadOnlyList<AccountContact> contacts, IReadOnlyList<HotCustomerPeriod> hotPeriods, HealthScoreSettings s, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var open = cases.Where(c => c.IsActive).ToList();

        var highPriority = open.Count(c => c.Priority is "P1" or "P2");
        var aged = open.Count(c => Date(c.OpenedAt) is { } d && today.DayNumber - d.DayNumber >= s.AgedCaseDays);

        // This calendar month against the average month of the 90 days before it
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var thisMonth = cases.Count(c => Date(c.OpenedAt) is { } d && d >= monthStart && d <= today);
        var prior = cases.Count(c => Date(c.OpenedAt) is { } d && d < monthStart && d >= monthStart.AddDays(-90));
        var average = prior / 3.0;
        var spike = thisMonth >= s.SpikeMinCases && thisMonth * 100.0 >= average * s.SpikePercent;

        var nextRenewal = renewals
            .Where(r => !r.Expired && Date(r.EndDate) is { } d && d >= today)
            .OrderBy(r => Date(r.EndDate))
            .FirstOrDefault();
        var renewalDays = nextRenewal is null ? (int?)null : Date(nextRenewal.EndDate)!.Value.DayNumber - today.DayNumber;
        var renewalFires = nextRenewal is { NoticeServed: false } && renewalDays <= s.RenewalWindowDays;

        var main = contacts.FirstOrDefault(c => c.ContactRole == ContactRoles.Main) ?? contacts.FirstOrDefault(c => c.IsLeadContact);
        var inactiveDays = main is not null && Date(main.LastActivityDate) is { } last ? today.DayNumber - last.DayNumber : (int?)null;

        var cutoff = now.AddDays(-365);
        var hotSpells = hotPeriods.Count(p => HotCustomerRules.ParseSince(p.EndedAt) is not { } ended || ended >= cutoff);

        var signals = new List<HealthSignal>
        {
            Signal("highPriorityCases", "Open P1/P2 cases", highPriority > 0, $"{highPriority} open", s.WeightHighPriorityCases),
            Signal("agedCases", $"Cases open {s.AgedCaseDays}+ days", aged > 0, $"{aged} open", s.WeightAgedCases),
            Signal("caseSpike", "Case spike this month", spike,
                $"{thisMonth} this month vs {average.ToString("0.#", CultureInfo.InvariantCulture)} a month", s.WeightCaseSpike),
            Signal("renewalNoNotice", "Renewal due, no notice served", renewalFires,
                renewalDays is null ? "No upcoming renewal" : $"{renewalDays} days to renewal{(nextRenewal!.NoticeServed ? ", notice served" : "")}", s.WeightRenewalNoNotice),
            Signal("inactiveContact", "Main contact inactive", inactiveDays >= s.InactiveContactDays,
                main is null ? "No main contact" : inactiveDays is null ? $"{main.FullName}: no activity date" : $"{main.FullName}: {inactiveDays} days", s.WeightInactiveContact),
            Signal("currentlyHot", "Currently HOT", account.IsHotCustomer, account.IsHotCustomer ? account.HotEscalationLevel ?? "HOT" : "No", s.WeightCurrentlyHot),
            Signal("repeatHot", "HOT repeatedly in 12 months", hotSpells >= s.RepeatHotCount, $"{hotSpells} times", s.WeightRepeatHot),
        };

        var score = Math.Max(0, 100 - signals.Sum(x => x.Points));
        var rag = score < s.RedBelow ? Red : score < s.AmberBelow ? Amber : Green;
        return new AccountHealth(account.Id, score, rag, signals);
    }

    private static HealthSignal Signal(string key, string label, bool fired, string value, int weight)
        => new(key, label, fired, value, fired ? weight : 0);

    private static DateOnly? Date(string? value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)
            ? DateOnly.FromDateTime(d.UtcDateTime)
            : null;
}
