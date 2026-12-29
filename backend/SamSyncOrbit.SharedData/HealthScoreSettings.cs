using System.Text.Json;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #172: when each of an account's warning signs shows, stored as one JSON row in shared.app_settings
/// (key <see cref="Key"/>, named when these made a score). Admins change them in the admin console; SAMSync's API reads them.
/// It also holds the renewal forecast's weight per ORBIT band (issue #549). A missing or unreadable row means these defaults. Nothing here is a score: the one health score is ORBIT's
/// (orbit/src/Orbit.Core/TechHealth.cs). Weights and colour cut-offs saved before that are ignored.
/// </summary>
public sealed record HealthScoreSettings
{
    public const string Key = "health_score_settings";

    /// <summary>An open case this many days old or older counts as ageing.</summary>
    public int AgedCaseDays { get; init; } = 30;
    /// <summary>This month's cases must reach this % of the 90-day monthly average to count as a spike...</summary>
    public int SpikePercent { get; init; } = 150;
    /// <summary>...and at least this many, so one case after a quiet quarter isn't a spike.</summary>
    public int SpikeMinCases { get; init; } = 3;
    /// <summary>A renewal ending within this many days with no notice served fires.</summary>
    public int RenewalWindowDays { get; init; } = 90;
    /// <summary>The Main contact not active for this many days fires (same 90 as the healthcheck flag).</summary>
    public int InactiveContactDays { get; init; } = 90;
    /// <summary>This many HOT spells in the last 12 months fires.</summary>
    public int RepeatHotCount { get; init; } = 2;
    /// <summary>No activity logged on the account for this many days, or ever, fires.</summary>
    public int NoContactDays { get; init; } = 60;
    /// <summary>Every Champion (or every decision maker) not active for this many days fires, and each one alerts its owner (issue #180).</summary>
    public int ChampionQuietDays { get; init; } = 90;
    /// <summary>ORBIT's score this many points or more down on last week fires.</summary>
    public int ScoreDropPoints { get; init; } = 5;

    // Issue #682: unusual device and licence shortfall changes, against the customer's own recent readings
    /// <summary>How many days of earlier readings make up the recent range.</summary>
    public int AnomalyHistoryDays { get; init; } = 30;
    /// <summary>Fewer earlier readings than this and nothing is said.</summary>
    public int AnomalyMinReadings { get; init; } = 7;
    /// <summary>A change must be outside the range, at least this % from the usual (middle) value...</summary>
    public int AnomalyChangePercent { get; init; } = 15;
    /// <summary>...and at least this many devices or licences.</summary>
    public int AnomalyMinChange { get; init; } = 5;
    /// <summary>A newest reading older than this many days is stale and raises nothing.</summary>
    public int AnomalyFreshDays { get; init; } = 2;

    // Issue #549: the renewal forecast counts this % of a renewal's value, by ORBIT's band for the customer. Sync never bands anyone itself
    public int RenewalWeightGreen { get; init; } = 95;
    public int RenewalWeightAmber { get; init; } = 75;
    public int RenewalWeightRed { get; init; } = 40;
    /// <summary>ORBIT has no band for the customer yet.</summary>
    public int RenewalWeightUnknown { get; init; } = 75;

    /// <summary>The weight for one of ORBIT's bands (green, amber, red; anything else is unknown), from 0 to 1.</summary>
    public decimal RenewalWeight(string? band) => (band switch
    {
        "green" => RenewalWeightGreen,
        "amber" => RenewalWeightAmber,
        "red" => RenewalWeightRed,
        _ => RenewalWeightUnknown,
    }) / 100m;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static HealthScoreSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var s = JsonSerializer.Deserialize<HealthScoreSettings>(json, Json);
            return s is not null && s.Validate() is null ? s : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null when every value is in range, otherwise what's wrong.</summary>
    public string? Validate()
    {
        int[] days = [AgedCaseDays, RenewalWindowDays, InactiveContactDays, NoContactDays, ChampionQuietDays];
        if (days.Any(d => d is < 1 or > 730)) return "Day thresholds must be between 1 and 730.";
        if (SpikePercent is < 100 or > 1000) return "The spike percentage must be between 100 and 1000.";
        if (SpikeMinCases is < 1 or > 100) return "The spike minimum must be between 1 and 100 cases.";
        if (RepeatHotCount is < 1 or > 20) return "The repeat HOT count must be between 1 and 20.";
        if (ScoreDropPoints is < 1 or > 100) return "The score drop must be between 1 and 100 points.";
        if (AnomalyHistoryDays is < 7 or > 365) return "The unusual change history must be between 7 and 365 days.";
        if (AnomalyMinReadings is < 3 or > 100 || AnomalyMinReadings > AnomalyHistoryDays) return "The fewest readings must be between 3 and 100, and no more than the history days.";
        if (AnomalyChangePercent is < 1 or > 1000) return "The unusual change percentage must be between 1 and 1000.";
        if (AnomalyMinChange is < 1 or > 100000) return "The smallest unusual change must be between 1 and 100,000.";
        if (AnomalyFreshDays is < 1 or > 30) return "A reading must count as current for between 1 and 30 days.";
        int[] weights = [RenewalWeightGreen, RenewalWeightAmber, RenewalWeightRed, RenewalWeightUnknown];
        if (weights.Any(w => w is < 0 or > 100)) return "Renewal forecast weights must be between 0 and 100%.";
        return null;
    }
}
