using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
/// ORBIT's Snow Atlas features in the connector platform: the step-by-step test, the reading, the score,
/// and where it's saved. Uses ORBIT's made-up Snow Atlas (orbit/demo/fake-atlas/scenarios.json), so no network.
/// </summary>
public sealed class SnowAtlasHealthTests
{
    private const string Demo = SnowAtlasRegions.DemoBaseUrl;

    private static OutboundUrlValidator Validator(string ip = "93.184.216.34")
        => new(new FixedDnsResolver(IPAddress.Parse(ip)), new ConfigurationBuilder().Build());

    private static SnowAtlasHealthAdapter Adapter(bool allowReal = false, Func<Uri, Uri, CancellationToken, Task<HttpMessageHandler>>? network = null, string ip = "93.184.216.34")
        => new(Validator(ip), new SnowAtlasHealthOptions { AllowRealTenants = allowReal, SpacingMs = 0 }, network);

    private static ConnectorConnectionContext Ctx(string tenant, string client, string secret, string baseUrl = Demo, string? metadata = null)
        => new(Guid.NewGuid(), "SnowAtlas", baseUrl, "OAuthClientCredentials", tenant, new ConnectorCredentials(ClientId: client, ClientSecret: secret), metadata);

    private static ConnectorConnectionContext DemoCtx(string name, string? metadata = null)
        => Ctx("t-" + name, "demo-" + name, "demo-secret-" + name, Demo, metadata);

    [Fact]
    public async Task Test_ChecksEveryPermissionStep_LikeOrbit()
    {
        var result = await Adapter().TestConnectionAsync(DemoCtx("contoso"));

        Assert.True(result.Succeeded, result.Message);
        Assert.NotNull(result.Steps);
        // KEEP IN STEP: CONN_STEPS in ORBIT's snow-atlas-connection.js and the admin console's snowAtlas.ts
        Assert.Equal(["Sign in", "Devices and scans", "Extender names", "Extenders", "SaaS and cloud connectors", "Container connectors"], result.Steps!.Select(s => s.Name));
        Assert.Equal("ok", result.Steps[0].State);
        Assert.Contains(result.Steps, s => s.Permission == "sam.computer.r" && s.Required);
    }

    [Fact]
    public async Task Test_MissingPermission_ConnectsButSaysWhichPermission()
    {
        var result = await Adapter().TestConnectionAsync(DemoCtx("penrose"));

        Assert.True(result.Succeeded);   // only optional parts are missing
        var bad = Assert.Single(result.Steps!, s => s.State == "bad");
        Assert.Equal("saas.connectors.r", bad.Permission);
        Assert.Contains("something is missing", result.Message);
    }

    [Fact]
    public async Task Test_WrongSecret_FailsAtSignIn_WithoutEchoingTheSecret()
    {
        var result = await Adapter().TestConnectionAsync(Ctx("t-contoso", "demo-contoso", "wrong-secret-12345"));

        Assert.False(result.Succeeded);
        var step = Assert.Single(result.Steps!);
        Assert.Equal("Sign in", step.Name);
        Assert.Equal("Client ID or secret not accepted.", step.Text);
        Assert.DoesNotContain("wrong-secret-12345", result.Message);
        Assert.DoesNotContain("wrong-secret-12345", JsonSerializer.Serialize(result.Steps));
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("https://uksouth.snowsoftware.io.evil.example")]
    [InlineData("https://169.254.169.254")]
    [InlineData("http://uksouth.snowsoftware.io")]
    public async Task AdversarialAddresses_AreRefusedBeforeAnyCall(string baseUrl)
    {
        var calls = 0;
        var adapter = Adapter(allowReal: true, network: (_, _, _) => { calls++; return Task.FromResult<HttpMessageHandler>(new MadeUpForAnyHost()); });

        var test = await adapter.TestConnectionAsync(Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", baseUrl));
        var poll = await adapter.PollDatasetAsync(Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", baseUrl), new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));

        Assert.False(test.Succeeded);
        Assert.True(test.BlockedBySsrf);
        Assert.False(poll.Succeeded);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task RealRegion_IsRefusedUntilSwitchedOn_ThenGoesOnlyThroughTheValidator()
    {
        var real = Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", "https://uksouth.snowsoftware.io");
        var calls = new List<string>();
        Func<Uri, Uri, CancellationToken, Task<HttpMessageHandler>> network = (atlas, flexera, _) =>
        {
            calls.Add(atlas.Host);
            calls.Add(flexera.Host);
            return Task.FromResult<HttpMessageHandler>(new MadeUpForAnyHost());
        };

        var off = await Adapter(allowReal: false, network).TestConnectionAsync(real);
        Assert.False(off.Succeeded);
        Assert.Contains("security sign-off", off.Message);
        Assert.Empty(calls);

        var on = await Adapter(allowReal: true, network).TestConnectionAsync(real);
        Assert.True(on.Succeeded, on.Message);
        Assert.Equal(["uksouth.snowsoftware.io", "sasnowproducts.blob.core.windows.net"], calls);

        // A region whose name resolves to a private address is blocked, and the key is never sent
        calls.Clear();
        var rebind = await Adapter(allowReal: true, network, ip: "10.0.0.5").TestConnectionAsync(real);
        Assert.False(rebind.Succeeded);
        Assert.True(rebind.BlockedBySsrf);
        Assert.Empty(calls);
    }

    [Theory]
    [InlineData("", "demo-contoso", "s", "Fill in the tenant ID.")]
    [InlineData("../t-contoso", "demo-contoso", "s", "That tenant ID has characters it shouldn't.")]
    [InlineData("t-contoso", "", "s", "client ID and client secret")]
    [InlineData("t-contoso", "demo-contoso", "", "client ID and client secret")]
    public async Task MissingOrOddDetails_AreRefused(string tenant, string client, string secret, string expected)
    {
        var result = await Adapter().TestConnectionAsync(Ctx(tenant, client, secret));
        Assert.False(result.Succeeded);
        Assert.Contains(expected, result.Message);
    }

    [Fact]
    public async Task Poll_ReadsOneSnapshot_AndRefusesTheOldFictionalDatasets()
    {
        var adapter = Adapter();
        var poll = await adapter.PollDatasetAsync(DemoCtx("contoso", """{"reportingDays":14}"""), new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));

        Assert.True(poll.Succeeded, poll.Message);
        var record = Assert.Single(poll.Records);
        Assert.Equal("t-contoso", record.ExternalId);
        var snap = JsonNode.Parse(record.PayloadJson)!.AsObject();
        Assert.InRange((int)snap["total"]!, 1240, 1278);   // 1,240 devices in the scenario, plus any of its 38 long-unseen ones still marked active
        Assert.Equal(38, (int)snap["old90"]!);
        Assert.Equal(14, (int)snap["reportingDays"]!);
        Assert.NotNull(snap["seen"]!["14"]);
        Assert.Equal(6, snap["steps"]!.AsArray().Count);
        // Counts and versions only: no device names leave the customer's tenant
        Assert.DoesNotContain("computerName", record.PayloadJson, StringComparison.OrdinalIgnoreCase);

        foreach (var old in new[] { "tenants", "devices_summary", "users" })
        {
            var refused = await adapter.PollDatasetAsync(DemoCtx("contoso"), new ConnectorPollRequest(old));
            Assert.False(refused.Succeeded);
            Assert.Contains(SnowAtlasDatasets.TechnicalHealth, refused.Message);
        }

        Assert.False((await adapter.PushOutboundAsync(DemoCtx("contoso"), new(Guid.NewGuid(), "shared.cases", Guid.NewGuid(), "Create", null, "{}"))).Succeeded);
    }

    [Fact]
    public async Task Pipeline_ScoresTheReading_SavesCheckMetricTrendAndSignals_ThenResolvesFixedOnes()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"atlas-{Guid.NewGuid():N}").Options);
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Ltd", IsActive = true });
        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), AccountId = accountId, PlatformType = "SnowAtlas", ConnectionName = "Contoso Snow Atlas",
            BaseUrl = Demo, TenantOrSiteKey = "t-contoso", AuthMode = "OAuthClientCredentials", MetadataJson = """{"targetPct":60}"""
        };
        db.PlatformConnections.Add(conn);
        // A score from 6 days ago, for the trend
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        db.OrbitAccountMetricsDaily.Add(new OrbitAccountMetricDaily { Id = Guid.NewGuid(), AccountId = accountId, MetricDate = today.AddDays(-6), SourcePlatform = "SnowAtlas", TechHealthScore = 40 });
        await db.SaveChangesAsync();

        var poll = await Adapter().PollDatasetAsync(DemoCtx("contoso"), new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));
        var summary = await pipeline.UpsertAndProjectAsync(db, conn, null, SnowAtlasDatasets.TechnicalHealth, poll.Records);
        Assert.Equal(1, summary.CanonicalProjectedCount);

        var check = await db.OrbitPlatformChecks.SingleAsync();
        Assert.Equal(conn.Id, check.ConnectionId);
        Assert.Equal(accountId, check.AccountId);
        var health = JsonNode.Parse(check.SummaryJson)!.AsObject();
        var score = (int)health["score"]!;
        Assert.Equal(60, (int)health["target"]!);   // the connection's own target
        Assert.Equal(score - 40, (int)health["trend"]!);
        Assert.Equal(5, health["parts"]!.AsArray().Count);
        Assert.Equal(health["band"]!.GetValue<string>() switch { "green" => "Healthy", "amber" => "Warning", "red" => "Critical", _ => "Unknown" }, check.Status);

        // The same score ORBIT's own code gives for the same reading, target and fleet
        var snapshot = (Dictionary<string, object>)Json.Read(poll.Records[0].PayloadJson);
        var life = (Dictionary<string, object>)Json.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "snow-atlas", "agent-lifecycle.json")));
        var orbit = TechHealth.Score(snapshot, 60, TechHealth.Judge([Json.Dict(snapshot, "agents")]), Json.List(snapshot, "extenders").Select(x => Json.Str(x, "release")).ToList(), life, DateTime.UtcNow);
        Assert.Equal(Json.Int(orbit, "score"), score);

        var metric = await db.OrbitAccountMetricsDaily.SingleAsync(m => m.MetricDate == today);
        Assert.Equal(score, (int)metric.TechHealthScore!.Value);
        Assert.Equal(Json.Int(snapshot, "total"), metric.TotalDeviceCount);
        Assert.Equal(38, metric.StaleDeviceCount);

        var identifier = await db.AccountIdentifiers.SingleAsync();
        Assert.Equal(("snow_atlas_tenant_id", "t-contoso", accountId), (identifier.IdentifierType, identifier.IdentifierValue, identifier.AccountId!.Value));

        // Contoso's two failing connectors are red fixes, so they're open signals
        var signals = await db.OrbitSignals.ToListAsync();
        Assert.Contains(signals, s => s.SignalKey == "snowatlas|connector|Microsoft 365" && s.Severity == "Red" && s.Status == "Open");
        Assert.All(signals, s => Assert.StartsWith("snowatlas|", s.SignalKey));

        // A later reading where Microsoft 365 is fixed: its signal is resolved, the others stay open, and nothing is duplicated
        var fixedReading = JsonNode.Parse(poll.Records[0].PayloadJson)!.AsObject();
        foreach (var c in fixedReading["connectors"]!.AsArray())
        {
            if ((string?)c!["name"] == "Microsoft 365")
            {
                c["settings"] = "Verified";
                c["sync"] = "Finished";
                c["lastSync"] = DateTime.UtcNow.AddHours(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");
                c["message"] = null;
            }
        }

        fixedReading["checkedAt"] = DateTime.UtcNow.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ssZ");
        await pipeline.UpsertAndProjectAsync(db, conn, null, SnowAtlasDatasets.TechnicalHealth, [new("t-contoso", fixedReading.ToJsonString(), DateTimeOffset.UtcNow)]);

        var after = await db.OrbitSignals.ToListAsync();
        Assert.Equal("Resolved", after.Single(s => s.SignalKey == "snowatlas|connector|Microsoft 365").Status);
        Assert.Equal(signals.Count, after.Count);
        Assert.Equal(2, await db.OrbitPlatformChecks.CountAsync());
        Assert.Single(await db.OrbitAccountMetricsDaily.Where(m => m.MetricDate == today).ToListAsync());
    }

    [Fact]
    public async Task Endpoints_TestReturnsSteps_AndPollingTheDatasetSavesTheHealth()
    {
        using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var connId = Guid.NewGuid();
        var datasetId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Harbour Lane Foods", IsActive = true });
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId, AccountId = accountId, PlatformType = "SnowAtlas", ConnectionName = "Harbour Lane Snow Atlas",
                BaseUrl = Demo, TenantOrSiteKey = "t-harbourlane", AuthMode = "OAuthClientCredentials", IsEnabled = true
            });
            db.ConnectionDatasets.Add(new SharedConnectionDataset
            {
                Id = datasetId, ConnectionId = connId, DatasetKey = SnowAtlasDatasets.TechnicalHealth, DisplayName = "Technical health",
                Direction = "Inbound", TargetSchema = "orbit", TargetTable = "platform_checks", PollingIntervalMinutes = 1440, IsEnabled = true
            });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>()
                .SaveAsync(connId, null, new ConnectorCredentials(ClientId: "demo-harbourlane", ClientSecret: "demo-secret-harbourlane"), null);
        }

        var client = factory.CreateClient();
        var test = await (await client.PostAsync($"/api/connectors/{connId}/test", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)test!["succeeded"], (string?)test["message"]);
        Assert.Equal(6, test["steps"]!.AsArray().Count);

        var draft = await (await client.PostAsJsonAsync("/api/connectors/test-draft", new
        {
            connectionId = connId, platformType = "SnowAtlas", baseUrl = Demo, tenantOrSiteKey = "t-harbourlane",
            credentials = new { clientId = "demo-harbourlane", clientSecret = "typed-wrong-secret" }
        })).Content.ReadFromJsonAsync<JsonObject>();
        Assert.False((bool?)draft!["succeeded"]);
        Assert.Equal("Sign in", (string?)draft["steps"]![0]!["name"]);
        Assert.DoesNotContain("typed-wrong-secret", draft.ToJsonString());

        var poll = await client.PostAsync($"/api/connectors/datasets/{datasetId}/poll", null);
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);

        using var verify = factory.Services.CreateScope();
        var vdb = verify.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var check = await vdb.OrbitPlatformChecks.SingleAsync();
        Assert.Equal(accountId, check.AccountId);
        Assert.NotNull(JsonNode.Parse(check.SummaryJson)!["score"]);
        var ds = await vdb.ConnectionDatasets.SingleAsync();
        Assert.Equal("Succeeded", ds.LastPollStatus);
    }

    private sealed class FixedDnsResolver(IPAddress ip) : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default) => Task.FromResult(new[] { ip });
    }

    /// <summary>ORBIT's made-up Snow Atlas, answering whatever host it's asked (it only looks at paths), standing in for the network.</summary>
    // A real tenant answered HTTP 400 to the full read (2026-12-16): the filters used "and" and quoted dates,
    // which Snow Atlas's filter syntax doesn't allow. The made-up Snow Atlas now refuses them the same way.
    [Fact]
    public async Task Poll_SendsFiltersInSnowAtlasSyntax_ToARealRegion()
    {
        var real = Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", "https://uksouth.snowsoftware.io");
        var recorder = new Recording(new MadeUpForAnyHost());
        var poll = await Adapter(allowReal: true, (_, _, _) => Task.FromResult<HttpMessageHandler>(recorder))
            .PollDatasetAsync(real, new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));

        Assert.True(poll.Succeeded, poll.Message);
        var filters = recorder.Filters();
        Assert.Contains(filters, f => f.StartsWith("(status -eq \"Active\") -and (lastScanDate -ge ", StringComparison.Ordinal) && f.EndsWith("Z)", StringComparison.Ordinal));
        Assert.Contains(filters, f => System.Text.RegularExpressions.Regex.IsMatch(f, @"^lastScanDate -lt \d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$"));
        Assert.DoesNotContain(filters, f => f.Contains(" and ", StringComparison.Ordinal));
        Assert.DoesNotContain(filters, f => f.Contains("lastScanDate -ge \"", StringComparison.Ordinal) || f.Contains("lastScanDate -lt \"", StringComparison.Ordinal));
        var snap = JsonNode.Parse(Assert.Single(poll.Records).PayloadJson)!.AsObject();
        Assert.Null(snap["errors"]!["inventory"]);
    }

    [Theory]
    [InlineData("status -eq \"Active\" and lastScanDate -ge \"2026-12-01T00:00:00Z\"")]
    [InlineData("(status -eq \"Active\") -and (lastScanDate -ge \"2026-12-01T00:00:00Z\")")]
    [InlineData("status -eq \"Active\" -and lastScanDate -ge 2026-12-01T00:00:00Z")]
    [InlineData("lastScanDate -lt \"2026-09-01T00:00:00Z\"")]
    public async Task MadeUpAtlas_RefusesFilterSyntaxTheRealOneRefuses(string filter)
    {
        using var client = new HttpClient(new MadeUpForAnyHost());
        var token = await SignInAsync(client, "contoso");
        using var ask = new HttpRequestMessage(HttpMethod.Get, Demo + "/api/sam/estate/v1/computers?page_size=1&filter=" + Uri.EscapeDataString(filter));
        ask.Headers.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(ask)).StatusCode);

        using var good = new HttpRequestMessage(HttpMethod.Get, Demo + "/api/sam/estate/v1/computers?page_size=1&filter=" + Uri.EscapeDataString("(status -eq \"Active\") -and (lastScanDate -ge 2026-12-01T00:00:00Z)"));
        good.Headers.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(good)).StatusCode);
    }

    // Snow Atlas says not every field can be sorted on. If it refuses the newest-scan sort, the counts still arrive
    [Fact]
    public async Task Poll_KeepsTheCounts_WhenSnowAtlasRefusesTheSort()
    {
        var real = Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", "https://uksouth.snowsoftware.io");
        var refusingSort = new Recording(new MadeUpForAnyHost(), refuse: uri => uri.Query.Contains("sort=", StringComparison.Ordinal));
        var poll = await Adapter(allowReal: true, (_, _, _) => Task.FromResult<HttpMessageHandler>(refusingSort))
            .PollDatasetAsync(real, new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));

        Assert.True(poll.Succeeded, poll.Message);
        var snap = JsonNode.Parse(Assert.Single(poll.Records).PayloadJson)!.AsObject();
        Assert.Null(snap["errors"]!["inventory"]);
        Assert.Null(snap["newestScan"]);
        Assert.InRange((int)snap["total"]!, 1240, 1278);
    }

    private static async Task<string> SignInAsync(HttpClient client, string name)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "demo-" + name,
            ["client_secret"] = "demo-secret-" + name,
        });
        var answer = await client.PostAsync(Demo + "/idp/api/connect/token", form);
        answer.EnsureSuccessStatusCode();
        return JsonNode.Parse(await answer.Content.ReadAsStringAsync())!["access_token"]!.GetValue<string>();
    }

    private sealed class Recording(HttpMessageHandler inner, Func<Uri, bool>? refuse = null) : DelegatingHandler(inner)
    {
        private readonly List<Uri> _asked = [];

        public IReadOnlyList<string> Filters() => _asked
            .Select(u => System.Web.HttpUtility.ParseQueryString(u.Query)["filter"])
            .Where(f => f is not null)
            .Select(f => f!)
            .ToList();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (_asked) _asked.Add(request.RequestUri!);
            if (refuse?.Invoke(request.RequestUri!) == true)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":\"sort not supported\"}") });
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class MadeUpForAnyHost : DelegatingHandler
    {
        public MadeUpForAnyHost() : base(new MadeUpAtlas(Path.Combine(AppContext.BaseDirectory, "snow-atlas", "scenarios.json")))
        {
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Flexera's release list lives at another host; the made-up one serves it at this path
            if (request.RequestUri!.Host == "sasnowproducts.blob.core.windows.net")
            {
                request.RequestUri = new Uri(SnowAtlasRegions.DemoBaseUrl + "/extender/Extender_version.json");
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
