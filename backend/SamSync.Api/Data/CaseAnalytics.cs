using System.Globalization;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Data;

/// <summary>
/// Issue #174: the Case analytics report, worked out on the server from the case list (GET /api/reports/case-analytics).
/// Dates are the UTC calendar dates the case list already gives (OpenedAt, ClosedAt as yyyy-MM-dd).
/// KEEP IN STEP with frontend/src/utils/caseAnalyticsDrill.ts, which lists the cases behind each figure.
/// </summary>
public static class CaseAnalytics
{
    public sealed record Filters(DateOnly From, DateOnly To, string? AccountId, string? Owner, string? Source, string? Category);

    public sealed record MonthRow(string Month, int Opened, int Closed);
    public sealed record AgeingRow(string Name, int Days0To7, int Days8To30, int Days31To90, int Over90, int Total);
    public sealed record CloseTimeRow(string Name, int Closed, double MedianDays);
    public sealed record CustomerRow(string AccountId, string AccountName, int Current, int Previous);

    /// <summary>Vendor cases from one source: closed in the range (raised to closed) and still open today.</summary>
    public sealed record VendorRow(string Source, int Closed, double MedianDays, int Open, double MedianOpenDays);
    /// <summary>Cases opened per month; Counts lines up with Result.Months.</summary>
    public sealed record TrendRow(string Id, string Name, IReadOnlyList<int> Counts, int Total);

    public sealed record Result(
        string From, string To, string PreviousFrom, string PreviousTo,
        IReadOnlyList<MonthRow> Months,
        IReadOnlyList<AgeingRow> Ageing,
        IReadOnlyList<CloseTimeRow> CloseByPriority,
        IReadOnlyList<CloseTimeRow> CloseByCategory,
        IReadOnlyList<CustomerRow> TopCustomers,
        IReadOnlyList<AgeingRow> AgeingByOwner,
        IReadOnlyList<VendorRow> Vendor,
        IReadOnlyList<TrendRow> CategoryTrend,
        IReadOnlyList<TrendRow> CustomerMonthly,
        IReadOnlyList<TrendRow> ProductTrend,
        IReadOnlyDictionary<string, string> CaseProducts,
        DriverSummary Drivers);

    public sealed record CaseRef(string Id, string CaseNumber, string AccountName, string ShortDescription);
    /// <summary>One category, product or customer this month against its average month of the 90 days before, with this month's cases.</summary>
    public sealed record DriverRow(string Kind, string Id, string Name, int ThisMonth, double Average, bool Spike, IReadOnlyList<CaseRef> Cases);
    public sealed record DriverSummary(string Month, int ThisMonth, double Average, bool Spike, int SpikePercent, int SpikeMinCases, IReadOnlyList<DriverRow> Rows);

    public const int DriversPerKind = 5;

    public const string Uncategorised = "Uncategorised";
    public const string Unassigned = "Unassigned";
    private const int TopCustomerCount = 10;

    public static Result Compute(IEnumerable<SupportCase> all, Filters f, DateOnly today,
        HealthScoreSettings? spikes = null, IReadOnlyDictionary<string, string>? products = null)
    {
        // A case has no product of its own: it's known only through a problem it's linked to (samsync.problems.product)
        string? ProductOf(SupportCase c) => products?.GetValueOrDefault(c.Id);
        var cases = all
            .Where(c => Matches(c.AccountId, f.AccountId) && Matches(c.AssignedUser, f.Owner) && Matches(c.CaseSource, f.Source)
                && Matches(c.Category ?? Uncategorised, f.Category))
            .Select(c => (Case: c, Opened: Date(c.OpenedAt), Closed: Date(c.ClosedAt)))
            .Where(x => x.Opened is not null)
            .ToList();

        bool InRange(DateOnly? d) => d is { } v && v >= f.From && v <= f.To;

        var months = new List<MonthRow>();
        for (var m = new DateOnly(f.From.Year, f.From.Month, 1); m <= f.To; m = m.AddMonths(1))
        {
            var key = m;
            bool Same(DateOnly? d) => d is { } v && v.Year == key.Year && v.Month == key.Month && InRange(v);
            months.Add(new MonthRow(m.ToString("yyyy-MM", CultureInfo.InvariantCulture), cases.Count(x => Same(x.Opened)), cases.Count(x => Same(x.Closed))));
        }

        // Ageing is today's open cases, whatever the date range
        var open = cases.Where(x => x.Case.IsActive)
            .Select(x => (x.Case, Days: today.DayNumber - x.Opened!.Value.DayNumber))
            .ToList();
        List<AgeingRow> AgeBy(Func<SupportCase, string> key) => open
            .GroupBy(x => key(x.Case), x => Band(x.Days), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AgeingRow(g.Key, g.Count(b => b == 0), g.Count(b => b == 1), g.Count(b => b == 2), g.Count(b => b == 3), g.Count()))
            .ToList();

        var closed = cases.Where(x => InRange(x.Closed))
            .Select(x => (x.Case, Days: Math.Max(0, x.Closed!.Value.DayNumber - x.Opened!.Value.DayNumber)))
            .ToList();
        List<CloseTimeRow> CloseBy(Func<SupportCase, string> key) => closed
            .GroupBy(x => key(x.Case))
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CloseTimeRow(g.Key, g.Count(), Median(g.Select(x => x.Days))))
            .ToList();

        var length = f.To.DayNumber - f.From.DayNumber + 1;
        var prevTo = f.From.AddDays(-1);
        var prevFrom = prevTo.AddDays(1 - length);
        // Per customer: only cases with a customer, so never an unmapped ServiceNow case (isUnmappedServiceNowCase in the site)
        var topCustomers = cases
            .Where(x => !string.IsNullOrWhiteSpace(x.Case.AccountId))
            .GroupBy(x => x.Case.AccountId)
            .Select(g => new CustomerRow(
                g.Key,
                g.Select(x => x.Case.AccountName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? g.Key,
                g.Count(x => InRange(x.Opened)),
                g.Count(x => x.Opened >= prevFrom && x.Opened <= prevTo)))
            .Where(r => r.Current > 0)
            .OrderByDescending(r => r.Current).ThenBy(r => r.AccountName, StringComparer.OrdinalIgnoreCase)
            .Take(TopCustomerCount)
            .ToList();

        // No vendor response time is recorded, so turnaround is raised to closed
        var vendor = cases.Where(x => x.Case.IsVendorCase)
            .Select(x => x.Case.CaseSource)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(source =>
            {
                bool Ours(SupportCase c) => c.IsVendorCase && string.Equals(c.CaseSource, source, StringComparison.OrdinalIgnoreCase);
                var done = closed.Where(x => Ours(x.Case)).Select(x => x.Days).ToList();
                var waiting = open.Where(x => Ours(x.Case)).Select(x => x.Days).ToList();
                return new VendorRow(source, done.Count, Median(done), waiting.Count, Median(waiting));
            })
            .Where(r => r.Closed > 0 || r.Open > 0)
            .ToList();

        var opened = cases.Where(x => InRange(x.Opened)).ToList();
        var monthIndex = months.Select((m, i) => (m.Month, i)).ToDictionary(x => x.Month, x => x.i);
        List<TrendRow> Trend(IEnumerable<(SupportCase Case, DateOnly? Opened, DateOnly? Closed)> source, Func<SupportCase, string> id, Func<SupportCase, string> name) => source
            .GroupBy(x => id(x.Case), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var counts = new int[months.Count];
                foreach (var x in g) counts[monthIndex[x.Opened!.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture)]]++;
                var label = g.Select(x => name(x.Case)).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? g.Key;
                return new TrendRow(g.Key, label, counts, g.Count());
            })
            .OrderByDescending(r => r.Total).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new Result(Iso(f.From), Iso(f.To), Iso(prevFrom), Iso(prevTo), months, AgeBy(c => c.Priority),
            CloseBy(c => c.Priority), CloseBy(c => c.Category ?? Uncategorised), topCustomers,
            AgeBy(c => string.IsNullOrWhiteSpace(c.AssignedUser) ? Unassigned : c.AssignedUser.Trim())
                .OrderByDescending(r => r.Total).ToList(),
            vendor,
            Trend(opened, c => c.Category ?? Uncategorised, c => c.Category ?? Uncategorised),
            Trend(opened.Where(x => !string.IsNullOrWhiteSpace(x.Case.AccountId)), c => c.AccountId, c => c.AccountName),
            Trend(opened.Where(x => ProductOf(x.Case) is not null), c => ProductOf(c)!, c => ProductOf(c)!),
            cases.Where(x => ProductOf(x.Case) is not null).ToDictionary(x => x.Case.Id, x => ProductOf(x.Case)!),
            Drivers(cases.Select(x => (x.Case, x.Opened!.Value)).ToList(), today, spikes ?? new(), ProductOf));
    }

    /// <summary>This calendar month so far against the average month of the 90 days before it, whatever the date range: the spike rule of AccountHealthRules.</summary>
    private static DriverSummary Drivers(IReadOnlyList<(SupportCase Case, DateOnly Opened)> cases, DateOnly today, HealthScoreSettings s, Func<SupportCase, string?> productOf)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var recent = cases.Where(x => x.Opened >= monthStart.AddDays(-90) && x.Opened <= today).ToList();
        bool ThisMonth((SupportCase Case, DateOnly Opened) x) => x.Opened >= monthStart;

        IEnumerable<DriverRow> By(string kind, Func<SupportCase, string?> id, Func<SupportCase, string> name) => recent
            .Where(x => !string.IsNullOrWhiteSpace(id(x.Case)))
            .GroupBy(x => id(x.Case)!, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var now = g.Where(ThisMonth).Select(x => x.Case).ToList();
                var average = (g.Count() - now.Count) / 3.0;
                return new DriverRow(kind, g.Key, g.Select(x => name(x.Case)).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? g.Key,
                    now.Count, average, AccountHealthRules.IsSpike(now.Count, average, s),
                    now.Select(c => new CaseRef(c.Id, c.CaseNumber, c.AccountName, c.ShortDescription)).ToList());
            })
            .Where(r => r.Spike || r.ThisMonth != r.Average)
            // Every spike, then the biggest changes either way
            .OrderByDescending(r => r.Spike).ThenByDescending(r => Math.Abs(r.ThisMonth - r.Average)).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Where((r, i) => r.Spike || i < DriversPerKind);

        var count = recent.Count(ThisMonth);
        var usual = (recent.Count - count) / 3.0;
        return new DriverSummary(monthStart.ToString("yyyy-MM", CultureInfo.InvariantCulture), count, usual, AccountHealthRules.IsSpike(count, usual, s),
            s.SpikePercent, s.SpikeMinCases,
            [.. By("Category", c => c.Category ?? Uncategorised, c => c.Category ?? Uncategorised),
             .. By("Product", productOf, c => productOf(c)!),
             .. By("Customer", c => c.AccountId, c => c.AccountName)]);
    }

    /// <summary>0: 0–7 days, 1: 8–30, 2: 31–90, 3: over 90.</summary>
    public static int Band(int ageDays) => ageDays <= 7 ? 0 : ageDays <= 30 ? 1 : ageDays <= 90 ? 2 : 3;

    public static double Median(IEnumerable<int> values)
    {
        var v = values.Order().ToArray();
        if (v.Length == 0) return 0;
        var mid = v.Length / 2;
        return v.Length % 2 == 1 ? v[mid] : (v[mid - 1] + v[mid]) / 2.0;
    }

    private static bool Matches(string? value, string? filter)
        => string.IsNullOrWhiteSpace(filter) || string.Equals(value?.Trim(), filter.Trim(), StringComparison.OrdinalIgnoreCase);

    private static DateOnly? Date(string? value)
        => value is { Length: >= 10 } && DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
