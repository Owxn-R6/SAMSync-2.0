using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SnowAtlasHealth;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>
/// Issue #435: a Snow Atlas reading fills the account's products (one per licence) and its device count.
/// Uses the made-up Snow Atlas (orbit/demo/fake-atlas/scenarios.json): Contoso has two licences, Litware one that has run out.
/// </summary>
public sealed class SnowAtlasAccountFillTests
{
    private readonly SamSyncDbContext _db = new(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"atlas-fill-{Guid.NewGuid():N}").Options);
    private readonly ConnectorUpsertPipeline _pipeline = new(NullLogger<ConnectorUpsertPipeline>.Instance);
    private readonly Guid _accountId = Guid.NewGuid();
    private SharedPlatformConnection _conn = null!;

    private async Task<JsonObject> ReadAsync(string name)
    {
        _db.Accounts.Add(new SharedAccount { Id = _accountId, Name = name, IsActive = true });
        _conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), AccountId = _accountId, PlatformType = "SnowAtlas", ConnectionName = name,
            BaseUrl = SnowAtlasRegions.DemoBaseUrl, TenantOrSiteKey = "t-" + name, AuthMode = "OAuthClientCredentials"
        };
        _db.PlatformConnections.Add(_conn);
        await _db.SaveChangesAsync();
        var adapter = new SnowAtlasHealthAdapter(new OutboundUrlValidator(new FixedDnsResolver(IPAddress.Parse("93.184.216.34")), new ConfigurationBuilder().Build()),
            new SnowAtlasHealthOptions { SpacingMs = 0 });
        var ctx = new ConnectorConnectionContext(Guid.NewGuid(), "SnowAtlas", SnowAtlasRegions.DemoBaseUrl, "OAuthClientCredentials", "t-" + name,
            new ConnectorCredentials(ClientId: "demo-" + name, ClientSecret: "demo-secret-" + name), null);
        var poll = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));
        Assert.True(poll.Succeeded, poll.Message);
        return JsonNode.Parse(poll.Records[0].PayloadJson)!.AsObject();
    }

    private Task ProjectAsync(JsonObject reading)
    {
        reading["checkedAt"] = DateTime.UtcNow.AddSeconds(Random.Shared.Next(1, 1_000_000)).ToString("O");   // a new payload each time
        return _pipeline.UpsertAndProjectAsync(_db, _conn, null, SnowAtlasDatasets.TechnicalHealth, [new(_conn.TenantOrSiteKey!, reading.ToJsonString(), DateTimeOffset.UtcNow)]);
    }

    private async Task<List<(SharedAccountProduct Product, SharedAccountRenewal? Renewal)>> ProductsAsync()
    {
        var products = await _db.AccountProducts.Where(p => p.AccountId == _accountId).OrderBy(p => p.SourceRef).ToListAsync();
        var links = await _db.RenewalProducts.ToListAsync();
        var renewals = await _db.AccountRenewals.ToListAsync();
        return products.Select(p => (p, renewals.FirstOrDefault(r => links.Any(l => l.AccountProductId == p.Id && l.RenewalId == r.Id)))).ToList();
    }

    [Fact]
    public async Task Each_licence_is_one_product_with_a_renewal_and_a_second_read_does_not_duplicate()
    {
        var reading = await ReadAsync("contoso");
        Assert.Equal(2, reading["licences"]!.AsArray().Count);

        await ProjectAsync(reading);
        await ProjectAsync(reading);

        var rows = await ProductsAsync();
        Assert.Equal(["SA-CON-0001", "SA-CON-0002"], rows.Select(r => r.Product.SourceRef));
        Assert.All(rows, r => Assert.Equal(("SnowAtlas", r.Product.SourceRef, (DateTimeOffset?)null), (r.Product.Source, r.Product.OrderRef, r.Product.EndedAt)));
        var platform = rows[0].Renewal!;
        var today = LondonClock.Today();
        Assert.Equal((1500, false, today.AddDays(65), today.AddDays(-300)), (platform.LicenseCount, platform.IsExpired, platform.EndDate, platform.StartDate));
        Assert.Equal(2, await _db.AccountRenewals.CountAsync());
        Assert.All(rows, r => Assert.Equal("connector", r.Renewal!.Source));   // db/163: these never take on SAM Intelligence
        Assert.Equal(2, await _db.RenewalProducts.CountAsync());
        Assert.Equal(["Snow Atlas Platform", "Snow Atlas SaaS Management"], await _db.Products.OrderBy(p => p.ProductName).Select(p => p.ProductName).ToListAsync());
    }

    [Fact]
    public async Task A_renewed_licence_moves_its_end_date_and_a_vanished_one_is_marked_ended_not_deleted()
    {
        var reading = await ReadAsync("contoso");
        await ProjectAsync(reading);

        var licences = reading["licences"]!.AsArray();
        licences[0]!["end"] = DateTime.UtcNow.AddDays(430).ToString("yyyy-MM-dd");
        licences[0]!["quantity"] = 1600;
        licences.RemoveAt(1);
        await ProjectAsync(reading);

        var rows = await ProductsAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal((1600, LondonClock.Today().AddDays(430), false), (rows[0].Renewal!.LicenseCount, rows[0].Renewal!.EndDate, rows[0].Renewal!.IsExpired));
        Assert.Null(rows[0].Product.EndedAt);
        Assert.NotNull(rows[1].Product.EndedAt);
        Assert.Null(rows[1].Product.ArchivedAt);
        Assert.True(rows[1].Renewal!.IsExpired);

        // It comes back: live again, on the same row
        reading = await ReadAsync2(reading);
        await ProjectAsync(reading);
        rows = await ProductsAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Null(r.Product.EndedAt));
    }

    // The original reading again, with both licences
    private async Task<JsonObject> ReadAsync2(JsonObject reading)
    {
        var fresh = JsonNode.Parse(reading.ToJsonString())!.AsObject();
        var all = (await ProductsAsync()).Select(r => new JsonObject { ["ref"] = r.Product.SourceRef, ["product"] = "Snow Atlas Platform", ["quantity"] = 10, ["end"] = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd") });
        fresh["licences"] = new JsonArray(all.ToArray<JsonNode?>());
        return fresh;
    }

    [Fact]
    public async Task A_licence_past_its_end_is_expired_for_renewal_tracking()
    {
        await ProjectAsync(await ReadAsync("litware"));

        var row = Assert.Single(await ProductsAsync());
        Assert.True(row.Renewal!.IsExpired);
        Assert.Null(row.Product.EndedAt);   // still in Snow Atlas, just out of date
    }

    // Issue #548: one licence position per publisher per day, from the licences and the compliance summary
    [Fact]
    public async Task Each_read_saves_the_days_licence_position_per_publisher_once()
    {
        var reading = await ReadAsync("contoso");
        await ProjectAsync(reading);
        await ProjectAsync(reading);   // the same day again updates the row

        var row = Assert.Single(await _db.LicencePositions.ToListAsync());
        Assert.Equal((_accountId, "SnowAtlas", "Flexera", LondonClock.Today(), 2300, (int?)2090, (int?)50, (Guid?)_conn.Id),
            (row.AccountId, row.Source, row.Publisher, row.SnapshotDate, row.LicencesOwned, row.LicencesRequired, row.Shortfall, row.ConnectionId));
    }

    [Fact]
    public async Task Without_the_compliance_summary_only_what_is_owned_is_saved()
    {
        var reading = await ReadAsync("contoso");
        reading["errors"]!.AsObject()["compliance"] = "Not allowed.";
        await ProjectAsync(reading);

        var row = Assert.Single(await _db.LicencePositions.ToListAsync());
        Assert.Equal((2300, (int?)null, (int?)null), (row.LicencesOwned, row.LicencesRequired, row.Shortfall));
    }

    [Fact]
    public void A_surplus_on_one_product_never_hides_a_shortfall_on_another_and_ended_licences_are_not_owned()
    {
        var today = new DateOnly(2026, 12, 25);
        var licences = JsonNode.Parse("""
            [{"ref":"1","vendor":"Contoso Software","application":"a","quantity":100,"end":"2027-01-01"},
             {"ref":"2","vendor":"contoso software","application":"b","quantity":10},
             {"ref":"3","vendor":"Contoso Software","application":"c","quantity":500,"end":"2026-12-01"},
             {"ref":"4","quantity":5},
             {"vendor":"No Ref Ltd","quantity":9}]
            """)!.AsArray();
        var compliance = JsonNode.Parse("""
            [{"application":"a","purchased":100,"required":60},{"application":"b","purchased":10,"required":25},{"application":"c","purchased":500,"required":900},{"application":"z","required":null}]
            """)!.AsArray();

        Assert.Equal(
            [("Contoso Software", 110, (int?)85, (int?)15), (SnowAtlasAccountFill.UnknownPublisher, 5, null, null)],
            SnowAtlasAccountFill.Positions(licences, compliance, today));
        Assert.Equal([("Contoso Software", 110, (int?)null, (int?)null), (SnowAtlasAccountFill.UnknownPublisher, 5, null, null)],
            SnowAtlasAccountFill.Positions(licences, null, today));
    }

    [Fact]
    public async Task A_failed_licence_read_ends_nothing()
    {
        var reading = await ReadAsync("contoso");
        await ProjectAsync(reading);

        reading["licences"] = new JsonArray();
        reading["errors"]!.AsObject()["licences"] = "Not allowed: add this read permission to ORBIT's app registration.";
        await ProjectAsync(reading);

        Assert.All(await ProductsAsync(), r => Assert.Null(r.Product.EndedAt));
    }

    [Fact]
    public async Task Device_count_is_filled_from_active_devices_and_refreshed_while_it_came_from_Snow_Atlas()
    {
        var reading = await ReadAsync("contoso");
        await ProjectAsync(reading);

        var profile = await _db.AccountProfiles.SingleAsync(p => p.AccountId == _accountId);
        Assert.Equal(((int?)(int)reading["total"]!, "SnowAtlas"), (profile.DeviceCount, profile.DeviceCountSource));
        Assert.NotNull(profile.DeviceCountSetAt);

        reading["total"] = 1300;
        await ProjectAsync(reading);
        Assert.Equal(1300, (await _db.AccountProfiles.SingleAsync(p => p.AccountId == _accountId)).DeviceCount);
    }

    [Theory]
    [InlineData(950, true, 950)]     // typed by hand: kept
    [InlineData(0, true, 0)]         // a 0 typed by hand: kept
    [InlineData(0, false, 1240)]     // the 0 the database used to put in (never set): filled
    public async Task A_count_typed_by_hand_is_never_overwritten(int count, bool setByHand, int expected)
    {
        var reading = await ReadAsync("contoso");
        reading["total"] = 1240;
        _db.AccountProfiles.Add(new SamAccountProfile { AccountId = _accountId, DeviceCount = count, DeviceCountSetAt = setByHand ? DateTimeOffset.UtcNow.AddDays(-3) : null });
        await _db.SaveChangesAsync();

        await ProjectAsync(reading);

        Assert.Equal(expected, (await _db.AccountProfiles.SingleAsync(p => p.AccountId == _accountId)).DeviceCount);
    }

    private sealed class FixedDnsResolver(IPAddress ip) : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default) => Task.FromResult(new[] { ip });
    }
}
