namespace SamSyncOrbit.SharedData;

/// <summary>Issue #662: a business day is a London day. Timestamps stay UTC; use this wherever one becomes a date.</summary>
public static class LondonClock
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static DateOnly Date(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Zone).DateTime);

    public static DateOnly Today(TimeProvider? clock = null) => Date((clock ?? TimeProvider.System).GetUtcNow());

    /// <summary>A booked date is a calendar date kept as midnight UTC, so its UTC date is the day meant. Compare it with <see cref="Today"/>.</summary>
    public static DateOnly BookedDate(DateTimeOffset booked) => DateOnly.FromDateTime(booked.UtcDateTime);

    /// <summary>A booked date from a request, as midnight UTC whatever zone the machine is in; null when empty or unreadable.</summary>
    public static DateTimeOffset? ParseBooked(string? value)
        => DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
            ? at.ToUniversalTime()
            : null;

    /// <summary>The moment the London day of <paramref name="at"/> began, in UTC, for comparing with stored timestamps.</summary>
    public static DateTimeOffset StartOfDay(DateTimeOffset at)
    {
        var midnight = Date(at).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, Zone.GetUtcOffset(midnight)).ToUniversalTime();
    }
}
