using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SnowAtlasHealth;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #561: the demo feed's readings have the real adapter's shape, it never writes to live, and ORBIT scores what it stores.</summary>
public sealed class DemoFeedTests
{
    private static readonly DateOnly Day = new(2026, 12, 25);

    private static OutboundUrlValidator Validator() => new(new FixedDnsResolver(IPAddress.Parse("93.184.216.34")), new ConfigurationBuilder().Build());

    private static async Task<JsonObject> ReadAsync(SnowAtlasHealthAdapter adapter, string tenant, string client)
    {
        var ctx = new ConnectorConnectionContext(Guid.NewGuid(), "SnowAtlas", SnowAtlasRegions.DemoBaseUrl, "OAuthClientCredentials", tenant,
            new ConnectorCredentials(ClientId: client, ClientSecret: MadeUpAtlas.KeyFor(client)));
        var result = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));
        Assert.True(result.Succeeded, result.Message);
        return (JsonObject)JsonNode.Parse(Assert.Single(result.Records).PayloadJson)!;
    }

    private static Task<JsonObject> DemoReadingAsync(Guid account, DateOnly day)
        => ReadAsync(new SnowAtlasHealthAdapter(Validator(), new SnowAtlasHealthOptions { SpacingMs = 0 }, DemoFeed.MadeUp([account], day)),
            DemoFeed.TenantId(account), "demo-" + account.ToString("N"));

    private static IEnumerable<string> Keys(JsonObject o, string list) => ((JsonArray)o[list]!).OfType<JsonObject>().SelectMany(x => x.Select(p => p.Key)).Distinct().Order();

    [Fact]
    public async Task A_demo_reading_has_the_same_shape_as_a_real_adapter_reading()
    {
        // The real adapter reading the made-up Snow Atlas's own fixture (scenarios.json), with licences, as a real tenant with them on would be read
        var real = await ReadAsync(new SnowAtlasHealthAdapter(Validator(), new SnowAtlasHealthOptions { SpacingMs = 0 }), "t-contoso", "demo-contoso");
        var demo = await DemoReadingAsync(Guid.Parse("6f1c2a52-0b6e-4d8a-9a3f-1d2e3f4a5b6c"), Day);

        Assert.Equal(real.Select(p => p.Key).Order(), demo.Select(p => p.Key).Order());
        foreach (var list in new[] { "extenders", "connectors", "licences", "steps" }) Assert.Equal(Keys(real, list), Keys(demo, list));
        Assert.Empty((JsonObject)demo["errors"]!);
        // What the pipeline and ORBIT read from it
        Assert.True(demo["total"]!.GetValue<int>() > 0);
        Assert.InRange(demo["reporting"]!.GetValue<int>(), 1, demo["total"]!.GetValue<int>());
        Assert.NotNull(demo["newestScan"]);
        Assert.NotEmpty((JsonObject)demo["agents"]!);
    }

    [Fact]
    public void Each_customer_is_its_own_and_the_same_each_day_with_a_small_change_from_day_to_day()
    {
        var a = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var b = Guid.Parse("99999999-8888-7777-6666-555555555555");
        string Json(Guid id, DateOnly day) => JsonSerializer.Serialize(DemoFeed.Tenant(id, day));
        int Devices(Guid id, DateOnly day) => (int)((Dictionary<string, object>)DemoFeed.Tenant(id, day))["devices"];

        Assert.Equal(Json(a, Day), Json(a, Day));
        Assert.NotEqual(Json(a, Day), Json(a, Day.AddDays(1)));
        Assert.NotEqual(Json(a, Day), Json(b, Day));
        Assert.InRange(Math.Abs(Devices(a, Day) - Devices(a, Day.AddDays(1))), 0, Devices(a, Day) * 0.03);
    }

    [Fact]
    public void The_demo_customers_are_a_mix_of_healthy_at_risk_and_critical()
    {
        var statuses = Enumerable.Range(0, 60).Select(i => new Guid(i, 0, 0, new byte[8]))
            .Select(id => (string)((Dictionary<string, object>)((List<object>)((Dictionary<string, object>)DemoFeed.Tenant(id, Day))["extenders"])[0])["status"])
            .ToHashSet();
        Assert.Equal(["Running", "Running with warning", "Stopped with error"], statuses.Order());
    }

    // Issue #548: made-up licence positions, read through the real adapter like a real tenant's
    [Fact]
    public async Task Demo_customers_get_licence_positions_and_some_drift_into_a_shortfall()
    {
        var demo = await DemoReadingAsync(Guid.Parse("6f1c2a52-0b6e-4d8a-9a3f-1d2e3f4a5b6c"), Day);
        var positions = SnowAtlasAccountFill.Positions(demo["licences"]!.AsArray(), demo["compliance"]!.AsArray(), Day);
        Assert.InRange(positions.Count, 3, 4);
        Assert.Contains(positions, p => p.Publisher == "Flexera");
        Assert.All(positions, p => Assert.True(p.Owned > 0 && p.Required is not null && p.Shortfall is not null));

        // Across demo customers: some short, some not, and a shortfall grows through the quarter
        static int Short(Guid id, DateOnly day) => ((List<Dictionary<string, object>>)((Dictionary<string, object>)DemoFeed.Tenant(id, day))["licences"])
            .Sum(l => Math.Max(0, (int)l["inUse"] - (int)l["quantity"]));
        var ids = Enumerable.Range(0, 60).Select(i => new Guid(i, 0, 0, new byte[8])).ToList();
        var start = DateOnly.FromDayNumber(Day.DayNumber - Day.DayNumber % 90);
        Assert.Contains(ids, id => Short(id, start.AddDays(85)) == 0);
        Assert.Contains(ids, id => Short(id, start.AddDays(85)) > Short(id, start.AddDays(5)) + 5);
    }

    [Theory]
    [InlineData("samsync_orbit_demo", "Host=pg;Database=samsync_orbit_demo", true)]
    [InlineData("samsync_orbit_dev", "Host=pg;Database=samsync_orbit_dev", false)]                  // the live database
    [InlineData("samsync_orbit_dev", "Host=pg;Database=samsync_orbit_demo", false)]                 // the setting says demo, the server says live
    [InlineData("samsync_orbit_demo", "Host=pg;Database=samsync_orbit_demo", false, "Host=pg;Database=samsync_orbit_demo")]   // live is called demo
    public void It_refuses_any_database_but_demo(string serverSays, string target, bool allowed, string live = "Host=pg;Database=samsync_orbit_dev")
        => Assert.Equal(allowed, DemoFeed.IsDemoTarget(serverSays, target, live));

    private static DemoFeed Feed(string demo, string live) => new(() => OrbitContextPostgresTests.Open(demo), live,
        new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance), Validator(), new LocalJobLock(), NullLogger<DemoFeed>.Instance);

    [Fact]
    public async Task It_writes_nothing_to_a_database_that_is_not_demo()
    {
        await OrbitContextPostgresTests.WithDatabaseAsync(async connection =>
        {
            await using (var db = OrbitContextPostgresTests.Open(connection))
            {
                db.Accounts.Add(new SharedAccount { Id = Guid.NewGuid(), Name = "Live Customer", IsActive = true });
                await db.SaveChangesAsync();
            }

            await Assert.ThrowsAsync<InvalidOperationException>(() => Feed(connection, "Host=elsewhere;Database=samsync_orbit_dev").RunDueAsync(DateTimeOffset.UtcNow, default));

            await using var check = OrbitContextPostgresTests.Open(connection);
            Assert.Equal(0, await check.PlatformConnections.CountAsync());
            Assert.Equal(0, await OrbitDbContext.On(check).PlatformChecks.CountAsync());
        });
    }

    // Issue #566: the first fixed generator marked every customer before saving its reading, so when the save failed
    // (a missing grant) they all looked read and weren't tried again for a day
    [Fact]
    public async Task A_reading_that_fails_to_save_leaves_the_customer_due()
    {
        await OrbitContextPostgresTests.WithDatabaseAsync(async connection =>
        {
            async Task Sql(string sql)
            {
                await using var conn = new NpgsqlConnection(connection);
                await conn.OpenAsync();
                await using var cmd = new NpgsqlCommand(sql, conn);
                await cmd.ExecuteNonQueryAsync();
            }
            await using (var db = OrbitContextPostgresTests.Open(connection))
            {
                db.Accounts.Add(new SharedAccount { Id = Guid.NewGuid(), Name = "Tailspin Demo", IsActive = true });
                await db.SaveChangesAsync();
            }
            var feed = Feed(connection, "Host=elsewhere;Database=samsync_orbit_dev");
            var now = DateTimeOffset.UtcNow;

            await Sql("ALTER TABLE orbit.platform_checks ADD CONSTRAINT no_checks CHECK (false)");
            await Assert.ThrowsAsync<DbUpdateException>(() => feed.RunDueAsync(now, default));
            await using (var check = OrbitContextPostgresTests.Open(connection))
            {
                Assert.DoesNotContain("demoFeed", (await check.PlatformConnections.SingleAsync()).MetadataJson);
                Assert.Equal(0, await check.ConnectorRecords.CountAsync());
            }

            await Sql("ALTER TABLE orbit.platform_checks DROP CONSTRAINT no_checks");
            Assert.Equal(1, await feed.RunDueAsync(now.AddMinutes(5), default));   // the next poll-due tries again
            Assert.Equal(0, await feed.RunDueAsync(now.AddMinutes(10), default));
        }, prefix: "samsync_orbit_demo");
    }

    // KEEP IN STEP: StoredReadings.Latest in orbit/src/Orbit.Web/StoredReadings.cs, the query ORBIT scores from
    private const string OrbitLatest = "SELECT DISTINCT ON (pc.account_id) pc.id::text, a.name, pc.checked_at, pc.detail_json::text, pc.account_id::text FROM orbit.platform_checks pc"
        + " JOIN shared.accounts a ON a.id = pc.account_id WHERE pc.source_platform = 'SnowAtlas' AND a.archived_at IS NULL"
        + " ORDER BY pc.account_id, pc.checked_at DESC";

    [Fact]
    public async Task Orbit_scores_the_readings_it_stores_for_demo_customers_once_a_day()
    {
        await OrbitContextPostgresTests.WithDatabaseAsync(async connection =>
        {
            var names = new[] { "Northwind Demo", "Fabrikam Demo", "Litware Demo" };
            await using (var db = OrbitContextPostgresTests.Open(connection))
            {
                foreach (var name in names) db.Accounts.Add(new SharedAccount { Id = Guid.NewGuid(), Name = name, IsActive = true });
                await db.SaveChangesAsync();
            }
            var feed = Feed(connection, "Host=elsewhere;Database=samsync_orbit_dev");
            var now = DateTimeOffset.UtcNow;

            Assert.Equal(3, await feed.RunDueAsync(now, default));
            Assert.Equal(0, await feed.RunDueAsync(now.AddHours(1), default));   // not due again until tomorrow
            // Issue #566: a reading made by an older generator is made again at once, not a day later
            await using (var db = OrbitContextPostgresTests.Open(connection))
            {
                var old = await db.PlatformConnections.FirstAsync(c => c.ConnectionName == DemoFeed.ConnectionName);
                old.MetadataJson = "{}";
                await db.SaveChangesAsync();
            }
            Assert.Equal(1, await feed.RunDueAsync(now.AddHours(2), default));
            Assert.Equal(0, await feed.RunDueAsync(now.AddHours(3), default));

            var readings = new Dictionary<string, Dictionary<string, object>>();
            await using (var conn = new NpgsqlConnection(connection))
            {
                await conn.OpenAsync();
                await using var cmd = new NpgsqlCommand(OrbitLatest, conn);
                await using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync()) readings[r.GetString(1)] = (Dictionary<string, object>)Json.Read(r.GetString(3));
            }
            Assert.Equal(names.Order(), readings.Keys.Order());

            var scored = new OrbitEngine(Path.Combine(AppContext.BaseDirectory, "engine")).ScoreStored(readings, DateTime.UtcNow);
            foreach (var name in names)
            {
                Assert.NotNull(scored[name]["score"]);
                Assert.InRange(Convert.ToDouble(scored[name]["score"], System.Globalization.CultureInfo.InvariantCulture), 0, 100);
            }

            // Stored like a real connection's reading: staged, and the day's device counts saved for ORBIT and Sync
            await using var check = OrbitContextPostgresTests.Open(connection);
            Assert.Equal(3, await check.ConnectorRecords.CountAsync(x => x.DatasetKey == SnowAtlasDatasets.TechnicalHealth));
            Assert.Equal(3, await OrbitDbContext.On(check).AccountMetricsDaily.CountAsync());
            // Issue #548: and each demo customer's licence position for the day
            Assert.Equal(3, await check.LicencePositions.Where(p => p.Publisher == "Flexera").Select(p => p.AccountId).Distinct().CountAsync());
        }, prefix: "samsync_orbit_demo");
    }

    private sealed class FixedDnsResolver(IPAddress ip) : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default) => Task.FromResult(new[] { ip });
    }
}
