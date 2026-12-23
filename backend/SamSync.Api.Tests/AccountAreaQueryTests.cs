using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #34: the account, renewal, product and HOT history lists now fetch only the names they show instead of whole
/// tables. Runs on the in-memory provider and, where SAMSYNC_TEST_PG is set, on real PostgreSQL (the id lists become = ANY).
/// </summary>
public sealed class AccountAreaQueryTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Lists_show_the_right_names_on_the_in_memory_provider()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"area-a-{Guid.NewGuid():N}").Options;
        await using var db = new PlatformDbContext(options);
        await SeedAndCheck(db);
    }

    [Fact]
    public async Task Lists_show_the_right_names_on_real_postgres()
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
            await SeedAndCheck(db);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task SeedAndCheck(PlatformDbContext db)
    {
        var (owner, retirer, analyst, unrelated) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        db.Users.AddRange(
            new SharedUser { Id = owner, FullName = "Olu Owner", Email = "owner@example.test" },
            new SharedUser { Id = retirer, FullName = "Rae Retirer", Email = "retirer@example.test" },
            new SharedUser { Id = analyst, FullName = "Ana Analyst", Email = "analyst@example.test" },
            new SharedUser { Id = unrelated, FullName = "Nobody", Email = "nobody@example.test" });
        var (platform, location, support) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        db.LookupCatalog.AddRange(
            new SamLookupItem { Id = platform, Category = "Platform", Code = "p", DisplayName = "Cloud" },
            new SamLookupItem { Id = location, Category = "PlatformLocation", Code = "l", DisplayName = "EU" },
            new SamLookupItem { Id = support, Category = "SamSupport", Code = "s", DisplayName = "Lee Lookup" });
        var (a, b, archived) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        db.Accounts.AddRange(
            new SharedAccount { Id = a, Name = "Alpha", IsActive = true, RetiredAt = DateTimeOffset.UtcNow, RetiredByUserId = retirer },
            new SharedAccount { Id = b, Name = "Beta", IsActive = true },
            new SharedAccount { Id = archived, Name = "Gone", IsActive = true, ArchivedAt = DateTimeOffset.UtcNow });
        db.AccountProfiles.AddRange(
            new SamAccountProfile { AccountId = a, PlatformLookupId = platform, PlatformLocationLookupId = location, SamSupportLookupId = support, IntelAnalystUserId = analyst },
            new SamAccountProfile { AccountId = archived, PlatformLookupId = platform });
        var (p1, p2) = (Guid.NewGuid(), Guid.NewGuid());
        db.Products.AddRange(
            new SharedProduct { Id = p1, ProductName = "Agent", ProductSet = "Core", ProductVendor = "Acme" },
            new SharedProduct { Id = p2, ProductName = "Connector", ProductSet = "SIM", ProductVendor = "Acme" });
        var (ap1, ap2) = (Guid.NewGuid(), Guid.NewGuid());
        db.AccountProducts.AddRange(
            new SharedAccountProduct { Id = ap1, AccountId = a, ProductId = p1 },
            new SharedAccountProduct { Id = ap2, AccountId = b, ProductId = p2 });
        var (ra, rb) = (Guid.NewGuid(), Guid.NewGuid());
        db.AccountRenewals.AddRange(
            new SharedAccountRenewal { Id = ra, AccountId = a, StartDate = new(2027, 1, 1), EndDate = new(2027, 12, 31), OwnerUserId = owner },
            new SharedAccountRenewal { Id = rb, AccountId = b, StartDate = new(2027, 1, 1), EndDate = new(2028, 6, 30) });
        db.RenewalProducts.AddRange(
            new SharedRenewalProduct { RenewalId = ra, AccountProductId = ap1, LicenseCount = 5 },
            new SharedRenewalProduct { RenewalId = rb, AccountProductId = ap2 });
        db.HotCustomerPeriods.Add(new SamHotCustomerPeriod
        {
            Id = Guid.NewGuid(), AccountId = a, StartedAt = DateTimeOffset.UtcNow.AddDays(-3), EndedAt = DateTimeOffset.UtcNow,
            StartedByUserId = owner, EndedByUserId = retirer,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

        var accounts = await repo.GetAccountsAsync();
        Assert.Equal(["Alpha", "Beta"], accounts.Select(x => x.Name));
        var alpha = accounts[0];
        Assert.Equal(("Cloud", "EU", "Lee Lookup", "Ana Analyst", "Rae Retirer"),
            (alpha.Platform, alpha.PlatformLocation, alpha.SamSupportOwner, alpha.IntelligenceAnalyst, alpha.RetiredBy));
        Assert.Equal((string.Empty, null), (accounts[1].Platform, accounts[1].RetiredBy));

        var alphaRenewal = Assert.Single(await repo.GetRenewalsAsync(a.ToString()));
        Assert.Equal(("Alpha", "Olu Owner"), (alphaRenewal.AccountName, alphaRenewal.OwnerName));
        Assert.Equal([ap1.ToString()], alphaRenewal.ApplicableProductIds);
        Assert.Equal(5, Assert.Single(alphaRenewal.ProductAllocations).LicenseCount);
        var all = await repo.GetRenewalsAsync(null);
        Assert.Equal(["Alpha", "Beta"], all.Select(r => r.AccountName));
        Assert.Equal([ap2.ToString()], all[1].ApplicableProductIds);
        Assert.Empty(all[1].ProductAllocations);

        var products = await repo.GetAccountProductsAsync();
        Assert.Equal([("Alpha", "Agent", ra.ToString()), ("Beta", "Connector", rb.ToString())],
            products.Select(p => (p.AccountName, p.ProductName, p.RenewalId)));

        var spell = Assert.Single(await repo.GetHotHistoryAsync());
        Assert.Equal(("Alpha", "Olu Owner", "Rae Retirer"), (spell.AccountName, spell.StartedBy, spell.EndedBy));
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
