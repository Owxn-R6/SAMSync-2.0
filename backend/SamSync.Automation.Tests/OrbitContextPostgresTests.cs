using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>
/// Issue #33: the orbit.* tables have their own context, so a write that spans both must still be one transaction.
/// Runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it the test fails and says how to start one.
/// </summary>
public sealed class OrbitContextPostgresTests
{
    private static string Server => TestEnvironment.Postgres;

    private const string Health = """{"customerId":"cust-1","totalDevices":500,"activeDevices":470,"staleDevices":30,"quarantineCount":2,"signals":[{"signalKey":"stale","severity":"Red","title":"Stale agents"}]}""";

    [Fact]
    public async Task Pipeline_writes_shared_and_orbit_rows_together_from_a_pooled_context()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var provider = new ServiceCollection().AddSharedPostgres(connection).BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var conn = await SeedAsync(db);

            var summary = await new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance)
                .UpsertAndProjectAsync(db, conn, null, "health_metrics", [new("cust-1", Health, DateTimeOffset.UtcNow)]);

            Assert.Equal(1, summary.CanonicalProjectedCount);
            await using var fresh = Open(connection);
            await using var orbit = OrbitDbContext.On(fresh);
            Assert.Equal(1, await fresh.ConnectorRecords.CountAsync());
            Assert.Equal(1, await orbit.PlatformChecks.CountAsync());
            Assert.Equal(1, await orbit.AccountMetricsDaily.CountAsync());
            Assert.Equal(1, await orbit.Signals.CountAsync());
        });
    }

    [Fact]
    public async Task Pipeline_saves_nothing_when_the_orbit_write_fails()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var db = Open(connection);
            var conn = await SeedAsync(db);
            await Execute(connection, "ALTER TABLE orbit.signals ADD CONSTRAINT no_signals CHECK (false)");

            await Assert.ThrowsAsync<DbUpdateException>(() => new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance)
                .UpsertAndProjectAsync(db, conn, null, "health_metrics", [new("cust-1", Health, DateTimeOffset.UtcNow)]));

            await using var fresh = Open(connection);
            await using var orbit = OrbitDbContext.On(fresh);
            Assert.Equal(0, await fresh.ConnectorRecords.CountAsync());
            Assert.Equal(0, await fresh.AuditLogs.CountAsync());
            Assert.Equal(0, await orbit.PlatformChecks.CountAsync());
            Assert.Equal(0, await orbit.AccountMetricsDaily.CountAsync());
        });
    }

    [Fact]
    public async Task On_shares_the_connection_and_joins_an_open_transaction()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var db = Open(connection);
            var conn = await SeedAsync(db);
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync();
                await using var orbit = OrbitDbContext.On(db);
                Assert.Same(db.Database.GetDbConnection(), orbit.Database.GetDbConnection());
                db.AuditLogs.Add(new SharedAuditLog { Id = Guid.NewGuid(), Action = "Test", EntityTable = "t", OccurredAt = DateTimeOffset.UtcNow });
                orbit.PlatformChecks.Add(new OrbitPlatformCheck
                {
                    Id = Guid.NewGuid(), AccountId = conn.AccountId!.Value, SourcePlatform = "SnowSLM", Status = "Healthy", CheckedAt = DateTimeOffset.UtcNow
                });
                await OrbitDbContext.SaveChangesTogetherAsync(db, orbit);
                Assert.Equal(1, await orbit.PlatformChecks.CountAsync());
                await tx.RollbackAsync();
            });

            await using var fresh = Open(connection);
            Assert.Equal(0, await fresh.AuditLogs.CountAsync());
            Assert.Equal(0, await OrbitDbContext.On(fresh).PlatformChecks.CountAsync());
        });
    }

    // Issue #435: a new catalogue product, its account product, renewal and link all go in one save, in the order the foreign keys need
    [Fact]
    public async Task Snow_Atlas_licences_save_as_products_with_renewals_and_a_second_read_adds_none()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var db = Open(connection);
            var accountId = Guid.NewGuid();
            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Atlas Acct", IsActive = true });
            var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), AccountId = accountId, PlatformType = "SnowAtlas", ConnectionName = "Atlas", TenantOrSiteKey = "t-x", AuthMode = "OAuthClientCredentials" };
            db.PlatformConnections.Add(conn);
            await db.SaveChangesAsync();
            var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
            string Reading(int n) => $$"""{"checkedAt":"2026-12-23T10:0{{n}}:00Z","total":120,"reporting":100,"errors":{},"licences":[{"ref":"SA-1","product":"Snow Atlas Platform","quantity":150,"start":"2026-01-01","end":"2027-01-01"}]}""";

            await pipeline.UpsertAndProjectAsync(db, conn, null, "technical_health", [new("t-x", Reading(1), DateTimeOffset.UtcNow)]);
            await pipeline.UpsertAndProjectAsync(db, conn, null, "technical_health", [new("t-x", Reading(2), DateTimeOffset.UtcNow)]);

            await using var fresh = Open(connection);
            Assert.Equal(1, await fresh.AccountProducts.CountAsync(p => p.SourceRef == "SA-1"));
            Assert.Equal(150, (await fresh.AccountRenewals.SingleAsync()).LicenseCount);
            Assert.Equal(1, await fresh.RenewalProducts.CountAsync());
            var profile = await fresh.AccountProfiles.SingleAsync();
            Assert.Equal((120, "SnowAtlas"), (profile.DeviceCount, profile.DeviceCountSource));
        });
    }

    // Issue #468: the raised-via re-read's case list, against real Postgres (jsonb payloads, the join on servicenow_case_id)
    [Fact]
    public async Task Origin_unread_cases_query_runs_on_Postgres()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var db = Open(connection);
            var conn = (await SeedAsync(db)).Id;
            await ServiceNowCaseScopeTests.SeedOriginCasesAsync(db, conn);

            await using var fresh = Open(connection);
            Assert.Equal(["open-old", "closed-old"], await ServiceNowCaseScope.OriginUnreadSysIdsAsync(fresh, conn, default));

            // Issue #474: asked for twice and never returned, a case drops off the list; the other is still asked for
            for (var i = 0; i < ServiceNowCaseScope.OriginRereadTries; i++)
            {
                await using var marking = Open(connection);
                await ServiceNowCaseScope.MarkOriginRereadMissedAsync(marking, conn, ["closed-old", "not-stored"], default);
                await using var check = Open(connection);
                Assert.Equal(i == 0 ? ["open-old", "closed-old"] : ["open-old"], await ServiceNowCaseScope.OriginUnreadSysIdsAsync(check, conn, default));
            }
        });
    }

    // Issue #545: the ORBIT reading comparison runs against real Postgres (two queries, the second by id list)
    [Fact]
    public async Task Orbit_health_change_events_are_raised_on_Postgres()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var db = Open(connection);
            var account = (await SeedAsync(db)).AccountId!.Value;
            var today = new DateOnly(2027, 1, 10);
            await using (var orbit = OrbitDbContext.On(db))
            {
                orbit.AccountMetricsDaily.AddRange(
                    AppEventTests.OrbitReading(account, today.AddDays(-1), "amber", 60), AppEventTests.OrbitReading(account, today, "red", 40, trend: -25));
                await orbit.SaveChangesAsync();
            }

            HashSet<string> listened = [SamSyncOrbit.SharedData.Automation.AppEvents.OrbitHealthChanged];
            Assert.Equal(1, await AppEventRecords.RaiseTimeEventsAsync(db, listened, today, default));
            await using var fresh = Open(connection);
            Assert.Equal(0, await AppEventRecords.RaiseTimeEventsAsync(fresh, listened, today, default));
            var evt = await fresh.AppEvents.SingleAsync();
            Assert.Equal((account, $"{today:yyyy-MM-dd}/red/40"), (evt.AccountId!.Value, evt.DedupeKey));
            Assert.Contains("\"oldBand\": \"amber\"", evt.PayloadJson);
        });
    }

    internal static PlatformDbContext Open(string connection)
        => new(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);

    private static async Task<SharedPlatformConnection> SeedAsync(PlatformDbContext db)
    {
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "SLM Acct", IsActive = true });
        db.AccountIdentifiers.Add(new SharedAccountIdentifier
        {
            Id = Guid.NewGuid(), AccountId = accountId, IdentifierType = "snow_slm_customer_id", IdentifierValue = "cust-1", IsPrimary = true
        });
        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), AccountId = accountId, PlatformType = "SnowSLM", ConnectionName = "SLM", AuthMode = "BasicApiKey"
        };
        db.PlatformConnections.Add(conn);
        await db.SaveChangesAsync();
        return conn;
    }

    internal static async Task WithDatabaseAsync(Func<string, Task> test, string prefix = "samsync_orbit")
    {
        var name = $"{prefix}_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using (var db = Open(connection))
            {
                await db.Database.EnsureCreatedAsync();
                // EnsureCreated makes only PlatformDbContext's tables now; the orbit schema comes from its own context
                await using var orbit = OrbitDbContext.On(db);
                await Execute(connection, "CREATE SCHEMA IF NOT EXISTS orbit");
                await orbit.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
            }
            await test(connection);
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
}
