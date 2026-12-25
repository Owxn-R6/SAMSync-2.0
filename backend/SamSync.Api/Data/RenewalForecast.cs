using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Data;

/// <summary>One renewal in the forecast. Band is ORBIT's, as ORBIT saved it; Weight is from 0 to 1. Basis: yes (renewed or staying), no (lost or leaving), or band.</summary>
public sealed record RenewalForecastRow(
    string RenewalId, string AccountId, string AccountName, string EndDate, string DecideBy, int DaysToDecide,
    decimal? Value, string Band, string Basis, decimal Weight, decimal Weighted, decimal AtRisk);

/// <summary>Best: every renewal not lost renews. Worst: only the ones already renewed or that said they're staying.</summary>
public sealed record RenewalForecastSummary(int Months, int Count, int WithoutValue, decimal Value, decimal Weighted, decimal AtRisk, decimal Best, decimal Worst, IReadOnlyList<RenewalForecastRow> Rows);

/// <summary>
/// Issue #549: what the renewals still to come are worth, weighted by ORBIT's band for each customer (weights in
/// <see cref="HealthScoreSettings"/>). Sync never works out a score or a band: a customer ORBIT hasn't banded counts as unknown.
/// A renewal that's Renewed, or whose customer said Staying, counts in full; Lost or Leaving counts as nothing.
/// </summary>
public static class RenewalForecast
{
    public static RenewalForecastSummary Compute(IReadOnlyList<AccountRenewal> renewals, IReadOnlyList<OrbitIndicatorRow> orbit, HealthScoreSettings settings, DateOnly today, int months)
    {
        var orbitFor = OrbitIndicatorReader.ById(orbit);
        var until = today.AddMonths(months);
        var rows = renewals
            .Where(r => !r.Expired && DateOnly.TryParse(r.EndDate, out var end) && end >= today && end <= until)
            .Select(r =>
            {
                var band = OrbitIndicatorReader.Map(orbitFor(r.AccountId)).TechnicalHealth?.Band ?? "unknown";
                var basis = r.Outcome == "Lost" || r.Answer == "Leaving" ? "no" : r.Outcome == "Renewed" || r.Answer == "Staying" ? "yes" : "band";
                var weight = basis switch { "no" => 0m, "yes" => 1m, _ => settings.RenewalWeight(band) };
                var value = r.RenewalValue ?? 0m;
                var weighted = decimal.Round(value * weight, 2);
                // The decide-by day comes from NoticeDays (as ORBIT's does); with no notice recorded it's the end date
                var decide = string.IsNullOrEmpty(r.DecideBy) ? r.EndDate : r.DecideBy;
                return new RenewalForecastRow(r.Id, r.AccountId, r.AccountName, r.EndDate, decide, DateOnly.Parse(decide).DayNumber - today.DayNumber,
                    r.RenewalValue, band, basis, weight, weighted, value - weighted);
            })
            .OrderBy(x => x.DaysToDecide)
            .ToList();
        return new RenewalForecastSummary(months, rows.Count, rows.Count(x => x.Value is null),
            rows.Sum(x => x.Value ?? 0), rows.Sum(x => x.Weighted), rows.Sum(x => x.AtRisk),
            rows.Where(x => x.Basis != "no").Sum(x => x.Value ?? 0), rows.Where(x => x.Basis == "yes").Sum(x => x.Value ?? 0), rows);
    }
}
