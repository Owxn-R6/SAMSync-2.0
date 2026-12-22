using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issues #27 and #28: what the in-memory provider can't show. Runs where SAMSYNC_TEST_PG names a throwaway server
/// (CI does); without it these pass having checked nothing.
/// </summary>
public sealed class RealPostgresTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Job_lock_lets_one_holder_in_at_a_time()
    {
        if (Server is null) return;
        var (first, second) = (new PostgresJobLock(Server), new PostgresJobLock(Server));
        var job = $"test:{Guid.NewGuid():N}";

        await using (var held = await first.AcquireAsync(job, wait: false, default))
        {
            Assert.NotNull(held);
            Assert.Null(await second.AcquireAsync(job, wait: false, default));
        }

        await using var next = await second.AcquireAsync(job, wait: true, default);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task Writes_with_their_outbox_rows_work_under_the_retrying_strategy_and_script_045_applies_twice()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options;
            await using var db = new PlatformDbContext(options);
            await db.Database.EnsureCreatedAsync();
            var accountId = Guid.NewGuid();
            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            await repo.CreateRenewalAsync(new AccountRenewal
            {
                AccountId = accountId.ToString(), BillingSchedule = "Annual", DealLength = "1 Year",
                StartDate = "2027-01-01", EndDate = "2027-12-31", ApplicableProductIds = [Guid.NewGuid().ToString()],
            }, "lead@example.test");
            await repo.CreateProjectAsync(new ConsultancyProject { AccountId = accountId.ToString(), ProjectName = "Healthcheck" }, "lead@example.test");

            Assert.Equal(1, await db.AccountRenewals.CountAsync());
            Assert.Equal(1, await db.OutboxEvents.CountAsync());

            // Two copies of a built-in rule: the script keeps the older as built-in and can run again
            foreach (var age in new[] { 2, 1 })
            {
                db.AutomationRules.Add(new PlatformAutomationRule
                {
                    Id = Guid.NewGuid(), Name = $"Copy {age}", JobKey = "a.job", TargetApp = "samsync", TriggerType = "Schedule",
                    IsBuiltIn = true, IsEnabled = true, CreatedAt = DateTimeOffset.UtcNow.AddDays(-age), UpdatedAt = DateTimeOffset.UtcNow,
                });
            }
            await db.SaveChangesAsync();
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "045_one_built_in_rule_per_job.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            var builtIn = await db.AutomationRules.AsNoTracking().SingleAsync(r => r.IsBuiltIn);
            Assert.Equal("Copy 2", builtIn.Name);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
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
