using System.Globalization;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Data;

/// <summary>Shared by both repositories: reading a "HOT since" date and how long a HOT spell lasted.</summary>
public static class HotCustomerRules
{
    /// <summary>A "HOT since" value from the page (a date or an ISO 8601 time), or null when empty or unreadable.</summary>
    public static DateTimeOffset? ParseSince(string? value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var since)
            ? since.ToUniversalTime()
            : null;

    /// <summary>True when a new "HOT since" is a different day from the stored one, so a round-tripped value never moves it.</summary>
    public static bool SinceChanged(DateTimeOffset? stored, DateTimeOffset? requested)
        => requested is not null && (stored is null || LondonClock.Date(stored.Value) != LondonClock.Date(requested.Value));

    /// <summary>London calendar days HOT, up to now while ongoing; null when the start was never recorded.</summary>
    public static int? DurationDays(DateTimeOffset? startedAt, DateTimeOffset? endedAt, DateTimeOffset now)
        => startedAt is null ? null : Math.Max(0, LondonClock.Date(endedAt ?? now).DayNumber - LondonClock.Date(startedAt.Value).DayNumber);

    /// <summary>The account's "HOT since" as the pages read it: the London day the spell started, as midnight UTC.</summary>
    public static string? SinceValue(DateTimeOffset? startedAt)
        => startedAt is { } at ? Iso(new DateTimeOffset(LondonClock.Date(at).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)) : null;

    public static string? Iso(DateTimeOffset? value) => value?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
}
