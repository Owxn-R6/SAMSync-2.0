using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class SnowSlmSummaryTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Reading = """
        {"customerId":"10","customerName":"Alpha SLM","platform":"Snow License Manager","checkedAt":"2026-12-26T07:00:00Z","errors":{},
         "total":500,"inactive":12,"quarantined":4,"reportingDays":7,"seen":{"7":425,"14":460,"30":480},"reporting":425,"old90":19,"newestScan":"2026-12-26T06:55:00Z",
         "agents":{"7.3":380,"7.2":40},"agentsChecked":420,"agentsSampled":false,"usersCount":1200,"applicationsCount":350,"licencesCount":95}
        """;

    private static HttpClient Client(WebApplicationFactory<Program> f, string role)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static (WebApplicationFactory<Program> App, InMemoryStore Store, string Id) Isolated(WebApplicationFactory<Program> factory)
    {
        var app = factory.WithWebHostBuilder(_ => { });
        var store = app.Services.GetRequiredService<InMemoryStore>();
        return (app, store, store.Accounts[0].Id);
    }

    [Fact]
    public async Task Shows_the_latest_slm_reading_without_scoring_or_leaking_secrets()
    {
        var (app, store, id) = Isolated(factory);
        await using var _ = app;
        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            PlatformType = "SnowSLM",
            ConnectionName = "Alpha SPE",
            IsEnabled = true,
            IsSpeShared = true,
            LastTestedAt = DateTimeOffset.Parse("2026-12-26T07:05:00Z"),
            LastTestStatus = "Succeeded",
            MetadataJson = """{"targetPct":85,"reportingDays":7}""",
            SecretHint = "must-not-leak",
        };
        store.SnowSlm = new()
        {
            [id] = ([conn], [new OrbitPlatformCheck { Id = Guid.NewGuid(), ConnectionId = conn.Id, SourcePlatform = "SnowSLM", Status = "Unknown", CheckedAt = DateTimeOffset.Parse("2026-12-26T07:00:00Z"), DetailJson = Reading }])
        };

        var got = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/snow-slm"))!;
        Assert.Equal("ok", (string?)got["status"]);
        Assert.Equal("Alpha SPE", (string?)got["connection"]!["name"]);
        var r = got["reading"]!;
        Assert.Equal("10", (string?)r["customerId"]);
        Assert.Equal(500, (int?)r["total"]);
        Assert.Equal(4, (int?)r["quarantined"]);
        Assert.Equal(85m, (decimal?)r["reportingPct"]);
        Assert.Equal(85, (int?)r["targetPct"]);
        Assert.Equal(1200, (int?)r["usersCount"]);
        Assert.Equal(350, (int?)r["applicationsCount"]);
        Assert.Equal(95, (int?)r["licencesCount"]);
        Assert.Null(got["score"]);
        Assert.DoesNotContain("must-not-leak", got.ToJsonString());
    }

    [Fact]
    public async Task Handles_no_connection_no_reading_and_missing_account()
    {
        var (app, store, id) = Isolated(factory);
        await using var _ = app;
        var client = Client(app, "Support");

        var none = (await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/snow-slm"))!;
        Assert.Equal("no-connection", (string?)none["status"]);

        store.SnowSlm = new()
        {
            [id] = ([new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "SnowSLM", ConnectionName = "Demo SLM", IsEnabled = true }], [])
        };
        var waiting = (await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/snow-slm"))!;
        Assert.Equal("no-reading", (string?)waiting["status"]);
        Assert.Equal("Demo SLM", (string?)waiting["connection"]!["name"]);

        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.GetAsync("/api/accounts/no-such-account/snow-slm")).StatusCode);
    }
}
