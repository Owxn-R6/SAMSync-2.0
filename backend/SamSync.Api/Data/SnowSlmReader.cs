using System.Text.Json;
using System.Text.Json.Nodes;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

/// <summary>
/// The customer's latest Snow License Manager (SLM 9 / SPE) reading, for the SLM section of Sync's account screen.
/// The automation engine stores each reading in orbit.platform_checks (SourcePlatform = "SnowSLM").
/// This only copies figures out of it and bounds them: nothing is scored or banded here, that's ORBIT's job.
/// KEEP IN STEP with SnowSlmSummary in frontend/src/types.ts.
/// </summary>
public sealed class SnowSlmSummary
{
    public string Status { get; init; } = SnowSlmReader.Unavailable;
    public SnowAtlasConnectionInfo? Connection { get; init; }
    public SnowSlmReading? Reading { get; init; }
}

public sealed class SnowSlmReading
{
    public DateTimeOffset CheckedAt { get; init; }
    public string? CustomerId { get; init; }
    public string? CustomerName { get; init; }
    public int? Total { get; init; }
    public int? Inactive { get; init; }
    public int? Quarantined { get; init; }
    public int? Reporting { get; init; }
    public int? ReportingDays { get; init; }
    public decimal? ReportingPct { get; init; }
    public int? TargetPct { get; init; }
    public int? Old90 { get; init; }
    public string? NewestScan { get; init; }
    public int? UsersCount { get; init; }
    public int? ApplicationsCount { get; init; }
    public int? LicencesCount { get; init; }
    public int? AgentsChecked { get; init; }
    public bool AgentsSampled { get; init; }
    public IReadOnlyList<SnowAtlasAgentVersion> Agents { get; init; } = [];
    public string? AgentsNote { get; init; }
    public IReadOnlyList<string> Problems { get; init; } = [];
}

public static class SnowSlmReader
{
    public const string Ok = "ok", NoConnection = "no-connection", NoReading = "no-reading", Unavailable = "unavailable";
    private const int MaxItems = 50;

    /// <summary>Picks the account's SnowSLM connection (matching the latest reading or dedicated connection first) and its newest reading.</summary>
    public static SnowSlmSummary Build(IEnumerable<SharedPlatformConnection> connections, OrbitPlatformCheck? latest)
    {
        var connection = connections
            .Where(c => string.Equals(c.PlatformType, "SnowSLM", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => latest is not null && c.Id == latest.ConnectionId)
            .ThenByDescending(c => !c.IsSpeShared)
            .ThenByDescending(c => c.IsEnabled)
            .ThenByDescending(c => c.CreatedAt)
            .FirstOrDefault();

        if (connection is null && latest is null) return new SnowSlmSummary { Status = NoConnection };

        var info = connection is null ? null : new SnowAtlasConnectionInfo
        {
            Name = Clean(connection.ConnectionName, 120) ?? "Snow License Manager",
            Enabled = connection.IsEnabled,
            LastTestedAt = connection.LastTestedAt,
            LastTestStatus = Clean(connection.LastTestStatus, 40),
        };

        if (latest is null) return new SnowSlmSummary { Status = NoReading, Connection = info };

        return new SnowSlmSummary
        {
            Status = Ok,
            Connection = info,
            Reading = Map(latest, SnowAtlasReader.TargetOf(connection))
        };
    }

    /// <summary>Copies the bounded figures out of a stored SnowSLM reading. No scoring or banding happens here.</summary>
    public static SnowSlmReading Map(OrbitPlatformCheck check, int? targetPct)
    {
        JsonObject r;
        try { r = JsonNode.Parse(check.DetailJson) as JsonObject ?? []; }
        catch (JsonException) { r = []; }

        var total = Count(r, "total");
        var reporting = Count(r, "reporting");
        decimal? pct = total is > 0 && reporting is int rep && rep <= total
            ? Math.Floor(rep * 1000m / total.Value) / 10m
            : null;

        return new SnowSlmReading
        {
            CheckedAt = check.CheckedAt,
            CustomerId = Str(r, "customerId", 100),
            CustomerName = Str(r, "customerName", 200),
            Total = total,
            Inactive = Count(r, "inactive"),
            Quarantined = Count(r, "quarantined"),
            Reporting = reporting,
            ReportingDays = Count(r, "reportingDays") is int d and > 0 and <= 365 ? d : null,
            ReportingPct = pct,
            TargetPct = targetPct,
            Old90 = Count(r, "old90"),
            NewestScan = Str(r, "newestScan", 40),
            UsersCount = Count(r, "usersCount"),
            ApplicationsCount = Count(r, "applicationsCount"),
            LicencesCount = Count(r, "licencesCount"),
            AgentsChecked = Count(r, "agentsChecked"),
            AgentsSampled = r["agentsSampled"] is JsonValue sv && sv.TryGetValue<bool>(out var sampled) && sampled,
            Agents = r["agents"] is JsonObject agents
                ? agents.Select(a => (Version: Clean(a.Key, 20), Devices: a.Value is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 ? n : -1))
                    .Where(a => a.Version is not null && a.Devices >= 0)
                    .OrderByDescending(a => a.Devices).Take(MaxItems)
                    .Select(a => new SnowAtlasAgentVersion(a.Version!, a.Devices)).ToList()
                : [],
            AgentsNote = Str(r, "agentsNote", 300),
            Problems = r["errors"] is JsonObject errors
                ? errors.Select(e => Clean(e.Key, 40)).OfType<string>().Take(MaxItems).ToList()
                : [],
        };
    }

    private static int? Count(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 ? n : null;

    private static string? Str(JsonObject o, string key, int max) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? Clean(s, max) : null;

    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length <= max ? t : t[..max];
    }
}
