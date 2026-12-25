using SamSyncOrbit.SharedData;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

/// <summary>
/// The customer's latest Snow Atlas reading, for the Snow Atlas section of SAMSync's account screen.
/// The automation engine stores each reading as Snow Atlas returned it (orbit.platform_checks, dataset technical_health).
/// This only copies figures out of it and bounds them: nothing is scored or banded here, that's ORBIT's job.
/// KEEP IN STEP with SnowAtlasSummary in frontend/src/types.ts.
/// </summary>
public sealed class SnowAtlasSummary
{
    /// <summary>ok: there's a reading. no-connection: the account has no Snow Atlas connection.
    /// no-reading: connected, but nothing has been read yet. unavailable: the tables can't be read from here.</summary>
    public string Status { get; init; } = SnowAtlasReader.Unavailable;
    public SnowAtlasConnectionInfo? Connection { get; init; }
    public SnowAtlasReading? Reading { get; init; }
    /// <summary>Issue #548: each publisher's licence position, one point a day, oldest first. Empty when none is saved.</summary>
    public IReadOnlyList<LicencePublisherTrend> LicencePositions { get; init; } = [];
}

/// <summary>One day's position. Required and Shortfall are null when that reading had no compliance summary.</summary>
public sealed record LicencePositionPoint(string Date, int Owned, int? Required, int? Shortfall);
public sealed record LicencePublisherTrend(string Publisher, IReadOnlyList<LicencePositionPoint> Points);

public sealed class SnowAtlasConnectionInfo
{
    public string Name { get; init; } = string.Empty;
    public bool Enabled { get; init; }
    public DateTimeOffset? LastTestedAt { get; init; }
    public string? LastTestStatus { get; init; }
}

public sealed class SnowAtlasReading
{
    public DateTimeOffset CheckedAt { get; init; }
    /// <summary>Active devices.</summary>
    public int? Total { get; init; }
    /// <summary>Active devices scanned in the last <see cref="ReportingDays"/> days.</summary>
    public int? Reporting { get; init; }
    public int? ReportingDays { get; init; }
    /// <summary>Reporting as a share of Total, rounded down to one decimal place. A plain division, not a score.</summary>
    public decimal? ReportingPct { get; init; }
    /// <summary>The check-in target set on the connection, when there is one.</summary>
    public int? TargetPct { get; init; }
    /// <summary>Devices not seen for 90 days or more.</summary>
    public int? Old90 { get; init; }
    public string? NewestScan { get; init; }
    public int? AgentsChecked { get; init; }
    public IReadOnlyList<SnowAtlasAgentVersion> Agents { get; init; } = [];
    /// <summary>How complete the agent versions are (a sample, unknown versions), when they aren't the whole estate.</summary>
    public string? AgentsNote { get; init; }
    public IReadOnlyList<SnowAtlasExtender> Extenders { get; init; } = [];
    public string? LatestExtender { get; init; }
    public IReadOnlyList<SnowAtlasConnector> Connectors { get; init; } = [];
    /// <summary>Parts of the read that failed (inventory, agents, extenders, connectors...).</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];
}

public sealed record SnowAtlasAgentVersion(string Version, int Devices);
/// <summary>State: green, amber or red as the connector worked it out when it read Snow Atlas (TechHealth.ExtenderState); null on older readings.</summary>
public sealed record SnowAtlasExtender(string Name, string? Status, string? Release, string? LastHeartbeat, bool Disabled, string? State = null);
public sealed record SnowAtlasConnector(string Name, string? Type, string? Kind, string? Settings, string? Sync, string? LastSync, string? Message);

public static class SnowAtlasReader
{
    public const string Ok = "ok", NoConnection = "no-connection", NoReading = "no-reading", Unavailable = "unavailable";
    private const int MaxItems = 50;
    /// <summary>How many days of licence positions the account screen shows.</summary>
    public const int LicenceDays = 90;

    /// <summary>Picks the account's Snow Atlas connection (an enabled one first) and its newest reading.</summary>
    public static SnowAtlasSummary Build(IEnumerable<SharedPlatformConnection> connections, OrbitPlatformCheck? latest, IEnumerable<SharedLicencePosition>? positions = null)
    {
        var trends = Trends(positions ?? []);
        var connection = connections
            .Where(c => string.Equals(c.PlatformType, "SnowAtlas", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => latest is not null && c.Id == latest.ConnectionId)
            .ThenByDescending(c => c.IsEnabled)
            .ThenByDescending(c => c.CreatedAt)
            .FirstOrDefault();
        if (connection is null && latest is null) return new SnowAtlasSummary { Status = NoConnection };

        var info = connection is null ? null : new SnowAtlasConnectionInfo
        {
            Name = Clean(connection.ConnectionName, 120) ?? "Snow Atlas",
            Enabled = connection.IsEnabled,
            LastTestedAt = connection.LastTestedAt,
            LastTestStatus = Clean(connection.LastTestStatus, 40),
        };
        if (latest is null) return new SnowAtlasSummary { Status = NoReading, Connection = info, LicencePositions = trends };

        return new SnowAtlasSummary { Status = Ok, Connection = info, Reading = Map(latest, TargetOf(connection)), LicencePositions = trends };
    }

    /// <summary>Per publisher, oldest day first. Publishers with the biggest shortfall on their latest day come first, then by name.</summary>
    public static IReadOnlyList<LicencePublisherTrend> Trends(IEnumerable<SharedLicencePosition> positions) => positions
        .GroupBy(p => Clean(p.Publisher, 200) ?? "Publisher not given")
        .Select(g => new LicencePublisherTrend(g.Key, g.OrderBy(p => p.SnapshotDate).TakeLast(LicenceDays)
            .Select(p => new LicencePositionPoint(p.SnapshotDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), p.LicencesOwned, p.LicencesRequired, p.Shortfall)).ToList()))
        .OrderByDescending(t => t.Points[^1].Shortfall ?? 0).ThenBy(t => t.Publisher, StringComparer.Ordinal)
        .Take(MaxItems).ToList();

    /// <summary>Copies the figures out of a stored reading. Anything missing, the wrong type or out of range is left out.</summary>
    public static SnowAtlasReading Map(OrbitPlatformCheck check, int? targetPct)
    {
        JsonObject r;
        try { r = JsonNode.Parse(check.DetailJson) as JsonObject ?? []; }
        catch (JsonException) { r = []; }

        var total = Count(r, "total");
        var reporting = Count(r, "reporting");
        decimal? pct = total is > 0 && reporting is int rep && rep <= total
            ? Math.Floor(rep * 1000m / total.Value) / 10m
            : null;

        return new SnowAtlasReading
        {
            CheckedAt = check.CheckedAt,
            Total = total,
            Reporting = reporting,
            ReportingDays = Count(r, "reportingDays") is int d and > 0 and <= 365 ? d : null,
            ReportingPct = pct,
            TargetPct = targetPct,
            Old90 = Count(r, "old90"),
            NewestScan = Str(r, "newestScan", 40),
            AgentsChecked = Count(r, "agentsChecked"),
            Agents = r["agents"] is JsonObject agents
                ? agents.Select(a => (Version: Clean(a.Key, 20), Devices: a.Value is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 ? n : -1))
                    .Where(a => a.Version is not null && a.Devices >= 0)
                    .OrderByDescending(a => a.Devices).Take(MaxItems)
                    .Select(a => new SnowAtlasAgentVersion(a.Version!, a.Devices)).ToList()
                : [],
            AgentsNote = Str(r, "agentsNote", 300),
            Extenders = Objects(r["extenders"])
                .Select(x => new SnowAtlasExtender(Str(x, "name", 120) ?? "Extender", Str(x, "status", 40), Str(x, "release", 20), Str(x, "lastHeartbeat", 40), x["disabled"] is JsonValue dv && dv.TryGetValue<bool>(out var dis) && dis,
                    Str(x, "state", 10) is "green" or "amber" or "red" ? Str(x, "state", 10) : null))
                .ToList(),
            LatestExtender = Str(r, "latestExtender", 20),
            Connectors = Objects(r["connectors"])
                .Select(x => new SnowAtlasConnector(Str(x, "name", 120) ?? "Connector", Str(x, "type", 60), Str(x, "kind", 30), Str(x, "settings", 40), Str(x, "sync", 40), Str(x, "lastSync", 40), Str(x, "message", 150)))
                .ToList(),
            Problems = r["errors"] is JsonObject errors
                ? errors.Select(e => Clean(e.Key, 40)).OfType<string>().Take(MaxItems).ToList()
                : [],
        };
    }

    /// <summary>The check-in target saved on the connection (metadata_json targetPct), 1 to 100.</summary>
    public static int? TargetOf(SharedPlatformConnection? connection)
    {
        if (connection is null) return null;
        try
        {
            return JsonNode.Parse(connection.MetadataJson) is JsonObject m && Count(m, "targetPct") is int t and >= 1 and <= 100 ? t : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>No table (42P01), no permission (42501, db/023 not run) or no schema (3F000).</summary>
    public static bool NotSetUp(Exception e) =>
        (e as PostgresException ?? e.InnerException as PostgresException) is { } pg && OrbitIndicatorReader.NotSetUp(pg.SqlState);

    private static IEnumerable<JsonObject> Objects(JsonNode? node) =>
        node is JsonArray a ? a.OfType<JsonObject>().Take(MaxItems) : [];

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
