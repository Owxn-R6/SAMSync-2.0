using Npgsql;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #24, ORBIT audit F1: db/060 copies ORBIT's own per-customer work out of its JSON document into tables keyed by account,
/// and SAMSync reads ORBIT's health by account id, so a rename keeps it. Runs where SAMSYNC_TEST_PG names a throwaway server (CI does);
/// without it this passes having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class OrbitOwnedTablesScriptTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Script_060_copies_by_account_once_and_the_views_follow_a_rename()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            foreach (var script in new[] { "001_schemas_and_roles.sql", "002_init_40_tables.sql", "017_orbit_account_indicators.sql", "043_orbit_account_score_history.sql" })
            {
                await Execute(connection, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", script)));
            }
            await Execute(connection, """
                INSERT INTO shared.accounts (name) VALUES ('Alpha Ltd'), ('Twin Ltd'), ('Twin Ltd');
                INSERT INTO orbit.account_metrics_daily (account_id, metric_date, source_platform, total_device_count, breakdown_json)
                SELECT id, '2026-12-15', 'SnowAtlas', 120, '{"platformCheckId": "x"}' FROM shared.accounts WHERE name = 'Alpha Ltd';
                INSERT INTO orbit.configurations (config_key, value_json) VALUES ('orbit.workspace', '{"work": {"data": {
                    "rules": {"Alpha Ltd": {"target": 80, "days": 14}, "Twin Ltd": {"target": 60}},
                    "logos": {"Alpha Ltd": "data:image/png;base64,AAAA"},
                    "service": {"Alpha Ltd": {"m": "2026-12", "did": {}, "own": {}, "next": "", "ws": null}},
                    "health": {"Alpha Ltd": {"score": 68, "band": "amber", "checkedAt": "2026-12-15T07:00:00Z", "target": 80, "fixes": [{"text": "Fix agents"}]}}},
                  "history": {"Alpha Ltd": [{"d": "2026-12-14", "s": 66}, {"d": "2026-12-15", "s": 71}], "Twin Ltd": [{"d": "2026-12-15", "s": 10}]}}}');
                """);
            var script060 = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "060_orbit_owned_tables.sql"));
            const string Everything = """
                SELECT md5(string_agg(t, ',' ORDER BY t)) FROM (SELECT s::text AS t FROM orbit.account_settings s UNION ALL SELECT i::text FROM orbit.intel_service i
                UNION ALL SELECT (m.account_id, m.metric_date, m.tech_health_score, m.health_json, m.breakdown_json, m.total_device_count)::text FROM orbit.account_metrics_daily m) x
                """;

            await Execute(connection, script060);
            var once = await Scalar(connection, Everything);
            var alpha = Guid.Parse(await Scalar(connection, "SELECT id FROM shared.accounts WHERE name = 'Alpha Ltd'"));
            Assert.Equal("80|14|data:image/png;base64,AAAA", await Scalar(connection, "SELECT target_pct || '|' || reporting_days || '|' || logo_png FROM orbit.account_settings WHERE account_id = (SELECT id FROM shared.accounts WHERE name = 'Alpha Ltd')"));
            Assert.Equal("2026-12", await Scalar(connection, "SELECT month FROM orbit.intel_service"));
            // The pipeline's own row keeps its counts and breakdown, and gains ORBIT's score
            Assert.Equal("120|x|71.00", await Scalar(connection, "SELECT total_device_count || '|' || (breakdown_json ->> 'platformCheckId') || '|' || tech_health_score FROM orbit.account_metrics_daily WHERE metric_date = '2026-12-15' AND account_id = (SELECT id FROM shared.accounts WHERE name = 'Alpha Ltd')"));
            // Twin Ltd is two customers, so nothing of it is copied
            Assert.Equal("0", await Scalar(connection, "SELECT (SELECT count(*) FROM orbit.account_settings s JOIN shared.accounts a ON a.id = s.account_id WHERE a.name = 'Twin Ltd') + (SELECT count(*) FROM orbit.account_score_history WHERE customer_name = 'Twin Ltd')"));

            await Execute(connection, script060);
            Assert.Equal(once, await Scalar(connection, Everything));

            // Renamed in SAMSync: SAMSync still finds ORBIT's reading and its trend, by account id
            await Execute(connection, "UPDATE shared.accounts SET name = 'Alpha Group' WHERE name = 'Alpha Ltd'");
            await using var db = new NpgsqlConnection(connection);
            var got = await OrbitIndicatorReader.ReadAsync(db, alpha, CancellationToken.None);
            Assert.Equal(OrbitIndicatorReader.Ok, got.Status);
            Assert.Equal((68, "amber", 80, "Fix agents"), (got.TechnicalHealth!.Score, got.TechnicalHealth.Band, got.TechnicalHealth.Target, got.TechnicalHealth.TopFix));
            Assert.Equal(["2026-12-14:66", "2026-12-15:71"], got.History.Select(p => $"{p.Date}:{p.Score}"));
            var all = await OrbitIndicatorReader.ReadAllAsync(db, CancellationToken.None);
            Assert.Equal("Alpha Group", OrbitIndicatorReader.ById(all)(alpha.ToString())!.CustomerName);
            Assert.Equal(OrbitIndicatorReader.NotInOrbit, (await OrbitIndicatorReader.ReadAsync(db, Guid.NewGuid(), CancellationToken.None)).Status);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string> Scalar(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToString(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
