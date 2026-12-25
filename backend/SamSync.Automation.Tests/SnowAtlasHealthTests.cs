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
    public async Task Test_ShowsAPreviewOfWhatItRead()
    {
        var result = await Adapter().TestConnectionAsync(DemoCtx("contoso"));

        var preview = Assert.IsType<ConnectorTestPreview>(result.Preview);
        var active = Assert.Single(preview.Figures, f => f.Label == "Active devices");
        var count = int.Parse(active.Value.Replace(",", ""));
        Assert.InRange(count, 1000, 2000);
        Assert.Contains(preview.Tables, t => t.Title == "Extenders" && t.Rows.Count > 0);
        Assert.Contains(preview.Tables, t => t.Title == "Connectors");
        Assert.All(preview.Tables, t => Assert.True(t.Rows.Count <= 10));
        Assert.All(preview.Tables, t => Assert.All(t.Rows, r => Assert.Equal(t.Columns.Count, r.Count)));
    }

    [Fact]
    public async Task Test_FailedSignIn_HasNoPreview()
    {
        var result = await Adapter().TestConnectionAsync(Ctx("t-contoso", "demo-contoso", "wrong-secret"));

        Assert.False(result.Succeeded);
        Assert.Null(result.Preview);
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

    // Issue #422: green = running, amber = running with errors, red = not running. The heartbeat counts as well as the words
    [Theory]
    [InlineData("Running", 1.0, false, "green")]
    [InlineData("Healthy", 1.0, false, "green")]
    [InlineData("Running with warning", 1.0, false, "amber")]
    [InlineData("Started", 1.0, false, "amber")]
    [InlineData("Stopped with error", 1.0, false, "red")]
    [InlineData("Running", 25.0, false, "red")]        // silent for over a day, whatever its last status said
    [InlineData("Running", null, false, "red")]        // never reported a heartbeat
    [InlineData("Running", 1.0, true, "red")]          // switched off in Snow Atlas
    [InlineData("", 1.0, false, "green")]              // a fresh heartbeat with no status words is still running
    public void ExtenderState_FollowsTheRule(string status, double? hoursAgo, bool disabled, string expected)
    {
        var now = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        var beat = hoursAgo is double h ? now.AddHours(-h).ToString("O") : null;
        Assert.Equal(expected, TechHealth.ExtenderState(status, beat, disabled, now));
    }

    [Theory]
    [InlineData("northwind", "green,amber")]   // Running, Running with warning: one is fine, only one has problems
    [InlineData("litware", "red")]             // Stopped with error, heartbeat 210 hours ago
    public async Task Poll_StoresEachExtendersState_AndThePreviewSaysItInWords(string tenant, string states)
    {
        var poll = await Adapter().PollDatasetAsync(DemoCtx(tenant), new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));
        Assert.True(poll.Succeeded, poll.Message);
        var snap = JsonNode.Parse(Assert.Single(poll.Records).PayloadJson)!.AsObject();
        Assert.Equal(states, string.Join(",", snap["extenders"]!.AsArray().Select(x => (string?)x!["state"])));

        var test = await Adapter().TestConnectionAsync(DemoCtx(tenant));
        var table = Assert.Single(test.Preview!.Tables, t => t.Title == "Extenders");
        Assert.Equal("Health", table.Columns[1]);
        Assert.Equal(states.Split(',').Select(SnowAtlasHealthAdapter.HealthWords), table.Rows.Select(r => r[1]));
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

    // 2026-12-16: the connector platform stores Snow Atlas's data; ORBIT works out the scores from it
    [Fact]
    public async Task Pipeline_StoresTheRawReading_ForOrbit_WithoutScoringIt()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"atlas-{Guid.NewGuid():N}").Options);
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Ltd", IsActive = true });
        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), AccountId = accountId, PlatformType = "SnowAtlas", ConnectionName = "Contoso Snow Atlas",
            BaseUrl = Demo, TenantOrSiteKey = "t-contoso", AuthMode = "OAuthClientCredentials"
        };
        db.PlatformConnections.Add(conn);
        await db.SaveChangesAsync();

        var poll = await Adapter().PollDatasetAsync(DemoCtx("contoso"), new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));
        var summary = await pipeline.UpsertAndProjectAsync(db, conn, null, SnowAtlasDatasets.TechnicalHealth, poll.Records);
        Assert.Equal(1, summary.CanonicalProjectedCount);

        var check = await OrbitDbContext.On(db).PlatformChecks.SingleAsync();
        Assert.Equal((conn.Id, accountId, "SnowAtlas", "Unknown"), (check.ConnectionId, check.AccountId, check.SourcePlatform, check.Status));
        Assert.Equal(poll.Records[0].PayloadJson, check.DetailJson);   // exactly what Snow Atlas gave, for ORBIT to score
        var counts = JsonNode.Parse(check.SummaryJson)!.AsObject();
        var snapshot = JsonNode.Parse(poll.Records[0].PayloadJson)!.AsObject();
        Assert.Equal((int)snapshot["total"]!, (int)counts["total"]!);
        Assert.Equal(38, (int)counts["old90"]!);
        Assert.Equal(38, check.StaleDeviceCount);
        Assert.Null(counts["score"]);
        Assert.Equal(snapshot["extenders"]!.ToJsonString(), check.ExtenderAgentsJson);

        // Today's counts go to account_metrics_daily for SAMSync and reports, with the scores left for ORBIT
        await using var orbit = OrbitDbContext.On(db);
        var metric = await orbit.AccountMetricsDaily.SingleAsync();
        Assert.Equal((accountId, conn.Id, "SnowAtlas"), (metric.AccountId, metric.ConnectionId!.Value, metric.SourcePlatform));
        Assert.Equal((int)snapshot["total"]!, metric.TotalDeviceCount);
        Assert.Equal((int)snapshot["reporting"]!, metric.ActiveDeviceCount);
        Assert.Equal(38, metric.StaleDeviceCount);
        Assert.Null(metric.TechHealthScore);
        Assert.Null(metric.EngagementScore);
        var breakdown = JsonNode.Parse(metric.BreakdownJson)!.AsObject();
        Assert.Equal(check.Id.ToString(), (string?)breakdown["platformCheckId"]);
        Assert.Equal(snapshot["seen"]!.ToJsonString(), breakdown["seen"]!.ToJsonString());

        // Nothing is scored, trended or raised here
        Assert.Empty(await OrbitDbContext.On(db).Signals.ToListAsync());

        var identifier = await db.AccountIdentifiers.SingleAsync();
        Assert.Equal(("snow_atlas_tenant_id", "t-contoso", accountId), (identifier.IdentifierType, identifier.IdentifierValue, identifier.AccountId!.Value));

        // A second read is a second row, so ORBIT has the history
        var later = JsonNode.Parse(poll.Records[0].PayloadJson)!.AsObject();
        later["checkedAt"] = DateTime.UtcNow.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ssZ");
        await pipeline.UpsertAndProjectAsync(db, conn, null, SnowAtlasDatasets.TechnicalHealth, [new("t-contoso", later.ToJsonString(), DateTimeOffset.UtcNow)]);
        Assert.Equal(2, await OrbitDbContext.On(db).PlatformChecks.CountAsync());

        // ...but one metrics row per day, and a score ORBIT wrote isn't cleared by the next read
        metric.TechHealthScore = 72m;
        await orbit.SaveChangesAsync();
        later["total"] = 500; later["reporting"] = 450;
        await pipeline.UpsertAndProjectAsync(db, conn, null, SnowAtlasDatasets.TechnicalHealth, [new("t-contoso", later.ToJsonString(), DateTimeOffset.UtcNow)]);
        var updated = await OrbitDbContext.On(db).AccountMetricsDaily.SingleAsync();
        Assert.Equal((500, 450, 72m), (updated.TotalDeviceCount, updated.ActiveDeviceCount, updated.TechHealthScore!.Value));
    }

    [Fact]
    public async Task Pipeline_SkipsTheDailyCounts_WhenTheInventoryCouldNotBeRead()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"atlas-{Guid.NewGuid():N}").Options);
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Ltd", IsActive = true });
        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), AccountId = accountId, PlatformType = "SnowAtlas", ConnectionName = "Contoso Snow Atlas",
            BaseUrl = Demo, TenantOrSiteKey = "t-contoso", AuthMode = "OAuthClientCredentials"
        };
        db.PlatformConnections.Add(conn);
        await db.SaveChangesAsync();

        await pipeline.UpsertAndProjectAsync(db, conn, null, SnowAtlasDatasets.TechnicalHealth,
            [new("t-contoso", """{"id":"t-contoso","errors":{"inventory":"HTTP 500"},"extenders":[]}""", DateTimeOffset.UtcNow)]);
        Assert.Single(OrbitDbContext.On(db).PlatformChecks);
        Assert.Empty(OrbitDbContext.On(db).AccountMetricsDaily);
    }

    [Fact]
    public async Task Endpoints_TestReturnsSteps_AndPollingTheDatasetStoresTheReading()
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
        Assert.NotEmpty(test["preview"]!["figures"]!.AsArray());
        Assert.DoesNotContain("demo-secret-harbourlane", test.ToJsonString());
        using (var afterTest = factory.Services.CreateScope())
        {
            // A test only shows what it read; nothing is stored until the dataset is polled
            Assert.Equal(0, await OrbitDbContext.On(afterTest.ServiceProvider.GetRequiredService<PlatformDbContext>()).PlatformChecks.CountAsync());
        }

        var draft = await (await client.PostAsJsonAsync("/api/connectors/test-draft", new
        {
            connectionId = connId, platformType = "SnowAtlas", baseUrl = Demo, tenantOrSiteKey = "t-harbourlane",
            credentials = new { clientId = "demo-harbourlane", clientSecret = "typed-wrong-secret" }
        })).Content.ReadFromJsonAsync<JsonObject>();
        Assert.False((bool?)draft!["succeeded"]);
        Assert.Equal("Sign in", (string?)draft["steps"]![0]!["name"]);
        Assert.Null(draft["preview"]);
        Assert.DoesNotContain("typed-wrong-secret", draft.ToJsonString());

        var poll = await client.PostAsync($"/api/connectors/datasets/{datasetId}/poll", null);
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);

        using var verify = factory.Services.CreateScope();
        var vdb = verify.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var check = await OrbitDbContext.On(vdb).PlatformChecks.SingleAsync();
        Assert.Equal(accountId, check.AccountId);
        Assert.Null(JsonNode.Parse(check.SummaryJson)!["score"]);
        Assert.NotNull(JsonNode.Parse(check.SummaryJson)!["total"]);
        var ds = await vdb.ConnectionDatasets.SingleAsync();
        Assert.Equal("Succeeded", ds.LastPollStatus);
    }

    // Issue #435: the licences address isn't documented by Flexera, so a real tenant is never asked for it unless SNOW_ATLAS_LICENCES_ENABLED is on.
    // The made-up Snow Atlas always answers it.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Licences_are_only_read_from_a_real_tenant_when_switched_on(bool switchedOn, bool asked)
    {
        var recorder = new Recording(new MadeUpForAnyHost());
        var adapter = new SnowAtlasHealthAdapter(Validator(), new SnowAtlasHealthOptions { AllowRealTenants = true, ReadLicences = switchedOn, SpacingMs = 0 },
            (_, _, _) => Task.FromResult<HttpMessageHandler>(recorder));

        var poll = await adapter.PollDatasetAsync(Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", "https://uksouth.snowsoftware.io"), new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));

        Assert.True(poll.Succeeded, poll.Message);
        Assert.Equal(asked, recorder.Paths().Contains(SnowAtlas.LicencesPath));
        var snap = JsonNode.Parse(Assert.Single(poll.Records).PayloadJson)!.AsObject();
        Assert.Equal(asked, snap["licences"] is JsonArray);
        Assert.Null(snap["errors"]!["licences"]);

        var demo = await Adapter().PollDatasetAsync(DemoCtx("contoso"), new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));
        Assert.Equal(2, JsonNode.Parse(demo.Records[0].PayloadJson)!["licences"]!.AsArray().Count);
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

    // Issue #431: a West Europe reading lost its device counts to one call that got no answer, and said only "Couldn't reach Snow Atlas"
    [Fact]
    public async Task Poll_TriesACallOnceMore_WhenTheFirstTryGetsNoAnswer()
    {
        var real = Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", "https://westeurope.snowsoftware.io");
        var flaky = new FailingCalls(new MadeUpForAnyHost(), HttpRequestError.ConnectionError, failures: 1);
        var poll = await Adapter(allowReal: true, (_, _, _) => Task.FromResult<HttpMessageHandler>(flaky))
            .PollDatasetAsync(real, new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));

        Assert.True(poll.Succeeded, poll.Message);
        Assert.Equal(1, flaky.Tries);   // and the try after it answered
    }

    [Theory]
    [InlineData(HttpRequestError.ConnectionError, 2, "Couldn't read the devices: Couldn't reach Snow Atlas: the connection was refused or failed, twice.")]
    [InlineData(HttpRequestError.ResponseEnded, 2, "Couldn't read the devices: Couldn't reach Snow Atlas: it closed the connection without answering, twice.")]
    [InlineData(HttpRequestError.NameResolutionError, 1, "Couldn't read the devices: Couldn't reach Snow Atlas: its address couldn't be looked up (DNS).")]
    [InlineData(HttpRequestError.SecureConnectionError, 1, "Couldn't read the devices: Couldn't reach Snow Atlas: the secure connection failed (certificate check).")]
    public async Task Poll_SaysWhichKindOfNoAnswer_AndRetriesOnlyWhatCanClear(HttpRequestError error, int tries, string expected)
    {
        var real = Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", "https://westeurope.snowsoftware.io");
        var failing = new FailingCalls(new MadeUpForAnyHost(), error, failures: int.MaxValue);
        var poll = await Adapter(allowReal: true, (_, _, _) => Task.FromResult<HttpMessageHandler>(failing))
            .PollDatasetAsync(real, new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));

        Assert.False(poll.Succeeded);
        Assert.Equal(expected, poll.Message);
        Assert.Equal(tries, failing.Tries);
        Assert.DoesNotContain("snowsoftware", poll.Message);
    }

    /// <summary>The device counts by scan date get no answer, the first failures times; everything else is the made-up Snow Atlas.</summary>
    private sealed class FailingCalls(HttpMessageHandler inner, HttpRequestError error, int failures) : DelegatingHandler(inner)
    {
        public int Tries;   // how many tries got no answer

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Uri.UnescapeDataString(request.RequestUri!.Query).Contains("filter=(status", StringComparison.Ordinal) && Tries < failures)
            {
                Tries++;
                throw new HttpRequestException(error, "No answer from https://westeurope.snowsoftware.io");
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    // Snow Atlas's published computer list has no agent version; only a device's own record does (made-up devices here)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Poll_ReadsAgentVersionsFromEachDevice_WhenTheListHasNone(bool devicesHaveVersions)
    {
        var real = Ctx("t-contoso", "demo-contoso", "demo-secret-contoso", "https://uksouth.snowsoftware.io");
        var atlas = new DocumentedComputers(devicesHaveVersions);
        var poll = await Adapter(allowReal: true, (_, _, _) => Task.FromResult<HttpMessageHandler>(atlas))
            .PollDatasetAsync(real, new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth));

        Assert.True(poll.Succeeded, poll.Message);
        var snap = JsonNode.Parse(Assert.Single(poll.Records).PayloadJson)!.AsObject();
        Assert.Null(snap["errors"]!["agents"]);
        Assert.Equal(3, atlas.ListPages);   // 250 devices, 100 a page whatever size is asked for
        Assert.Equal(84, atlas.Lookups);    // every 3rd of 250
        Assert.True((bool)snap["agentsSampled"]!);
        var note = (string)snap["agentsNote"]!;
        if (devicesHaveVersions)
        {
            // Every 5th device has no version; AIX devices are counted apart
            Assert.Equal((int)snap["agentsChecked"]!, snap["agents"]!.AsObject().Sum(a => (int)a.Value!));
            Assert.Equal(67, (int)snap["agentsChecked"]!);
            Assert.Equal(["7.3", "unix 7.0"], snap["agents"]!.AsObject().Select(a => a.Key).Order());
            // The same devices again by operating system, so a case never asks for an agent one can't run
            Assert.Equal(["Solaris 11", "Windows 11"], snap["agentSystems"]!.AsObject().Select(a => a.Key).Order());
            Assert.Equal(67, snap["agentSystems"]!.AsObject().Sum(a => a.Value!.AsObject().Sum(v => (int)v.Value!)));
            Assert.Contains("sample of 84 of ", note);
            Assert.Contains("17 of the devices checked had no agent version.", note);
        }
        else
        {
            Assert.Empty(snap["agents"]!.AsObject());
            Assert.Equal("Agent versions unknown: Snow Atlas gave none for the 84 devices checked.", note);
        }
    }

    /// <summary>The computer list and detail shaped as in Snow Atlas's published API, refusing sort; the rest is the made-up one.</summary>
    private sealed class DocumentedComputers(bool versions) : DelegatingHandler(new MadeUpForAnyHost())
    {
        public int ListPages, Lookups;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string path = "/api/sam/estate/v1/computers";
            var uri = request.RequestUri!;
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (uri.AbsolutePath == path && query["page_size"] == "500")
            {
                if (query["sort"] is not null) return Json(HttpStatusCode.BadRequest, new { error = "unknown parameter" });
                ListPages++;
                var page = int.Parse(query["page_number"]!);
                var items = Enumerable.Range(0, 250).Skip((page - 1) * 100).Take(100)
                    .Select(i => new { id = i.ToString(), hostName = "PC-" + i, status = "Active", operatingSystem = i % 10 == 0 ? "IBM AIX 7.3" : "Microsoft Windows 11 Pro" });
                return Json(HttpStatusCode.OK, new { items, pagination = new { page_number = page, page_size = 100, total_pages = 3, total_items = 250 } });
            }

            if (uri.AbsolutePath.StartsWith(path + "/", StringComparison.Ordinal))
            {
                Lookups++;
                var i = int.Parse(uri.AbsolutePath[(path.Length + 1)..]);
                return Json(HttpStatusCode.OK, new { id = i.ToString(), clientVersion = !versions || i % 5 == 0 ? null : i % 10 == 6 ? "7.0.1" : "7.3.0", operatingSystem = i % 10 == 6 ? "Oracle Solaris 11" : "Microsoft Windows 11 Pro" });
            }

            return base.SendAsync(request, cancellationToken);
        }

        private static Task<HttpResponseMessage> Json(HttpStatusCode code, object body)
            => Task.FromResult(new HttpResponseMessage(code) { Content = JsonContent.Create(body) });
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

        public IReadOnlyList<string> Paths() { lock (_asked) return _asked.Select(u => u.AbsolutePath).ToList(); }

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
