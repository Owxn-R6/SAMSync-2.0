namespace SamSyncOrbit.SharedData.Automation;

/// <summary>Five-field cron (minute hour day month weekday) in UK time. Supports *, lists, ranges and /steps.</summary>
public sealed class CronSchedule
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private readonly SortedSet<int> _minutes, _hours, _days, _months, _weekdays;
    private readonly bool _anyDay, _anyWeekday;

    private CronSchedule(SortedSet<int>[] f, bool anyDay, bool anyWeekday)
    {
        (_minutes, _hours, _days, _months, _weekdays) = (f[0], f[1], f[2], f[3], f[4]);
        (_anyDay, _anyWeekday) = (anyDay, anyWeekday);
    }

    public static CronSchedule? TryParse(string? text)
    {
        var parts = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5) return null;
        (int Min, int Max)[] ranges = [(0, 59), (0, 23), (1, 31), (1, 12), (0, 7)];
        var fields = new SortedSet<int>[5];
        for (var i = 0; i < 5; i++)
        {
            fields[i] = [];
            foreach (var item in parts[i].Split(','))
            {
                var stepped = item.Split('/');
                var step = 1;
                if (stepped.Length > 2 || (stepped.Length == 2 && (!int.TryParse(stepped[1], out step) || step < 1 || step > 59))) return null;
                var (from, to) = ranges[i];
                if (stepped[0] != "*")
                {
                    var ends = stepped[0].Split('-');
                    if (ends.Length > 2 || !int.TryParse(ends[0], out from)) return null;
                    to = from;
                    if (ends.Length == 2 && !int.TryParse(ends[1], out to)) return null;
                    else if (ends.Length == 1 && stepped.Length == 2) to = ranges[i].Max;
                    if (from < ranges[i].Min || to > ranges[i].Max || from > to) return null;
                }
                for (var v = from; v <= to; v += step) fields[i].Add(v);
            }
        }
        if (fields[4].Remove(7)) fields[4].Add(0);
        return new CronSchedule(fields, parts[2].StartsWith('*'), parts[4].StartsWith('*'));
    }

    /// <summary>True when a scheduled time falls after <paramref name="since"/> and no later than <paramref name="now"/>.</summary>
    public bool IsDue(DateTimeOffset since, DateTimeOffset now)
    {
        if (now - since > TimeSpan.FromDays(366)) since = now.AddDays(-366);
        var day = TimeZoneInfo.ConvertTime(since, Zone).Date;
        var last = TimeZoneInfo.ConvertTime(now, Zone).Date;
        for (; day <= last; day = day.AddDays(1))
        {
            if (!_months.Contains(day.Month) || !DayMatches(day)) continue;
            foreach (var hour in _hours)
            {
                foreach (var minute in _minutes)
                {
                    var local = day.AddHours(hour).AddMinutes(minute);
                    // The hour skipped when the clocks go forward runs an hour later
                    if (Zone.IsInvalidTime(local)) local = local.AddHours(1);
                    var at = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, Zone), TimeSpan.Zero);
                    if (at > since && at <= now) return true;
                }
            }
        }
        return false;
    }

    // Standard cron: when both day-of-month and weekday are restricted, either one is enough
    private bool DayMatches(DateTime day)
    {
        var date = _days.Contains(day.Day);
        var weekday = _weekdays.Contains((int)day.DayOfWeek);
        return _anyDay || _anyWeekday ? date && weekday : date || weekday;
    }
}
