using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// The account screen's Snow Atlas section shows the latest reading the automation engine stored, copied as it is.
/// Nothing is scored here, and whatever a reading holds is bounded before it reaches the page.
/// </summary>
public sealed class SnowAtlasSummaryTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Reading = """
        {"id":"t-1","name":"Contoso","platform":"Snow Atlas","checkedAt":"2026-12-16T07:00:00Z","errors":{},
         "total":1000,"reportingDays":14,"seen":{"7":800,"14":905,"30":950},"reporting":905,"old90":38,"newestScan":"2026-12-16T06:58:00Z",
         "agents":{"7.3":600,"6.14":95,"unix 7.0":5},"agentsChecked":700,
         "extenders":[{"name":"London DC","disabled":false,"status":"Healthy","release":"2.4.1","lastHeartbeat":"2026-12-16T06:50:00Z","state":"amber"},{"name":"Old reading","status":"Running","state":"purple"}],
         "latestExtender":"2.5.0",
         "connectors":[{"name":"Microsoft 365","type":"Microsoft365","kind":"SaaS / cloud","settings":"Verified","sync":"Succeeded","lastSync":"2026-12-16T05:00:00Z","message":null,"archived":false}]}
        """;

    private static HttpClient Client(WebApplicationFactory<Program> f, string role)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static SharedPlatformConnection Conn(bool enabled = true, string metadata = """{"targetPct":90,"reportingDays":14}""") => new()
    {
        Id = Guid.NewGuid(), PlatformType = "SnowAtlas", ConnectionName = "Contoso Snow Atlas", IsEnabled = enabled,
        LastTestedAt = DateTimeOffset.Parse("2026-12-16T07:05:00Z"), LastTestStatus = "Succeeded", MetadataJson = metadata,
        ClientIdDisplay = "client-id-should-not-leak", SecretHint = "should-not-leak", BaseUrl = "https://uksouth.snowsoftware.io",
    };

    private static OrbitPlatformCheck Check(Guid connectionId, string detail = Reading, DateTimeOffset? at = null) => new()
    {
        Id = Guid.NewGuid(), ConnectionId = connectionId, SourcePlatform = "SnowAtlas", Status = "Unknown",
        CheckedAt = at ?? DateTimeOffset.Parse("2026-12-16T07:00:00Z"), DetailJson = detail,
    };

    private static (WebApplicationFactory<Program> App, InMemoryStore Store, string Id) Isolated(WebApplicationFactory<Program> factory)
    {
        var app = factory.WithWebHostBuilder(_ => { });
        var store = app.Services.GetRequiredService<InMemoryStore>();
        return (app, store, store.Accounts[0].Id);
    }

    [Fact]
    public async Task Shows_the_latest_reading_as_snow_atlas_gave_it()
    {
        var (app, store, id) = Isolated(factory);
        await using var _ = app;
        var conn = Conn();
        store.SnowAtlas = new() { [id] = ([conn], [Check(conn.Id, """{"total":5,"reporting":1}""", DateTimeOffset.Parse("2026-12-15T07:00:00Z")), Check(conn.Id)]) };

        var got = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/snow-atlas"))!;

        Assert.Equal("ok", (string?)got["status"]);
        Assert.Equal("Contoso Snow Atlas", (string?)got["connection"]!["name"]);
        Assert.Equal("Succeeded", (string?)got["connection"]!["lastTestStatus"]);
        var r = got["reading"]!;
        Assert.Equal(1000, (int?)r["total"]);
        Assert.Equal(905, (int?)r["reporting"]);
        Assert.Equal(14, (int?)r["reportingDays"]);
        Assert.Equal(90.5m, (decimal?)r["reportingPct"]);
        Assert.Equal(90, (int?)r["targetPct"]);
        Assert.Equal(38, (int?)r["old90"]);
        Assert.Equal("7.3", (string?)r["agents"]![0]!["version"]);
        Assert.Equal("London DC", (string?)r["extenders"]![0]!["name"]);
        // The connector's RAG is passed on as it is; anything that isn't green, amber or red is dropped, never guessed
        Assert.Equal("amber", (string?)r["extenders"]![0]!["state"]);
        Assert.Null((string?)r["extenders"]![1]!["state"]);
        Assert.Equal("2.5.0", (string?)r["latestExtender"]);
        Assert.Equal("Succeeded", (string?)r["connectors"]![0]!["sync"]);
        Assert.Empty(r["problems"]!.AsArray());
        // Nothing is scored here, and the connection's sign-in details never reach the page
        Assert.Null(got["score"]);
        Assert.Null(r["score"]);
        var text = got.ToJsonString();
        Assert.DoesNotContain("should-not-leak", text);
        Assert.DoesNotContain("snowsoftware.io", text);
    }

    // Issue #548: each publisher's licence position, oldest day first, the biggest shortfall first
    [Fact]
    public async Task Shows_each_publishers_licence_position_trend()
    {
        var (app, store, id) = Isolated(factory);
        await using var _ = app;
        var conn = Conn();
        store.SnowAtlas = new() { [id] = ([conn], [Check(conn.Id)]) };
        SharedLicencePosition P(string publisher, string day, int owned, int? required, int? shortfall) => new()
        {
            AccountId = Guid.Empty, Source = "SnowAtlas", Publisher = publisher, SnapshotDate = DateOnly.Parse(day), LicencesOwned = owned, LicencesRequired = required, Shortfall = shortfall,
        };
        store.LicencePositions[id] = [P("Litware", "2026-12-15", 50, null, null), P("Contoso Software", "2026-12-15", 100, 130, 30), P("Contoso Software", "2026-11-15", 100, 90, 0)];

        var got = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/snow-atlas"))!;

        var trends = got["licencePositions"]!.AsArray();
        Assert.Equal(["Contoso Software", "Litware"], trends.Select(t => (string?)t!["publisher"]));
        var points = trends[0]!["points"]!.AsArray();
        Assert.Equal(["2026-11-15", "2026-12-15"], points.Select(x => (string?)x!["date"]));
        Assert.Equal((100, 130, 30), ((int)points[1]!["owned"]!, (int)points[1]!["required"]!, (int)points[1]!["shortfall"]!));
        Assert.Null(trends[1]!["points"]![0]!["required"]);
    }

    [Fact]
    public async Task An_account_without_a_connection_or_reading_says_so()
    {
        var (app, store, id) = Isolated(factory);
        await using var _ = app;
        var client = Client(app, "Consultant");

        Assert.Equal("no-connection", (string?)(await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/snow-atlas"))!["status"]);

        store.SnowAtlas = new() { [id] = ([Conn()], []) };
        var got = (await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/snow-atlas"))!;
        Assert.Equal("no-reading", (string?)got["status"]);
        Assert.Null(got["reading"]);

        store.SnowAtlas = null;
        Assert.Equal("unavailable", (string?)(await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/snow-atlas"))!["status"]);
    }

    [Fact]
    public async Task An_unknown_account_is_not_found()
    {
        var (app, _, _) = Isolated(factory);
        await using var __ = app;
        var res = await Client(app, "Admin").GetAsync("/api/accounts/no-such-account/snow-atlas");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public void Needs_the_accounts_read_policy()
    {
        var method = typeof(AccountsController).GetMethod(nameof(AccountsController.GetSnowAtlas))!;
        Assert.Equal(AuthorizationPolicies.AccountsRead, method.GetCustomAttribute<AuthorizeAttribute>()!.Policy);
    }

    [Fact]
    public void An_enabled_connection_wins_and_the_reading_s_own_connection_wins_over_that()
    {
        var off = Conn(enabled: false);
        var on = Conn();
        Assert.Same(on.ConnectionName, SnowAtlasReader.Build([off, on], null).Connection!.Name);
        Assert.False(SnowAtlasReader.Build([off, on], Check(off.Id)).Connection!.Enabled);
        Assert.Equal("no-connection", SnowAtlasReader.Build([new SharedPlatformConnection { PlatformType = "ServiceNow" }], null).Status);
    }

    // Adversarial: a reading is whatever the far end sent, so nothing in it is trusted
    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"total":-5,"reporting":"lots","old90":1.5,"reportingDays":9999}""")]
    [InlineData("""{"total":10,"reporting":50}""")]
    [InlineData("""{"agents":[1,2],"extenders":{"a":1},"connectors":"x","errors":[]}""")]
    public void A_broken_or_hostile_reading_gives_empty_figures_not_an_error(string detail)
    {
        var r = SnowAtlasReader.Map(Check(Guid.NewGuid(), detail), null);
        Assert.Null(r.ReportingPct);
        Assert.Null(r.ReportingDays);
        Assert.Null(r.Old90);
        Assert.Empty(r.Agents);
        Assert.Empty(r.Extenders);
        Assert.Empty(r.Connectors);
    }

    [Fact]
    public void Long_text_and_long_lists_are_cut()
    {
        var many = new JsonArray(Enumerable.Range(0, 500).Select(i => (JsonNode?)new JsonObject { ["name"] = new string('x', 5000) + i, ["status"] = "<script>alert(1)</script>" }).ToArray());
        var detail = new JsonObject { ["extenders"] = many, ["connectors"] = many.DeepClone(), ["latestExtender"] = new string('9', 100) }.ToJsonString();
        var r = SnowAtlasReader.Map(Check(Guid.NewGuid(), detail), null);
        Assert.Equal(50, r.Extenders.Count);
        Assert.Equal(50, r.Connectors.Count);
        Assert.All(r.Extenders, x => Assert.True(x.Name.Length <= 120));
        Assert.True(r.LatestExtender!.Length <= 20);
    }

    [Theory]
    [InlineData("{}", null)]
    [InlineData("""{"targetPct":0}""", null)]
    [InlineData("""{"targetPct":101}""", null)]
    [InlineData("""{"targetPct":"90"}""", null)]
    [InlineData("broken", null)]
    [InlineData("""{"targetPct":85}""", 85)]
    public void The_target_comes_from_the_connection_when_it_makes_sense(string metadata, int? expected)
        => Assert.Equal(expected, SnowAtlasReader.TargetOf(Conn(metadata: metadata)));
}
