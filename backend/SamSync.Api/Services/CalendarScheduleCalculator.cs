using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Services;

/// <summary>When a customer's last review is and how often they have one. No last review: their service doesn't include any.</summary>
public sealed record ServiceReviews(DateOnly? Last, int Months);

/// <summary>A meeting's time as people in the UK say it. The database keeps the exact moment, so the clocks changing can't move it.</summary>
public static class UkTime
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static string? Clock(DateTimeOffset? at) => at is DateTimeOffset t ? TimeZoneInfo.ConvertTime(t, Zone).ToString("HH:mm") : null;

    public static DateTimeOffset At(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }
}

/// <summary>The scheduling rules: what a valid rule is, where its anchor date comes from and when its occurrences fall.</summary>
public static class CalendarScheduleCalculator
{
    // KEEP IN STEP: ck_calendar_event_type in db/118, CalendarRuleEventType in frontend/src/types.ts and MeetingKinds in orbit/src/Orbit.Core/Journey.cs
    public static readonly HashSet<string> ValidEventTypes = new(StringComparer.Ordinal)
    {
        "Healthcheck", "QBR", "Reminder", "Consultancy", "Custom", "Call", "Check-in", "Kick-off", "Sign-off", "Session"
    };

    /// <summary>A review every so many months, from the customer's plan or service. The interval is then months, not days. Never a rule's own cadence, so not in the list below.</summary>
    public const string EveryMonths = "Months";

    /// <summary>The last review falls this long before the customer has to decide, so there's time to put right what comes up.</summary>
    public const int ReviewBeforeDeciding = 30;

    public static readonly HashSet<string> ValidCadenceTypes = new(StringComparer.Ordinal)
    {
        "Quarterly", "SemiAnnual", "Annual", "CustomDays"
    };

    public static readonly HashSet<string> ValidAnchorSources = new(StringComparer.Ordinal)
    {
        "RenewalDate", "LicenseEndDate", "Manual"
    };

    public static readonly HashSet<string> ValidStatuses = new(StringComparer.Ordinal)
    {
        "Planned", "Confirmed", "Completed", "Cancelled"
    };

    public static void ValidateRuleRequest(UpsertCalendarRuleRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            throw new ArgumentException("Rule name is required.");
        }
        if (!ValidEventTypes.Contains(req.EventType))
        {
            throw new ArgumentException($"Invalid eventType '{req.EventType}'.");
        }
        if (!ValidCadenceTypes.Contains(req.CadenceType))
        {
            throw new ArgumentException($"Invalid cadenceType '{req.CadenceType}'.");
        }
        if (!ValidAnchorSources.Contains(req.AnchorSource))
        {
            throw new ArgumentException($"Invalid anchorSource '{req.AnchorSource}'.");
        }
        if (req.CadenceType == "CustomDays" && (req.CustomIntervalDays is null || req.CustomIntervalDays < 1 || req.CustomIntervalDays > 1825))
        {
            throw new ArgumentException("customIntervalDays must be between 1 and 1825 when cadenceType is CustomDays.");
        }
        if (req.HorizonMonths < 1 || req.HorizonMonths > 60)
        {
            throw new ArgumentException("horizonMonths must be between 1 and 60.");
        }
    }

    /// <summary>The moment a meeting starts, from a UK time like 14:30 on its day. Empty: no time set.</summary>
    public static DateTimeOffset? StartFrom(string? time, DateOnly day)
    {
        if (string.IsNullOrWhiteSpace(time)) return null;
        if (!TimeOnly.TryParseExact(time.Trim(), "HH:mm", out var t)) throw new ArgumentException("startTime must be a time like 14:30.");
        return UkTime.At(day, t);
    }

    public static DateOnly AddCadence(DateOnly baseDate, int index, string cadenceType, int? customIntervalDays)
    {
        // A negative index counts back from the base date
        return cadenceType switch
        {
            "Quarterly" => baseDate.AddMonths(3 * index),
            "SemiAnnual" => baseDate.AddMonths(6 * index),
            "Annual" => baseDate.AddYears(index),
            "CustomDays" => baseDate.AddDays((customIntervalDays ?? 90) * index),
            EveryMonths => baseDate.AddMonths((customIntervalDays ?? 12) * index),
            _ => baseDate.AddYears(index)
        };
    }

    public static (DateOnly? Anchor, string? Kind) ResolveAnchorDate(
        string anchorSource,
        DateOnly? customAnchor,
        DateOnly? accountRenewalDate,
        IReadOnlyList<(DateOnly EndDate, bool IsExpired)> renewals,
        DateOnly today)
    {
        if (customAnchor.HasValue)
        {
            return (customAnchor.Value, "CustomAnchor");
        }

        DateOnly? upcomingLicenseEnd = renewals
            .Where(r => !r.IsExpired && r.EndDate >= today)
            .OrderBy(r => r.EndDate)
            .Select(r => (DateOnly?)r.EndDate)
            .FirstOrDefault();

        DateOnly? latestLicenseEnd = renewals
            .OrderByDescending(r => r.EndDate)
            .Select(r => (DateOnly?)r.EndDate)
            .FirstOrDefault();

        return anchorSource switch
        {
            "LicenseEndDate" => upcomingLicenseEnd is not null
                ? (upcomingLicenseEnd, "LicenseEndDate")
                : latestLicenseEnd is not null
                    ? (latestLicenseEnd, "LicenseEndDate")
                    : accountRenewalDate is not null
                        ? (accountRenewalDate, "RenewalDate")
                        : (null, null),
            "RenewalDate" => accountRenewalDate is not null
                ? (accountRenewalDate, "RenewalDate")
                : upcomingLicenseEnd is not null
                    ? (upcomingLicenseEnd, "LicenseEndDate")
                    : latestLicenseEnd is not null
                        ? (latestLicenseEnd, "LicenseEndDate")
                        : (null, null),
            _ => (null, null)
        };
    }

    public static List<(int OccurrenceIndex, DateOnly Date)> ComputeOccurrenceDates(
        DateOnly anchorDate,
        bool isCustomAnchor,
        int ruleOffsetDays,
        int staggerOffsetDays,
        string cadenceType,
        int? customIntervalDays,
        DateOnly windowStart,
        DateOnly windowEnd)
    {
        var baseDate = isCustomAnchor
            ? anchorDate.AddDays(staggerOffsetDays)
            : anchorDate.AddDays(ruleOffsetDays + staggerOffsetDays);

        var results = new List<(int, DateOnly)>();
        const int maxOccurrences = 240;
        // Counts steps, not results, only as a guard: an old anchor with a short interval needs many steps to reach the window.
        const int maxIterations = 100_000;

        // The anchor is usually the day a licence ends, so this year's dates fall before it. A date somebody pinned is a start, so nothing goes before that.
        if (!isCustomAnchor)
        {
            for (var index = -1; index > -maxIterations; index--)
            {
                var dt = AddCadence(baseDate, index, cadenceType, customIntervalDays);
                if (dt < windowStart)
                {
                    break;
                }
                if (dt <= windowEnd)
                {
                    results.Add((index, dt));
                }
            }
            results.Reverse();
            if (results.Count > maxOccurrences)
            {
                results.RemoveRange(maxOccurrences, results.Count - maxOccurrences);
            }
        }

        for (var index = 0; index < maxIterations && results.Count < maxOccurrences; index++)
        {
            var dt = AddCadence(baseDate, index, cadenceType, customIntervalDays);
            if (dt > windowEnd)
            {
                break;
            }
            if (dt >= windowStart)
            {
                results.Add((index, dt));
            }
        }

        return results;
    }

    /// <summary>
    /// Whether one of these meetings already is the one planned for this date: it falls less than half a step away.
    /// Matched by date and not by number, because the numbers start again from the new end date each time a customer renews.
    /// </summary>
    public static bool IsAlreadyThere(DateOnly date, IEnumerable<DateOnly> meetings, string cadenceType, int? customIntervalDays)
    {
        var step = AddCadence(date, 1, cadenceType, customIntervalDays).DayNumber - date.DayNumber;
        return meetings.Any(m => Math.Abs(m.DayNumber - date.DayNumber) * 2 < step);
    }

    /// <summary>The last day a customer can decide, or null when nobody has said how much notice their service needs.</summary>
    public static DateOnly? DecideBy(DateOnly end, SamService service)
        => NoticeDays.LastDay(end.ToDateTime(TimeOnly.MinValue), service.NoticeAmount, service.NoticeUnit) is DateTime d ? DateOnly.FromDateTime(d) : null;

    /// <summary>
    /// The service a customer bought says how often they get a review, and when the last one is: before they have to decide, not before the end date.
    /// With more than one service it's still one review: the most often wins, and it's timed for the first to end. Null when no service is recorded, so the rule's own dates are used.
    /// <paramref name="agreed"/> is how often was agreed with this customer in their account plan. It wins over the service.
    /// </summary>
    public static ServiceReviews? ReviewsFrom(IEnumerable<SharedAccountRenewal> renewals, IReadOnlyDictionary<Guid, SamService> services, DateOnly today, int? agreed = null)
    {
        var bought = renewals.Where(r => !r.IsExpired && r.EndDate >= today && r.ServiceId is Guid id && services.ContainsKey(id))
            .Select(r => (r.EndDate, Service: services[r.ServiceId!.Value])).ToList();
        if (bought.Count == 0) return null;
        var reviewed = bought.Where(x => agreed is not null || x.Service.ReviewMonths > 0).ToList();
        if (reviewed.Count == 0) return new ServiceReviews(null, 0);
        var last = reviewed.Min(x => DecideBy(x.EndDate, x.Service) ?? x.EndDate).AddDays(-ReviewBeforeDeciding);
        return new ServiceReviews(last, agreed ?? reviewed.Min(x => x.Service.ReviewMonths));
    }

    public static string BuildEventTitle(string ruleName, string accountName) => $"{ruleName} — {accountName}";
}
