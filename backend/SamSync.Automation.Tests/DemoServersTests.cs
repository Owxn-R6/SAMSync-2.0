using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SamSync.Automation;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>The demo feed checks the made-up servers of db/demo/demo_seed_servers.sql in, as the engine's own role, and nothing else.</summary>
[Collection("Real PostgreSQL")]
public sealed class DemoServersTests
{
    [Fact]
    public async Task The_feed_checks_in_only_the_made_up_servers_on_demo_and_keeps_their_history_bounded()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_orbit_demo_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await OrbitContextPostgresTests.Execute(server, $"CREATE DATABASE {name}");
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "db"))) root = root.Parent!;
            var db = Path.Combine(root.FullName, "db");
            foreach (var script in Directory.GetFiles(db, "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !Path.GetFileName(f).StartsWith("014_", StringComparison.Ordinal))
                         .Order(StringComparer.Ordinal).Append(Path.Combine(db, "demo", "demo_seed.sql")).Append(Path.Combine(db, "demo", "demo_seed_servers.sql")))
                await OrbitContextPostgresTests.Execute(connection, await File.ReadAllTextAsync(script));

            // The app deployed before the seed ran: only db/003's server is there, without the seed's grants, and the feed carries on
            var engine = new NpgsqlConnectionStringBuilder(connection) { Options = "-c role=role_auto_engine" }.ConnectionString;
            await OrbitContextPostgresTests.Execute(connection, "REVOKE ALL ON samsync.monitor_servers FROM role_auto_engine");
            await OrbitContextPostgresTests.Execute(connection, "UPDATE samsync.master_servers SET archived_at = now() WHERE id <> '92929292-9292-9292-9292-929292929101'");
            await Feed(engine, "Host=elsewhere;Database=samsync_orbit_dev").RunDueAsync(DateTimeOffset.UtcNow.AddDays(-2), default);
            await OrbitContextPostgresTests.Execute(connection, "UPDATE samsync.master_servers SET archived_at = NULL; GRANT SELECT, UPDATE ON samsync.monitor_servers TO role_auto_engine");

            // A server somebody added by hand, and the made-up ones silent for a day with a reading that is too old to keep
            var other = Guid.NewGuid();
            await OrbitContextPostgresTests.Execute(connection, $"""
                INSERT INTO samsync.master_servers (id, server_name, last_telemetry_at) VALUES ('{other}', 'DEMO-HAND-ADDED', now() - interval '1 day');
                UPDATE samsync.master_servers SET last_telemetry_at = now() - interval '1 day' WHERE id <> '{other}';
                DELETE FROM samsync.server_performance_logs WHERE checked_in_at > now() - interval '1 day';
                INSERT INTO samsync.server_performance_logs (server_id, checked_in_at, cpu_usage_pct, ram_usage_gb)
                VALUES ('92929292-9292-9292-9292-929292929101', now() - interval '40 days', 1, 1);
                """);

            async Task<(List<SamMasterServer> Servers, List<SamServerPerformanceLog> Logs, int Notifications)> Read()
            {
                await using var read = OrbitContextPostgresTests.Open(connection);
                return (await read.MasterServers.AsNoTracking().OrderBy(s => s.ServerName).ToListAsync(),
                    await read.ServerPerformanceLogs.AsNoTracking().ToListAsync(),
                    await read.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM platform.notifications").SingleAsync());
            }
            var before = await Read();
            var now = DateTimeOffset.UtcNow;

            // Not demo as far as the engine can tell: nothing moves
            var asEngine = new NpgsqlConnectionStringBuilder(connection) { Options = "-c role=role_auto_engine" }.ConnectionString;
            await Assert.ThrowsAsync<InvalidOperationException>(() => Feed(asEngine, connection).RunDueAsync(now, default));
            Assert.Equal(before.Logs.Count, (await Read()).Logs.Count);

            var feed = Feed(asEngine, "Host=elsewhere;Database=samsync_orbit_dev");
            await feed.RunDueAsync(now, default);
            await feed.RunDueAsync(now.AddMinutes(5), default);

            var after = await Read();
            foreach (var (was, is_) in before.Servers.Zip(after.Servers))
            {
                if (was.Id == other) Assert.Equal(was.LastTelemetryAt, is_.LastTelemetryAt);
                else Assert.True(is_.LastTelemetryAt > now, is_.ServerName);
                Assert.Equal((was.MonitorRag, was.ServicesJson, was.LastAlertedRag), (is_.MonitorRag, is_.ServicesJson, is_.LastAlertedRag));
            }
            Assert.Equal(8, DemoFeed.MadeUpServers.Intersect(after.Servers.Select(s => s.Id)).Count());
            Assert.Equal(before.Logs.Count - 1 + 8, after.Logs.Count);   // the old one gone, one new each, none for the second poll
            Assert.DoesNotContain(after.Logs, l => l.ServerId == other || l.CheckedInAt < now.AddDays(-30));
            Assert.Equal(before.Notifications, after.Notifications);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await OrbitContextPostgresTests.Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static DemoFeed Feed(string demo, string live) => new(() => OrbitContextPostgresTests.Open(demo), live,
        new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance),
        new OutboundUrlValidator(new FixedDns(), new ConfigurationBuilder().Build()), new LocalJobLock(), NullLogger<DemoFeed>.Instance);

    private sealed class FixedDns : IDnsResolver
    {
        public Task<System.Net.IPAddress[]> ResolveAsync(string host, CancellationToken ct = default) => Task.FromResult(new[] { System.Net.IPAddress.Parse("93.184.216.34") });
    }
}
