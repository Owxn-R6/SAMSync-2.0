extern alias automation;
using automation::SamSync.Automation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Api.Data;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #435: the device count comes from Snow Atlas until someone types one, and Snow Atlas licences show as products.</summary>
public sealed class DeviceCountFromSnowAtlasTests
{
    private const string Actor = "consultant@example.test";

    private static ConnectorPolledRecord Reading(int total, int minutes) =>
        new("t-acme", $$"""{"checkedAt":"2026-12-23T10:{{minutes:00}}:00Z","total":{{total}},"reporting":{{total}},"errors":{},"licences":[{"ref":"SA-9","product":"Snow Atlas Platform","quantity":10,"end":"2027-06-30"}]}""",
            DateTimeOffset.UtcNow.AddMinutes(minutes));

    [Fact]
    public async Task Snow_Atlas_fills_the_count_until_it_is_typed_by_hand()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"devices-{Guid.NewGuid():N}").Options);
        var accountId = Guid.NewGuid();
        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), AccountId = accountId, PlatformType = "SnowAtlas", ConnectionName = "Atlas", TenantOrSiteKey = "t-acme", AuthMode = "OAuthClientCredentials" };
        db.AddRange(conn, new SharedAccount { Id = accountId, Name = "Acme", IsActive = true });
        await db.SaveChangesAsync();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), new NoOpOutboundSyncDispatcher());

        await pipeline.UpsertAndProjectAsync(db, conn, null, "technical_health", [Reading(300, 1)]);
        var account = (await repo.GetAccountsAsync()).Single();
        Assert.Equal((300, "SnowAtlas"), (account.DeviceCount!.Value, account.DeviceCountSource));
        Assert.NotNull(account.DeviceCountSetAt);
        var product = (await repo.GetAccountProductsAsync()).Single();
        Assert.Equal(("Snow Atlas Platform", "SA-9", "SnowAtlas", (string?)null), (product.ProductName, product.OrderReference, product.Source, product.EndedAt));

        // A save that leaves the count alone keeps it as Snow Atlas's
        account.Vendors = "Microsoft";
        Assert.Equal("SnowAtlas", (await repo.UpdateAccountAsync(account.Id, account, Actor))!.DeviceCountSource);

        account.DeviceCount = 280;
        var saved = (await repo.UpdateAccountAsync(account.Id, account, Actor))!;
        Assert.Null(saved.DeviceCountSource);
        Assert.NotNull(saved.DeviceCountSetAt);

        await pipeline.UpsertAndProjectAsync(db, conn, null, "technical_health", [Reading(310, 2)]);
        db.ChangeTracker.Clear();
        account = (await repo.GetAccountsAsync()).Single();
        Assert.Equal((280, (string?)null), (account.DeviceCount!.Value, account.DeviceCountSource));
    }
}
