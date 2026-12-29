using SamSyncOrbit.SharedData;
using System.Net;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SnowAtlasHealth;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #566: ORBIT's own scorer, run over the demo feed's readings, gives the healthy / at-risk / critical mix it's meant to.</summary>
public sealed class DemoFeedBandsTests
{
    // Shaped like the seeded demo accounts (11111111-1111-1111-1111-111111111101 and so on), whose first bytes are all alike, plus some that aren't
    private static IEnumerable<Guid> Accounts()
    {
        for (var d = 1; d <= 9; d++)
            for (var n = 101; n <= 112; n++)
                yield return Guid.Parse($"{new string((char)('0' + d), 8)}-{new string((char)('0' + d), 4)}-{new string((char)('0' + d), 4)}-{new string((char)('0' + d), 4)}-{new string((char)('0' + d), 9)}{n}");
        for (var i = 1; i <= 40; i++) yield return new Guid(i * 7919, (short)i, (short)(i * 3), new byte[8]);
    }

    [Fact]
    public async Task Orbit_scores_the_demo_customers_as_a_mix_of_green_amber_and_red()
    {
        var ids = Accounts().ToList();
        Assert.Equal(ids.Count, ids.Select(DemoFeed.Seed).Distinct().Count());   // the root cause: alike first bytes gave alike customers
        var day = LondonClock.Today();
        var adapter = new SnowAtlasHealthAdapter(new OutboundUrlValidator(new Dns(), new ConfigurationBuilder().Build()), new SnowAtlasHealthOptions { SpacingMs = 0 }, DemoFeed.MadeUp(ids, day));
        var readings = new Dictionary<string, Dictionary<string, object>>();
        foreach (var id in ids)
        {
            var client = "demo-" + id.ToString("N");
            var read = await adapter.PollDatasetAsync(new ConnectorConnectionContext(id, "SnowAtlas", SnowAtlasRegions.DemoBaseUrl, "OAuthClientCredentials", DemoFeed.TenantId(id),
                new ConnectorCredentials(ClientId: client, ClientSecret: MadeUpAtlas.KeyFor(client))), new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));
            Assert.True(read.Succeeded, read.Message);
            readings[id.ToString()] = (Dictionary<string, object>)Json.Read(Assert.Single(read.Records).PayloadJson);
        }

        // All scored together, as ORBIT does: which agent versions count as current is judged across every customer
        var scored = new OrbitEngine(Path.Combine(AppContext.BaseDirectory, "engine")).ScoreStored(readings, DateTime.UtcNow);
        Assert.Equal(ids.Count, scored.Count);
        var bands = scored.Values.GroupBy(h => (string)h["band"]).ToDictionary(g => g.Key, g => g.Count() * 100.0 / ids.Count);
        var seen = string.Join(", ", bands.Select(b => $"{b.Key} {b.Value:0}%"));
        Assert.True(bands.GetValueOrDefault("green") is >= 35 and <= 65, seen);   // meant to be 50%
        Assert.True(bands.GetValueOrDefault("amber") is >= 15 and <= 45, seen);   // 30%
        Assert.True(bands.GetValueOrDefault("red") is >= 8 and <= 35, seen);      // 20%
    }

    private sealed class Dns : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
    }
}
