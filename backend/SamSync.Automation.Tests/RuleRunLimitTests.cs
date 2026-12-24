using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>
/// Issue #465: a rule runs at most MaxRunsPerHour times an hour, counted in the database so replicas share one count.
/// The Postgres test runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it the test fails and says how to start one.
/// </summary>
public sealed class RuleRunLimitTests
{
    private static string Server => TestEnvironment.Postgres;

    private static PlatformAutomationJobRun Run(PlatformAutomationRule rule, string trigger = "Schedule") => new()
    {
        Id = Guid.NewGuid(), JobName = $"rule:{rule.Name}", RuleId = rule.Id, TriggerSource = trigger, Status = "Running", StartedAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task Replicas_starting_at_once_share_one_count_and_the_skip_is_recorded_once()
    {
        var name = $"samsync_runlimit_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            var rule = new PlatformAutomationRule { Id = Guid.NewGuid(), Name = "Chatty", MaxRunsPerHour = 5 };
            await using (var db = Open(connection))
            {
                await db.Database.EnsureCreatedAsync();
                db.AutomationRules.Add(rule);
                await db.SaveChangesAsync();
            }
            // db/082 runs twice without harm and refuses a limit of 0
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "082_rule_run_limit.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, $"UPDATE platform.automation_rules SET max_runs_per_hour = 0 WHERE id = '{rule.Id}'"));

            // Each start has its own context and connection, as separate replicas would
            var started = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
            {
                await using var db = Open(connection);
                return await RuleRunLimit.TryStartAsync(db, rule, Run(rule), default);
            }));
            Assert.Equal(5, started.Count(s => s));

            await using (var db = Open(connection))
            {
                // A manual Run now is not held to the limit
                Assert.True(await RuleRunLimit.TryStartAsync(db, rule, Run(rule, RuleRunLimit.Manual), default));
                Assert.False(await RuleRunLimit.TryStartAsync(db, rule, Run(rule), default));

                var runs = await db.AutomationJobRuns.AsNoTracking().Where(r => r.RuleId == rule.Id).ToListAsync();
                Assert.Equal(5, runs.Count(r => r.Status == "Running" && r.TriggerSource == "Schedule"));
                Assert.Single(runs, r => r.TriggerSource == RuleRunLimit.Manual);
                var skip = Assert.Single(runs, r => r.Status == RuleRunLimit.Skipped);
                Assert.Contains("Ran 5 times", skip.SummaryJson);

                // An hour later the rule may run again
                await db.AutomationJobRuns.ExecuteUpdateAsync(s => s.SetProperty(r => r.StartedAt, r => r.StartedAt.AddHours(-1)));
                Assert.True(await RuleRunLimit.TryStartAsync(db, rule, Run(rule), default));
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    [Fact]
    public async Task Api_calls_over_the_limit_get_429_and_one_skip_in_the_history()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await using var secrets = new InboundDbContext(new DbContextOptionsBuilder<InboundDbContext>().UseInMemoryDatabase($"inbound-{Guid.NewGuid():N}").Options);
        var rule = new PlatformAutomationRule
        {
            Id = Guid.NewGuid(), Name = "Orders", TriggerType = "Api", MaxRunsPerHour = 2,
            ActionsJson = """[{"type":"notify","title":"Order","message":"x"}]"""
        };
        db.AutomationRules.Add(rule);
        await db.SaveChangesAsync();
        var secret = await InboundTrigger.NewSecretAsync(secrets, rule.Id, default);

        var statuses = new List<int>();
        for (var i = 0; i < 4; i++)
            statuses.Add((await InboundTrigger.ReceiveAsync(db, secrets, new PostgresOutboxMessageBus(db), new InboundRuleLimiter(), rule.Id, new InboundCall(secret, "{}"), default)).Status);

        Assert.Equal([202, 202, 429, 429], statuses);
        Assert.Equal(2, await db.OutboxEvents.CountAsync());
        var runs = await db.AutomationJobRuns.AsNoTracking().Where(r => r.RuleId == rule.Id).ToListAsync();
        Assert.Equal(2, runs.Count(r => r.Status == "Succeeded" && r.FinishedAt != null));
        Assert.Single(runs, r => r.Status == RuleRunLimit.Skipped);
    }

    private static PlatformDbContext Open(string connection)
        => new(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);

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
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Could not find the repository root.");
    }
}
