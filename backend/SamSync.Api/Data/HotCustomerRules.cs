using System.Globalization;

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
        => requested is not null && stored?.UtcDateTime.Date != requested.Value.UtcDateTime.Date;

    /// <summary>Whole days HOT, up to now while ongoing; null when the start was never recorded.</summary>
    public static int? DurationDays(DateTimeOffset? startedAt, DateTimeOffset? endedAt, DateTimeOffset now)
        => startedAt is null ? null : Math.Max(0, (int)Math.Floor(((endedAt ?? now) - startedAt.Value).TotalDays));

    public static string? Iso(DateTimeOffset? value) => value?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
}
