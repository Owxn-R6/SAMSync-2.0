using System.Globalization;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

/// <summary>
/// One plain reason a renewal may be at risk. <see cref="Facts"/> is what it rests on: marked as known, the factor stays
/// hidden until this changes. <see cref="Tab"/> is the account page tab with its records; <see cref="Cases"/> lists them for a spike.
/// </summary>
public sealed record RiskFactor(string Key, string Label, string Facts, string Tab, IReadOnlyList<CaseAnalytics.CaseRef>? Cases = null);

/// <summary>
/// Issue #682, "Renewal and churn risk signals": rules only, account-level facts only (no person is named, no survey comment),
/// and no score of its own. The thresholds are the warning signs' (<see cref="HealthScoreSettings"/>).
/// KEEP IN STEP with riskFactors in orbit/web/northstar/pages/customer/risk-signals.js: the same rules, words and facts,
/// so a factor marked as known in one app is hidden in the other.
/// </summary>
public static class RiskSignals
{
    public static List<RiskFactor> Compute(
        IReadOnlyList<SupportCase> cases, string? lastTouch, IReadOnlyList<AccountContact> contacts, IReadOnlyList<SharedLicenceDrift> drift,
        Controllers.ContactSurveysController.Summary? survey, OrbitTechnicalHealth? orbit, HealthScoreSettings s, DateOnly today)
    {
        var factors = new List<RiskFactor>();
        var inv = CultureInfo.InvariantCulture;

        var (month, average) = AccountHealthRules.MonthSoFar(cases, today);
        if (AccountHealthRules.IsSpike(month.Count, average, s))
            factors.Add(new("caseSpike",
                average > 0 ? $"Cases up {Math.Round((month.Count / average - 1) * 100, MidpointRounding.AwayFromZero).ToString(inv)}% on the 90-day average"
                    : $"{month.Count} cases this month, none in the 90 days before",
                $"{today.ToString("yyyy-MM", inv)}:{month.Count}", "cases",
                month.Select(c => new CaseAnalytics.CaseRef(c.Id, c.CaseNumber, c.AccountName, c.ShortDescription)).ToList()));

        var quiet = Day(lastTouch) is { } touched ? today.DayNumber - touched.DayNumber : (int?)null;
        if (quiet is null || quiet >= s.NoContactDays)
            factors.Add(new("noActivity", quiet is null ? "No activity logged" : $"No activity for {quiet} days",
                Day(lastTouch)?.ToString("yyyy-MM-dd", inv) ?? "never", "timeline"));

        // Every champion quiet. None recorded, or one with no activity date, means we can't tell
        var champions = contacts.Where(c => c.StakeholderRole == AccountItemValidation.Champion).Select(c => Day(c.LastActivityDate)).ToList();
        if (champions.Count > 0 && champions.All(d => d is not null) && champions.Max() is { } last && today.DayNumber - last.DayNumber >= s.ChampionQuietDays)
            factors.Add(new("championQuiet", $"Champion quiet for {today.DayNumber - last.DayNumber} days", last.ToString("yyyy-MM-dd", inv), "summary"));

        if (drift.Count > 0)
            factors.Add(new("licenceShortfall",
                "Licence shortfall growing: " + string.Join(", ", drift.OrderByDescending(d => d.Shortfall - d.WasShortfall).ThenBy(d => d.Publisher, StringComparer.Ordinal)
                    .Select(d => $"{d.Publisher} +{d.Shortfall - d.WasShortfall}")),
                string.Join(",", drift.Select(d => $"{d.Publisher}:{d.Shortfall}").Order(StringComparer.Ordinal)), "snowatlas"));

        // Low: more detractors than promoters, or satisfaction under the middle of 1 to 5
        var lowNps = survey?.Nps < 0;
        var lowCsat = survey?.CsatAverage < 3;
        if (lowNps || lowCsat)
            factors.Add(new("lowSurvey",
                "Low survey score: " + string.Join(", ", new[]
                {
                    lowNps ? $"NPS {survey!.Nps}" : null,
                    lowCsat ? $"CSAT {survey!.CsatAverage!.Value.ToString("0.0", inv)} of 5" : null,
                }.OfType<string>()),
                $"{survey!.LastResponseOn?.ToString("yyyy-MM-dd", inv)}|{survey.Nps}|{survey.CsatAverage?.ToString("0.0", inv)}", "summary"));

        if (orbit is { Score: { } score, Trend: { } trend } && trend <= -s.ScoreDropPoints)
            factors.Add(new("scoreFalling", $"ORBIT score down {-trend} since last week", score.ToString(inv), "summary"));

        return factors;
    }

    private static DateOnly? Day(string? value)
        => value is { Length: >= 10 } && DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
