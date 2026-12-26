using System.Data.Common;
using Npgsql;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// ORBIT's technical health and engagement for one SAMSync account, as shown on the account screen.
/// Everything here is copied from what ORBIT saved (the orbit.account_indicators view, db/017). SAMSync never
/// works out a score, a band or a trend itself: when ORBIT hasn't got one, the field is null.
/// </summary>
public sealed class OrbitIndicators
{
    /// <summary>ok: ORBIT has something for this customer. not-in-orbit: ORBIT has no reading for them yet.
    /// unavailable: ORBIT's data can't be read from here (no database, or db/017 hasn't been run).</summary>
    public string Status { get; init; } = OrbitIndicatorReader.Unavailable;
    public OrbitTechnicalHealth? TechnicalHealth { get; init; }
    public OrbitEngagement? Engagement { get; init; }
    /// <summary>ORBIT's saved daily scores, oldest first (db/043). Empty when ORBIT has none.</summary>
    public IReadOnlyList<OrbitScorePoint> History { get; init; } = [];
    /// <summary>Which Customer Journey stage the account is in, matching ORBIT's journey.js, or null when unavailable/retired.</summary>
    public OrbitCustomerJourneyStage? CustomerJourneyStage { get; set; }
}

/// <summary>One Customer Journey stage from ORBIT (code: set, new, on or ren; label: human-readable stage).</summary>
public sealed record OrbitCustomerJourneyStage(string Code, string Label);

/// <summary>One day's score as ORBIT saved it: the reading's own score, before any customer target is applied.</summary>
public sealed record OrbitScorePoint(string Date, int Score);

public sealed class OrbitTechnicalHealth
{
    /// <summary>0 to 100, or null when ORBIT couldn't measure enough to score.</summary>
    public int? Score { get; init; }
    /// <summary>green, amber, red or unknown, exactly as ORBIT banded it.</summary>
    public string Band { get; init; } = "unknown";
    public string? CheckedAt { get; init; }
    /// <summary>Change since last week's score, when ORBIT has a week of history.</summary>
    public int? Trend { get; init; }
    /// <summary>True when ORBIT held the score below green because too few devices are reporting.</summary>
    public bool Capped { get; init; }
    /// <summary>The check-in target this reading was scored against.</summary>
    public int? Target { get; init; }
    public decimal? ReportingPct { get; init; }
    /// <summary>The fix ORBIT says is worth the most points.</summary>
    public string? TopFix { get; init; }
    /// <summary>The customer's own check-in target in ORBIT, when it differs from the one this reading used.
    /// ORBIT's own page shows the score against this target, so SAMSync points people there.</summary>
    public int? OwnTarget { get; init; }
}

public sealed class OrbitEngagement
{
    public int? Score { get; init; }
    public string Band { get; init; } = "unknown";
    public string? CheckedAt { get; init; }
}

/// <summary>One row of orbit.account_indicators. KEEP IN STEP with db/060_orbit_owned_tables.sql.</summary>
public sealed record OrbitIndicatorRow(
    string CustomerName,
    int? HealthScore,
    string? HealthBand,
    string? HealthCheckedAt,
    int? HealthTrend,
    bool HealthCapped,
    int? HealthTarget,
    decimal? HealthReportingPct,
    string? HealthTopFix,
    int? OwnTarget,
    int? EngagementScore,
    string? EngagementBand,
    string? EngagementCheckedAt,
    string? AccountId = null);

public static class OrbitIndicatorReader
{
    public const string Ok = "ok", NotInOrbit = "not-in-orbit", Unavailable = "unavailable";

    private const string Everyone =
        "SELECT customer_name, health_score, health_band, health_checked_at, health_trend, health_capped, health_target, health_reporting_pct, health_top_fix,"
        + " own_target, engagement_score, engagement_band, engagement_checked_at, account_id"
        + " FROM orbit.account_indicators";
    private const string Query = Everyone + " WHERE account_id = @id LIMIT 1";

    /// <summary>How many of ORBIT's daily scores the trend line shows.</summary>
    public const int HistoryPoints = 90;
    private const string HistoryQuery =
        "SELECT score_date, score FROM orbit.account_score_history WHERE account_id = @id ORDER BY score_date DESC LIMIT 90";

    /// <summary>ORBIT's reading for one account, by its shared.accounts id (db/060), so a rename in SAMSync keeps it.</summary>
    public static async Task<OrbitIndicators> ReadAsync(DbConnection connection, Guid accountId, CancellationToken ct)
    {
        var opened = connection.State != System.Data.ConnectionState.Open;
        try
        {
            if (opened) await connection.OpenAsync(ct);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = Query;
            AddId(cmd, accountId);
            OrbitIndicatorRow row;
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await r.ReadAsync(ct)) return new OrbitIndicators { Status = NotInOrbit };
                row = Row(r);
            }
            return Map(row, await ReadHistoryAsync(connection, accountId, ct));
        }
        catch (PostgresException e) when (NotSetUp(e.SqlState))
        {
            return new OrbitIndicators { Status = Unavailable };
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }

    private static void AddId(DbCommand cmd, Guid id)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = "id";
        p.Value = id;
        cmd.Parameters.Add(p);
    }

    private static async Task<IReadOnlyList<OrbitScorePoint>> ReadHistoryAsync(DbConnection connection, Guid accountId, CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = HistoryQuery;
            AddId(cmd, accountId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var points = new List<OrbitScorePoint>();
            while (await r.ReadAsync(ct)) points.Add(new OrbitScorePoint(r.GetString(0), r.GetInt32(1)));
            points.Reverse();
            return points;
        }
        catch (PostgresException e) when (NotSetUp(e.SqlState))
        {
            return [];   // db/043 not run yet: the rest of the card still shows
        }
    }

    /// <summary>Every customer ORBIT has saved something for, in one go, for the health column. Empty when ORBIT's data can't be read here yet.</summary>
    public static async Task<IReadOnlyList<OrbitIndicatorRow>> ReadAllAsync(DbConnection connection, CancellationToken ct)
    {
        var opened = connection.State != System.Data.ConnectionState.Open;
        try
        {
            if (opened) await connection.OpenAsync(ct);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = Everyone;
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var rows = new List<OrbitIndicatorRow>();
            while (await r.ReadAsync(ct)) rows.Add(Row(r));
            return rows;
        }
        catch (PostgresException e) when (NotSetUp(e.SqlState))
        {
            return [];
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }

    /// <summary>Finds an account's row by its id, as the query above does. Never by name: two customers can share one.</summary>
    public static Func<string, OrbitIndicatorRow?> ById(IReadOnlyList<OrbitIndicatorRow> rows)
    {
        var byId = new Dictionary<string, OrbitIndicatorRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows) if (row.AccountId is { } id) byId.TryAdd(id, row);
        return accountId => accountId is null ? null : byId.GetValueOrDefault(accountId);
    }

    private static OrbitIndicatorRow Row(DbDataReader r) => new(
        r.GetString(0),
        Int(r, 1), Str(r, 2), Str(r, 3), Int(r, 4), !r.IsDBNull(5) && r.GetBoolean(5), Int(r, 6),
        r.IsDBNull(7) ? null : r.GetDecimal(7), Str(r, 8), Int(r, 9), Int(r, 10), Str(r, 11), Str(r, 12), r.IsDBNull(13) ? null : r.GetGuid(13).ToString());

    /// <summary>No such view (42P01) or no permission (42501): db/017 hasn't been run on this database yet. 42703 (no such column): db/060 hasn't.</summary>
    public static bool NotSetUp(string sqlState) => sqlState is "42P01" or "42501" or "3F000" or "42703";

    /// <summary>
    /// Turns ORBIT's saved row into what the account screen shows. Values are only copied, never worked out:
    /// a band ORBIT didn't give (or one it doesn't use) shows as unknown, and a missing score stays null.
    /// </summary>
    public static OrbitIndicators Map(OrbitIndicatorRow? row, IReadOnlyList<OrbitScorePoint>? history = null)
    {
        if (row is null) return new OrbitIndicators { Status = NotInOrbit };
        var hasHealth = row.HealthScore is not null || row.HealthBand is not null || row.HealthCheckedAt is not null;
        var hasEngagement = row.EngagementScore is not null || row.EngagementBand is not null;
        if (!hasHealth && !hasEngagement) return new OrbitIndicators { Status = NotInOrbit };

        return new OrbitIndicators
        {
            Status = Ok,
            History = (history ?? []).Where(p => p.Score is >= 0 and <= 100).TakeLast(HistoryPoints).ToList(),
            TechnicalHealth = !hasHealth ? null : new OrbitTechnicalHealth
            {
                Score = InRange(row.HealthScore),
                Band = Band(row.HealthBand),
                CheckedAt = Clean(row.HealthCheckedAt, 40),
                Trend = row.HealthTrend is >= -100 and <= 100 ? row.HealthTrend : null,
                Capped = row.HealthCapped,
                Target = InRange(row.HealthTarget),
                ReportingPct = row.HealthReportingPct is >= 0 and <= 100 ? row.HealthReportingPct : null,
                TopFix = Clean(row.HealthTopFix, 300),
                OwnTarget = InRange(row.OwnTarget) is int own && own != row.HealthTarget ? own : null,
            },
            Engagement = !hasEngagement ? null : new OrbitEngagement
            {
                Score = InRange(row.EngagementScore),
                Band = Band(row.EngagementBand),
                CheckedAt = Clean(row.EngagementCheckedAt, 40),
            },
        };
    }

    private static readonly HashSet<string> Bands = new(StringComparer.Ordinal) { "green", "amber", "red", "unknown" };
    private static string Band(string? band) => band is not null && Bands.Contains(band) ? band : "unknown";
    private static int? InRange(int? v) => v is >= 0 and <= 100 ? v : null;
    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length <= max ? t : t[..max];
    }
    private static int? Int(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
    private static string? Str(DbDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
