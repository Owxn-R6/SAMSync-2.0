using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #484: a vendor case linked by hand to a customer case shows on both, is audited, and goes nowhere outside Sync.
/// Real PostgreSQL (SAMSYNC_TEST_PG, required).
/// </summary>
public sealed class VendorCaseLinkTests
{
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task Links_and_unlinks_a_vendor_case_and_a_customer_case_on_postgres()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var (vendor, customer, other, archived) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Sue Support", Email = "support@example.test", AppRole = "Support" });
            db.Cases.AddRange(
                new SharedCase { Id = vendor, CaseNumber = "05137938", VendorCaseRef = "05137938", CaseSource = "Flexera", IsVendorCase = true, IsActive = true, State = "Open", OpenedAt = DateTimeOffset.UtcNow },
                new SharedCase { Id = customer, CaseNumber = "CS0012345", CaseSource = "ServiceNow", ServicenowCaseId = "sn-1", IsActive = true, State = "Open", OpenedAt = DateTimeOffset.UtcNow },
                new SharedCase { Id = other, CaseNumber = "CS0012346", CaseSource = "ServiceNow", ServicenowCaseId = "sn-2", IsActive = true, State = "Open", OpenedAt = DateTimeOffset.UtcNow },
                new SharedCase { Id = archived, CaseNumber = "05000000", CaseSource = "Flexera", IsVendorCase = true, IsActive = true, State = "Open", OpenedAt = DateTimeOffset.UtcNow, ArchivedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new NoOpMessageBus(), new PostgresOutboundSyncDispatcher(db));

            // Either case may be given first
            Assert.Equal(200, (await repo.SetVendorCaseLinkAsync(customer.ToString(), vendor.ToString(), true, "support@example.test")).StatusCode);
            Assert.Equal(200, (await repo.SetVendorCaseLinkAsync(vendor.ToString(), customer.ToString(), true, "support@example.test")).StatusCode);
            var cases = (await repo.GetCasesAsync()).ToDictionary(c => c.CaseNumber);
            Assert.Equal([customer.ToString()], cases["05137938"].LinkedCaseIds);
            Assert.Equal([vendor.ToString()], cases["CS0012345"].LinkedCaseIds);
            Assert.Empty(cases["CS0012346"].LinkedCaseIds);

            // Two customer cases, two vendor cases, a case with itself, an archived or unknown case: refused
            Assert.Equal(400, (await repo.SetVendorCaseLinkAsync(customer.ToString(), other.ToString(), true, "support@example.test")).StatusCode);
            Assert.Equal(404, (await repo.SetVendorCaseLinkAsync(vendor.ToString(), vendor.ToString(), true, "support@example.test")).StatusCode);
            Assert.Equal(404, (await repo.SetVendorCaseLinkAsync(archived.ToString(), other.ToString(), true, "support@example.test")).StatusCode);
            Assert.Equal(404, (await repo.SetVendorCaseLinkAsync(Guid.NewGuid().ToString(), other.ToString(), true, "support@example.test")).StatusCode);
            Assert.Equal(404, (await repo.SetVendorCaseLinkAsync("not-an-id", other.ToString(), true, "support@example.test")).StatusCode);

            Assert.Equal(200, (await repo.SetVendorCaseLinkAsync(vendor.ToString(), customer.ToString(), false, "support@example.test")).StatusCode);
            Assert.Empty((await repo.GetCasesAsync()).Single(c => c.CaseNumber == "05137938").LinkedCaseIds);

            // One audit row per change (the repeated link changed nothing), and nothing queued for ServiceNow
            var audit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityId == vendor).OrderBy(a => a.OccurredAt).Select(a => a.Action).ToListAsync();
            Assert.Equal(["VendorCaseLinked", "VendorCaseUnlinked"], audit);
            Assert.Empty(await db.OutboundSyncJobs.AsNoTracking().ToListAsync());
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

    private sealed class NoOpMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
