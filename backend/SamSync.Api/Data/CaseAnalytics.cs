using System.Globalization;
using SamSync.Api.Models;

namespace SamSync.Api.Data;

/// <summary>
/// Issue #174: the Case analytics report, worked out on the server from the case list (GET /api/reports/case-analytics).
/// Dates are the UTC calendar dates the case list already gives (OpenedAt, ClosedAt as yyyy-MM-dd).
/// </summary>
public static class CaseAnalytics
{
    public sealed record Filters(DateOnly From, DateOnly To, string? AccountId, string? Owner, string? Source, string? Category);

    public sealed record MonthRow(string Month, int Opened, int Closed);
    public sealed record AgeingRow(string Priority, int Days0To7, int Days8To30, int Days31To90, int Over90, int Total);
    public sealed record CloseTimeRow(string Name, int Closed, double MedianDays);
    public sealed record CustomerRow(string AccountId, string AccountName, int Current, int Previous);

    public sealed record Result(
        string From, string To, string PreviousFrom, string PreviousTo,
        IReadOnlyList<MonthRow> Months,
        IReadOnlyList<AgeingRow> Ageing,
        IReadOnlyList<CloseTimeRow> CloseByPriority,
        IReadOnlyList<CloseTimeRow> CloseByCategory,
        IReadOnlyList<CustomerRow> TopCustomers);

    public const string Uncategorised = "Uncategorised";
    private const int TopCustomerCount = 10;

    public static Result Compute(IEnumerable<SupportCase> all, Filters f, DateOnly today)
    {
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
        var ageing = cases
            .Where(x => x.Case.IsActive)
            .Select(x => (x.Case.Priority, Band: Band(today.DayNumber - x.Opened!.Value.DayNumber)))
            .GroupBy(x => x.Priority)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AgeingRow(g.Key, g.Count(x => x.Band == 0), g.Count(x => x.Band == 1), g.Count(x => x.Band == 2), g.Count(x => x.Band == 3), g.Count()))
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

        return new Result(Iso(f.From), Iso(f.To), Iso(prevFrom), Iso(prevTo), months, ageing,
            CloseBy(c => c.Priority), CloseBy(c => c.Category ?? Uncategorised), topCustomers);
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
