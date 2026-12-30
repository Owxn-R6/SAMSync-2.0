using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Admin.Api.Controllers;
using Admin.Api.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #421: the all-customers data set list and "Poll all now".</summary>
public sealed class ConnectionDatasetsPollAllTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Demo_store_lists_all_polls_enabled_ones_skips_the_rest_and_audits()
    {
        var client = factory.CreateBrowserClient();
        var conn = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = "ServiceNow",
            displayName = $"ServiceNow {Guid.NewGuid():N}",
            baseUrl = "https://example.service-now.com",
            authMode = "OAuthClientCredentials",
        });
        var connId = (string)(await conn.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        var on = await AddDataset(client, connId, "accounts", true);
        var off = await AddDataset(client, connId, "contacts", false);

        var all = await client.GetFromJsonAsync<JsonObject>("/api/connections/datasets");
        var listed = all!["datasets"]!.AsArray().Select(d => (string?)d!["id"]).ToList();
        Assert.Contains(on, listed);
        Assert.Contains(off, listed);

        var res = await client.PostAsJsonAsync("/api/connections/datasets/poll-all", new { datasetIds = new[] { on, off, Guid.NewGuid().ToString() } });
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        var started = (await res.Content.ReadFromJsonAsync<JsonObject>())!["run"]!;
        // The demo store's polls are instant, and the run is there to read back after leaving the page
        var body = (await client.GetFromJsonAsync<JsonObject>("/api/connections/datasets/poll-all"))!["run"]!;
        Assert.Equal((string?)started["id"], (string?)body["id"]);
        Assert.Equal("finished", (string?)body["status"]);
        Assert.Equal((3, 3, 1, 2), ((int)body["requested"]!, (int)body["done"]!, (int)body["succeeded"]!, (int)body["skipped"]!));
        Assert.Equal("Skipped: switched off.", (string?)body["results"]![1]!["message"]);

        var audit = await client.GetFromJsonAsync<JsonObject>("/api/audit?sourceApp=admin&action=ConnectionDatasetsPollAll&limit=50");
        Assert.Contains(audit!["items"]!.AsArray(), a => ((string?)a!["diffJson"] ?? a.ToJsonString()).Contains(on));
    }

    [Fact]
    public async Task Refuses_empty_too_many_and_non_admins()
    {
        var client = factory.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/connections/datasets/poll-all", new { datasetIds = Array.Empty<Guid>() })).StatusCode);
        var tooMany = Enumerable.Range(0, ConnectionDatasetsController.MaxPollAll + 1).Select(_ => Guid.NewGuid()).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/connections/datasets/poll-all", new { datasetIds = tooMany })).StatusCode);

        var consultant = factory.CreateBrowserClient();
        consultant.DefaultRequestHeaders.Add("X-Demo-Role", "Consultant");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await consultant.PostAsJsonAsync("/api/connections/datasets/poll-all", new { datasetIds = new[] { Guid.NewGuid() } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/connections/datasets")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/connections/datasets/poll-all")).StatusCode);
    }

    [Fact]
    public async Task Engine_polls_one_at_a_time_and_leaves_a_rate_limited_connection_alone()
    {
        var calls = new List<string>();
        var (app, client, ids) = await Seeded(req =>
        {
            calls.Add(req.RequestUri!.AbsolutePath);
            var limited = req.RequestUri.AbsolutePath.Contains(SeedIds.A1.ToString());
            return Json($$"""{"succeeded":{{(limited ? "false" : "true")}},"status":"{{(limited ? "RateLimited" : "Succeeded")}}","polledCount":4,"message":"ok","rateLimited":{{(limited ? "true" : "false")}},"circuitState":"Closed"}""");
        });

        var body = await PollAll(app, client, ids);
        // a1 hit the limit, so a2 (same connection) was never asked for; b1 still was; the switched-off one never
        Assert.Equal([$"/api/connectors/datasets/{SeedIds.A1}/poll", $"/api/connectors/datasets/{SeedIds.B1}/poll"], calls);
        Assert.Equal("Skipped: this connection reached its rate limit.", (string?)body["results"]![1]!["message"]);
        Assert.Equal((1, 1, 2), ((int)body["succeeded"]!, (int)body["failed"]!, (int)body["skipped"]!));
        Assert.Equal("finished", (string?)body["status"]);
        Assert.Equal(4, (int)body["results"]![2]!["polledCount"]!);
    }

    [Fact]
    public async Task Only_one_run_at_a_time_and_nothing_is_polled_in_the_request()
    {
        var calls = 0;
        var (_, client, ids) = await Seeded(_ => { calls++; return Json("""{"succeeded":true,"status":"Succeeded","polledCount":1}"""); });

        var first = await client.PostAsJsonAsync("/api/connections/datasets/poll-all", new { datasetIds = ids });
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        var run = (await first.Content.ReadFromJsonAsync<JsonObject>())!["run"]!;
        Assert.Equal(("queued", 0), ((string?)run["status"], (int)run["done"]!));

        var second = await client.PostAsJsonAsync("/api/connections/datasets/poll-all", new { datasetIds = ids.Take(1).ToArray() });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var again = (await second.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.True((bool)again["alreadyRunning"]!);
        Assert.Equal((string?)run["id"], (string?)again["run"]!["id"]);
        Assert.Equal(4, (int)again["run"]!["requested"]!);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Engine_unreachable_stops_after_the_first_try()
    {
        var calls = 0;
        var (app, client, ids) = await Seeded(_ =>
        {
            calls++;
            throw new HttpRequestException("connection refused");
        });

        var body = await PollAll(app, client, ids);
        Assert.Equal(1, calls);
        Assert.Equal((0, 1, 3), ((int)body["succeeded"]!, (int)body["failed"]!, (int)body["skipped"]!));
    }

    // Issue #467: a job-fed data set (Flexera Community cases) is skipped, not counted as failed
    [Fact]
    public void Job_fed_data_sets_are_skipped_with_the_reason()
    {
        Assert.Equal("Skipped: sent in by its own scheduled job, not read by the poller.",
            DatasetPollRunWorker.SkipReason(true, true, "Closed", "FlexeraCommunity"));
        Assert.Null(DatasetPollRunWorker.SkipReason(true, true, "Closed", "ServiceNow"));
    }

    private static class SeedIds
    {
        public static readonly Guid A1 = Guid.NewGuid(), A2 = Guid.NewGuid(), B1 = Guid.NewGuid(), Off = Guid.NewGuid();
    }

    private async Task<(WebApplicationFactory<Program> App, HttpClient Client, Guid[] Ids)> Seeded(Func<HttpRequestMessage, HttpResponseMessage> engine)
    {
        var dbName = $"pollall-{Guid.NewGuid():N}";
        var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("AUTO_ENGINE_URL", "http://engine.test");
            b.ConfigureServices(s =>
            {
                s.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(dbName));
                s.AddHttpClient(AdminAutoEngineClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeEngine(engine));
            });
        });
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            Guid a = Guid.NewGuid(), b = Guid.NewGuid();
            db.PlatformConnections.AddRange(Conn(a), Conn(b));
            db.ConnectionDatasets.AddRange(
                Ds(SeedIds.A1, a, "accounts"), Ds(SeedIds.A2, a, "contacts"), Ds(SeedIds.B1, b, "accounts"), Ds(SeedIds.Off, b, "contacts", enabled: false));
            await db.SaveChangesAsync();
        }
        return (app.Unlocked(), app.CreateBrowserClient(), [SeedIds.A1, SeedIds.A2, SeedIds.B1, SeedIds.Off]);
    }

    private static SharedPlatformConnection Conn(Guid id) => new()
    {
        Id = id, PlatformType = "ServiceNow", ConnectionName = $"sn-{id:N}", BaseUrl = "https://example.service-now.com",
        AuthMode = "OAuthClientCredentials", IsEnabled = true, CircuitState = "Closed",
    };

    private static SharedConnectionDataset Ds(Guid id, Guid conn, string key, bool enabled = true) => new()
    {
        Id = id, ConnectionId = conn, DatasetKey = key, DisplayName = key, TargetSchema = "shared", TargetTable = key, IsEnabled = enabled,
    };

    /// <summary>Starts a run, does it as the background worker would, then reads its progress back.</summary>
    private static async Task<JsonObject> PollAll(WebApplicationFactory<Program> app, HttpClient client, Guid[] ids)
    {
        var res = await client.PostAsJsonAsync("/api/connections/datasets/poll-all", new { datasetIds = ids });
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        var runId = Guid.Parse((string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["run"]!["id"]!);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            (await db.DatasetPollRuns.FirstAsync(r => r.Id == runId)).Status = "running";
            await db.SaveChangesAsync();
            await DatasetPollRunWorker.ProcessAsync(db, scope.ServiceProvider.GetRequiredService<AdminAutoEngineClient>(), runId, default);
        }
        return (await client.GetFromJsonAsync<JsonObject>("/api/connections/datasets/poll-all"))!["run"]!.AsObject();
    }

    private static async Task<string> AddDataset(HttpClient client, string connId, string key, bool enabled)
    {
        var res = await client.PostAsJsonAsync($"/api/connections/{connId}/datasets", new { datasetKey = key, isEnabled = enabled });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeEngine(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(respond(request));
    }
}
