using System.Collections.Concurrent;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #150: UK working time, Monday to Friday 09:00 to 17:30 (Europe/London), without England and Wales bank holidays.
/// The same working day the Statement of Work uses (SowTemplate.cs).
/// </summary>
public static class WorkingTime
{
    public const double HoursPerDay = 8.5;
    private static readonly TimeOnly DayStart = new(9, 0), DayEnd = new(17, 30);
    private static readonly TimeZoneInfo Uk = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    private static readonly ConcurrentDictionary<int, HashSet<DateOnly>> Holidays = new();

    public static bool IsWorkingDay(DateOnly day)
        => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !BankHolidays(day.Year).Contains(day);

    /// <summary>Working hours between two moments; 0 when <paramref name="to"/> is not later.</summary>
    public static double HoursBetween(DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from) return 0;
        // UK wall-clock time: the clocks change at night, outside working hours, so the wall-clock difference is right
        var a = TimeZoneInfo.ConvertTime(from, Uk).DateTime;
        var b = TimeZoneInfo.ConvertTime(to, Uk).DateTime;
        var total = 0.0;
        for (var day = DateOnly.FromDateTime(a); day <= DateOnly.FromDateTime(b); day = day.AddDays(1))
        {
            if (!IsWorkingDay(day)) continue;
            var start = day.ToDateTime(DayStart);
            var end = day.ToDateTime(DayEnd);
            var s = a > start ? a : start;
            var e = b < end ? b : end;
            if (e > s) total += (e - s).TotalHours;
        }
        return total;
    }

    /// <summary>
    /// England and Wales bank holidays, from the standing rules: New Year's Day, Good Friday, Easter Monday, the first and last
    /// Mondays in May, the last Monday in August, Christmas Day and Boxing Day, with a weekday substitute for one on a weekend.
    /// shortcut: one-off changes (e.g. a coronation or jubilee) aren't known; add them here when announced.
    /// </summary>
    public static IReadOnlySet<DateOnly> BankHolidays(int year) => Holidays.GetOrAdd(year, y =>
    {
        var easter = EasterSunday(y);
        var days = new HashSet<DateOnly>
        {
            easter.AddDays(-2), easter.AddDays(1),
            FirstMonday(new DateOnly(y, 5, 1)),
            FirstMonday(new DateOnly(y, 5, 25)),
            FirstMonday(new DateOnly(y, 8, 25))
        };
        DateOnly[] fixedDays = [new(y, 1, 1), new(y, 12, 25), new(y, 12, 26)];
        foreach (var d in fixedDays.Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))) days.Add(d);
        // In order, so Christmas on a Saturday is Monday and Boxing Day on the Sunday is Tuesday
        foreach (var d in fixedDays.Where(d => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday))
        {
            var sub = d.AddDays(1);
            while (sub.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || days.Contains(sub)) sub = sub.AddDays(1);
            days.Add(sub);
        }
        return days;
    });

    private static DateOnly FirstMonday(DateOnly from) => from.AddDays(((int)DayOfWeek.Monday - (int)from.DayOfWeek + 7) % 7);

    // The Gregorian computus (Meeus/Jones/Butcher)
    private static DateOnly EasterSunday(int y)
    {
        int a = y % 19, b = y / 100, c = y % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        return new DateOnly(y, (h + l - 7 * m + 114) / 31, (h + l - 7 * m + 114) % 31 + 1);
    }
}
