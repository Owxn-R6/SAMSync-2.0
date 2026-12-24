using Admin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>
/// Issue #451: db/078 and the background worker's claim on real PostgreSQL. One run at a time, a run another replica holds is
/// skipped rather than waited on, a quiet run is taken over, and one that keeps stopping is given up. Runs where
/// SAMSYNC_TEST_PG names a throwaway server (CI does).
/// </summary>
public sealed class DatasetPollRunClaimTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Claims_skip_locked_runs_take_over_quiet_ones_and_allow_one_active_run()
    {
        if (Server is null) { Assert.Null(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")); return; }
        var name = $"pollrun_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "078_dataset_poll_runs.sql"));
            await Execute(connection, "CREATE SCHEMA shared; CREATE SCHEMA platform; CREATE TABLE shared.users (id uuid PRIMARY KEY);");
            await Execute(connection, script);
            await Execute(connection, script);

            // The start endpoint saves a run and its items in one SaveChanges: db/078's foreign key needs the run first
            await using (var start = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options))
            {
                var started = new PlatformDatasetPollRun { Id = Guid.NewGuid(), TriggeredBy = "admin@example.com", Status = "finished" };
                start.DatasetPollRunItems.Add(new PlatformDatasetPollRunItem { RunId = started.Id, Position = 0, DatasetId = Guid.NewGuid() });
                start.DatasetPollRuns.Add(started);
                await start.SaveChangesAsync();
            }

            Guid a = Guid.NewGuid(), b = Guid.NewGuid();
            await Execute(connection, $"""
                INSERT INTO platform.dataset_poll_runs (id, triggered_by) VALUES ('{a}', 'admin@example.com');
                INSERT INTO platform.dataset_poll_run_items (run_id, position, dataset_id) VALUES ('{a}', 0, gen_random_uuid()), ('{a}', 1, gen_random_uuid());
                """);
            var second = await Assert.ThrowsAsync<PostgresException>(() =>
                Execute(connection, $"INSERT INTO platform.dataset_poll_runs (id, triggered_by) VALUES ('{b}', 'other@example.com')"));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);

            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);

            // Another replica is part-way through claiming it: skipped at once, not waited on
            await using (var other = new NpgsqlConnection(connection))
            {
                await other.OpenAsync();
                await using var tx = await other.BeginTransactionAsync();
                await using (var lockIt = new NpgsqlCommand($"SELECT 1 FROM platform.dataset_poll_runs WHERE id = '{a}' FOR UPDATE", other, tx))
                    await lockIt.ExecuteNonQueryAsync();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                Assert.Null(await DatasetPollRunWorker.ClaimAsync(db, timeout.Token));
            }

            Assert.Equal(a, await DatasetPollRunWorker.ClaimAsync(db, default));
            Assert.Null(await DatasetPollRunWorker.ClaimAsync(db, default)); // running, heartbeat fresh

            // Its worker went quiet (restart): taken over, and counted
            await Execute(connection, $"UPDATE platform.dataset_poll_runs SET heartbeat_at = now() - interval '10 minutes' WHERE id = '{a}'");
            Assert.Equal(a, await DatasetPollRunWorker.ClaimAsync(db, default));
            var run = await db.DatasetPollRuns.AsNoTracking().SingleAsync(r => r.Id == a);
            Assert.Equal(("running", 2), (run.Status, run.Attempts));

            // One that keeps stopping is given up, and its data sets marked as never polled
            await Execute(connection, $"UPDATE platform.dataset_poll_runs SET attempts = {DatasetPollRunWorker.MaxAttempts + 1} WHERE id = '{a}'");
            await DatasetPollRunWorker.ProcessAsync(db, new AdminAutoEngineClient(null!, new ConfigurationBuilder().Build()), a, default);
            db.ChangeTracker.Clear();
            Assert.Equal("failed", (await db.DatasetPollRuns.SingleAsync(r => r.Id == a)).Status);
            Assert.All(await db.DatasetPollRunItems.Where(i => i.RunId == a).ToListAsync(), i => Assert.Equal("skipped", i.Status));

            // No run active any more, so a new one may start
            await Execute(connection, $"INSERT INTO platform.dataset_poll_runs (id, triggered_by) VALUES ('{b}', 'other@example.com')");
            Assert.Equal(b, await DatasetPollRunWorker.ClaimAsync(db, default));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "db"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not find the repository root (a folder with db/).");
    }
}
