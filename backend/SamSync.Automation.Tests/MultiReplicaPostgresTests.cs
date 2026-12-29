using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>
/// Issue #27: two automation engine replicas on one real PostgreSQL database, built by the db scripts. They share each
/// connection's rate limit, never claim the same outbound job, and pick up a job a stopped replica left Processing.
/// Runs where SAMSYNC_TEST_PG names a throwaway server (CI does).
/// </summary>
public sealed class MultiReplicaPostgresTests
{
    [Fact]
    public async Task Two_replicas_share_a_connections_rate_limit()
    {
        await WithDatabaseAsync(async connection =>
        {
            var conn = await SeedConnectionAsync(connection, rateLimitRpm: 5);
            var (a, b) = (Replica(connection), Replica(connection));

            var tries = Enumerable.Range(0, 20).Select(async i =>
            {
                await using var scope = (i % 2 == 0 ? a : b).ScopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
                return await (i % 2 == 0 ? a : b).TryAcquireRateLimitAsync(db, conn, default);
            });
            Assert.Equal(5, (await Task.WhenAll(tries)).Count(taken => taken));

            // A minute on, the allowance is back
            await Execute(connection, $"UPDATE platform.connector_rate_windows SET window_start = now() - interval '61 seconds' WHERE connection_id = '{conn.Id}'");
            await using var check = a.ScopeFactory.CreateAsyncScope();
            Assert.True(await a.TryAcquireRateLimitAsync(check.ServiceProvider.GetRequiredService<SamSyncDbContext>(), conn, default));
        });
    }

    [Fact]
    public async Task Two_replicas_never_claim_the_same_job_and_a_stopped_replicas_job_is_taken_over_after_its_lease()
    {
        await WithDatabaseAsync(async connection =>
        {
            // A disabled connection: each claimed job fails once, with no HTTP, so RetryCount counts the claims
            var conn = await SeedConnectionAsync(connection, rateLimitRpm: 60, enabled: false);
            var jobs = Enumerable.Range(0, 40).Select(_ => Guid.NewGuid()).ToList();
            foreach (var id in jobs)
                await Execute(connection, $"""
                    INSERT INTO platform.outbound_sync_jobs (id, connection_id, source_app, entity_table, entity_id, operation, idempotency_key, next_attempt_at)
                    VALUES ('{id}', '{conn.Id}', 'samsync', 'shared.cases', gen_random_uuid(), 'Create', '{id}', now() - interval '1 minute')
                    """);
            Guid stranded = Guid.NewGuid(), running = Guid.NewGuid();
            await Execute(connection, $"""
                INSERT INTO platform.outbound_sync_jobs (id, connection_id, source_app, entity_table, entity_id, operation, idempotency_key, status, next_attempt_at)
                VALUES ('{stranded}', '{conn.Id}', 'samsync', 'shared.cases', gen_random_uuid(), 'Create', '{stranded}', 'Processing', now() - interval '1 minute'),
                       ('{running}', '{conn.Id}', 'samsync', 'shared.cases', gen_random_uuid(), 'Create', '{running}', 'Processing', now() + interval '30 minutes')
                """);

            var (a, b) = (new OutboundSyncProcessor(Replica(connection)), new OutboundSyncProcessor(Replica(connection)));
            var claimed = 0;
            for (var round = 0; round < 3; round++)
                claimed += (await Task.WhenAll(a.ProcessOutboundAsync(), b.ProcessOutboundAsync())).Sum(r => r.ClaimedCount);

            Assert.Equal(41, claimed);
            await using var db = Open(connection);
            var rows = await db.OutboundSyncJobs.AsNoTracking().ToDictionaryAsync(j => j.Id);
            Assert.All(jobs.Append(stranded), id => Assert.Equal(("Failed", 1), (rows[id].Status, rows[id].RetryCount)));
            // Another replica is still within its lease on this one: left alone
            Assert.Equal(("Processing", 0), (rows[running].Status, rows[running].RetryCount));
        });
    }

    private static ConnectorSyncSupport Replica(string connection)
    {
        var services = new ServiceCollection();
        services.AddDbContext<SamSyncDbContext>(o => o.UseSharedPostgres(connection));
        services.ForwardPlatformDbContext();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["CONNECTOR_ENCRYPTION_KEY"] = Convert.ToBase64String(new byte[32]) }).Build();
        services.AddScoped<IConnectorSecretStore>(s => new EncryptedPostgresConnectorSecretStore(s.GetRequiredService<SamSyncDbContext>(), config));
        var sp = services.BuildServiceProvider();
        return new ConnectorSyncSupport(sp.GetRequiredService<IServiceScopeFactory>(), new ConnectorAdapterRegistry([]),
            new NoHttp(), config, NullLogger<ConnectorSyncWorker>.Instance);
    }

    private static async Task<SharedPlatformConnection> SeedConnectionAsync(string connection, int rateLimitRpm, bool enabled = true)
    {
        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthAuthorizationCode",
            RateLimitRpm = rateLimitRpm, IsEnabled = enabled
        };
        await using var db = Open(connection);
        db.PlatformConnections.Add(conn);
        await db.SaveChangesAsync();
        return conn;
    }

    private sealed class NoHttp : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("No HTTP in these tests.");
    }

    private static SamSyncDbContext Open(string connection)
        => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);

    private static async Task WithDatabaseAsync(Func<string, Task> test)
    {
        var server = TestEnvironment.Postgres;
        var name = $"replicas_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
        try
        {
            await Execute(server, $"CREATE DATABASE {name}");
            foreach (var script in Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f))).Order(StringComparer.Ordinal))
                await Execute(connection, await File.ReadAllTextAsync(script));
            await test(connection);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
