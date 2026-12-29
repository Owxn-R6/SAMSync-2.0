using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SamSync.FlexeraCases;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #666: what the Flexera case job's own key opens, and what it doesn't.</summary>
public sealed class FlexeraJobEndpointsTests
{
    private const string InternalKey = "internal-key", JobKey = "job-key";

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string header, string key, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        req.Headers.Add(header, key);
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task TheJobKey_ReadsItsOwnSignInAndSendsCases_AndNothingElse()
    {
        using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage(HttpStatusCode.NotFound), InternalKey, jobKey: JobKey);
        var client = factory.CreateClient();
        Task<HttpResponseMessage> SignIn(string header = "X-Job-Key", string key = JobKey)
            => SendAsync(client, HttpMethod.Get, "/api/flexera-job/sign-in", header, key);

        Assert.Equal(HttpStatusCode.NoContent, (await SignIn()).StatusCode);

        var connection = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), PlatformType = "FlexeraCommunity", ConnectionName = "Cases", AuthMode = "None", IsEnabled = true, HasCredentials = true,
        };
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            db.PlatformConnections.Add(connection);
            db.ConnectionDatasets.Add(new SharedConnectionDataset
            {
                Id = Guid.NewGuid(), ConnectionId = connection.Id, DatasetKey = "cases", DisplayName = "Cases",
                TargetSchema = "shared", TargetTable = "cases", PollingIntervalMinutes = 30,
            });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>()
                .SaveAsync(connection.Id, null, new ConnectorCredentials(Username: "user@example.com", Password: "pass"), null);
        }

        var signIn = await (await SignIn()).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(("user@example.com", "pass"), ((string?)signIn!["username"], (string?)signIn["password"]));

        // Issue #735: the job's own client, with no connection id (production's settings), over both routes
        var (mine, error) = await EngineClient.GetSignInAsync(client, client.BaseAddress!, JobKey, null, default);
        Assert.Equal((connection.Id, (string?)null), (mine?.ConnectionId ?? Guid.Empty, error));
        var engine = new EngineClient(client, client.BaseAddress!, InternalKey, JobKey);
        var (settings, _) = JobSettings.FromEnvironment(n => n == "AUTO_ENGINE_URL" ? client.BaseAddress!.ToString() : null, mine);
        var (ok, detail) = await engine.SendAsync(settings! with { ConnectionId = null }, true, "Read 1 Flexera case(s).",
            [new FlexeraCase("00012345", null, "Subject", "Open", null, null, null, null, null, null, null, null, null, false, new Dictionary<string, string>())], default);
        Assert.True(ok, detail);

        // Neither key opens the other's routes
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(key: "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn("X-Internal-Key", InternalKey)).StatusCode);
        foreach (var url in new[] { "/api/connectors/ingest", "/api/connectors/outbound/process", "/api/connectors/poll-due" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(client, HttpMethod.Post, url, "X-Job-Key", JobKey, new { })).StatusCode);
        }

        // Whatever platform and dataset the job names, the engine saves Flexera cases
        var sent = await SendAsync(client, HttpMethod.Post, "/api/flexera-job/cases", "X-Job-Key", JobKey,
            new { platformType = "FlexeraDocs", datasetKey = "release_notes", succeeded = true, records = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Equal("cases", (string?)(await sent.Content.ReadFromJsonAsync<JsonObject>())!["datasetKey"]);
    }

    [Fact]
    public async Task WithNoJobKeySet_TheRoutesStayShut()
    {
        using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/flexera-job/sign-in")).StatusCode);
    }
}
