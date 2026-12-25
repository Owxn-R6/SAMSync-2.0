// The last day a customer can decide, from the day their deal ends and how much notice their service needs.
// Also compiled into backend/SamSync.Api and backend/SamSync.Automation (linked, not copied), so ORBIT and Sync can never show different days. Build both when you change it
using System;

public static class NoticeDays
{
    // KEEP IN STEP: the notice_unit check in db/118
    public static readonly string[] Units = { "days", "working days", "months" };

    // Null when nobody has said how much notice their service needs
    public static DateTime? LastDay(DateTime end, int? amount, string unit)
    {
        if (amount == null || amount < 1) return null;
        end = end.Date;
        if (unit == "months") return end.AddMonths(-amount.Value);
        if (unit != "working days") return end.AddDays(-amount.Value);
        for (int left = amount.Value; left > 0; ) { end = end.AddDays(-1); if (IsWorkingDay(end)) left--; }
        return end;
    }

    public static bool IsWorkingDay(DateTime d) { return d.DayOfWeek != DayOfWeek.Saturday && d.DayOfWeek != DayOfWeek.Sunday && !IsBankHoliday(d.Date); }

    // England and Wales. One-off extra days, such as a coronation, aren't known here
    public static bool IsBankHoliday(DateTime d)
    {
        var easter = Easter(d.Year);
        if (d == easter.AddDays(-2) || d == easter.AddDays(1)) return true;
        bool monday = d.DayOfWeek == DayOfWeek.Monday;
        if (monday && ((d.Month == 5 && (d.Day <= 7 || d.Day >= 25)) || (d.Month == 8 && d.Day >= 25))) return true;
        // On a weekend, the next weekday is taken instead. Christmas and Boxing Day together can take the Monday and the Tuesday
        if (d.Month == 1) return d.Day == 1 ? IsWeekday(d) : d.Day <= 3 && monday;
        if (d.Month != 12 || !IsWeekday(d)) return false;
        return d.Day == 25 || d.Day == 26 || (d.Day == 27 || d.Day == 28) && (monday || d.DayOfWeek == DayOfWeek.Tuesday);
    }
    static bool IsWeekday(DateTime d) { return d.DayOfWeek != DayOfWeek.Saturday && d.DayOfWeek != DayOfWeek.Sunday; }

    // Easter Sunday, by the anonymous Gregorian method
    static DateTime Easter(int y)
    {
        int a = y % 19, b = y / 100, c = y % 100, h = (19 * a + b - b / 4 - (b - (b + 8) / 25 + 1) / 3 + 15) % 30, l = (32 + 2 * (b % 4) + 2 * (c / 4) - h - c % 4) % 7, m = (a + 11 * h + 22 * l) / 451;
        return new DateTime(y, (h + l - 7 * m + 114) / 31, (h + l - 7 * m + 114) % 31 + 1);
    }
}