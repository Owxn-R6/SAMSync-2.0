using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class EstateHealthTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> f, string role)
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        c.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return c;
    }

    [Fact]
    public async Task Spe_server_resolves_impacted_accounts_alerts_on_degradation_and_fires_account_health_signal()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var store = isolated.Services.GetRequiredService<InMemoryStore>();

        store.Accounts.Add(new Account
        {
            Id = "acc-spe-a",
            Name = "Alpha SPE Customer",
            CustomerType = "Platform",
            Platform = "SPE",
            PlatformLocation = "2",
            IsManagedService = true
        });
        store.Accounts.Add(new Account
        {
            Id = "acc-spe-b",
            Name = "Beta SPE Customer",
            CustomerType = "Platform",
            Platform = "SPE",
            PlatformLocation = "2",
            IsManagedService = true,
            IsHotCustomer = true
        });
        store.OrbitIndicatorRows =
        [
            new OrbitIndicatorRow("Alpha SPE Customer", null, null, null, null, false, null, null, null, null, null, null, null, "acc-spe-a"),
        ];

        var consultant = Client(isolated, "Consultant");
        var createResp = await consultant.PostAsJsonAsync("/api/servers", new
        {
            serverName = "SC-SPE2-WEB01",
            accountId = "",
            owner = "Softcat Owned",
            purpose = "SLM",
            hostingType = "SPE",
            speEnvironment = "2",
            hardwareSpecStatus = "Green",
            applicationVersionStatus = "Green"
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = (await createResp.Content.ReadFromJsonAsync<JsonObject>())!;
        var serverId = (string)created["id"]!;
        Assert.Equal("SPE", (string?)created["hostingType"]);
        Assert.Equal("2", (string?)created["speEnvironment"]);
        var impacted = created["impactedAccounts"]!.AsArray();
        Assert.Equal(2, impacted.Count);

        // Agent config endpoint returns secret-free setup bundle
        var cfgResp = await consultant.GetAsync($"/api/servers/{serverId}/agent-config");
        Assert.Equal(HttpStatusCode.OK, cfgResp.StatusCode);
        var cfgJson = await cfgResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("clientSecret", cfgJson, StringComparison.OrdinalIgnoreCase);
        var cfgObj = JsonNode.Parse(cfgJson)!.AsObject();
        Assert.Equal(serverId, (string?)cfgObj["monitor"]!["serverId"]);
        Assert.Equal("SPE", (string?)cfgObj["monitor"]!["hostingType"]);
        Assert.Null(cfgObj["monitor"]!["accountId"]);

        // Heartbeat with stopped service moves server Green -> Red and raises alert notification once
        var redHb = new
        {
            serverId,
            serverName = "SC-SPE2-WEB01",
            cpuUsagePercent = 30,
            ramUsageGb = 12,
            ramTotalGb = 64,
            services = new[] { new { serviceName = "SnowLicenseManagerWeb", status = "Stopped" } }
        };
        var hb1 = await consultant.PostAsJsonAsync("/api/servers/heartbeat", redHb);
        Assert.Equal(HttpStatusCode.OK, hb1.StatusCode);
        var hb1Body = (await hb1.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("Red", (string?)hb1Body["monitorRag"]);
        Assert.Contains(hb1Body["activeIssues"]!.AsArray().Select(x => (string)x!), s => s.Contains("SnowLicenseManagerWeb"));
        Assert.Single(store.ServerAlertNotifications);
        Assert.Contains("Shared SPE 2", store.ServerAlertNotifications[0].Title);

        // Repeated Red heartbeat does not emit duplicate notification
        await consultant.PostAsJsonAsync("/api/servers/heartbeat", redHb);
        Assert.Single(store.ServerAlertNotifications);

        // Account health emits hostedServerAlert signal without inventing an ORBIT score
        var health = (await consultant.GetFromJsonAsync<JsonObject>("/api/accounts/acc-spe-a/health"))!;
        Assert.Null(health["score"]);
        Assert.Null(health["rag"]);
        var sig = health["signals"]!.AsArray().Single(s => (string?)s!["key"] == "hostedServerAlert")!;
        Assert.True((bool)sig["fired"]!);
        Assert.Contains("SC-SPE2-WEB01 (SPE 2)", (string?)sig["value"]);

        // Missing server agent-config returns 404
        var missingCfg = await consultant.GetAsync("/api/servers/srv-does-not-exist/agent-config");
        Assert.Equal(HttpStatusCode.NotFound, missingCfg.StatusCode);
    }

    [Fact]
    public async Task Estate_health_returns_hosted_servers_spe_summaries_and_snow_atlas_tenants_verbatim()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var store = isolated.Services.GetRequiredService<InMemoryStore>();

        var atlasAccGuid = Guid.NewGuid();
        var atlasAccId = atlasAccGuid.ToString();
        store.Accounts.Add(new Account
        {
            Id = atlasAccId,
            Name = "Cloud Atlas Co",
            CustomerType = "Platform",
            Platform = "Snow Atlas",
            PlatformLocation = "UK South",
            IsManagedService = true
        });
        store.Accounts.Add(new Account
        {
            Id = "acc-spe3",
            Name = "Gamma SPE 3 Co",
            CustomerType = "Platform",
            Platform = "SPE",
            PlatformLocation = "3"
        });
        store.Servers.Add(new MasterServer
        {
            Id = "srv-spe3",
            ServerName = "SC-SPE3-INV01",
            Owner = "Softcat Owned",
            Purpose = "Snow Inventory Server",
            HostingType = "SPE",
            SpeEnvironment = "3",
            MonitorRag = "Amber",
            LastTelemetryAt = DateTimeOffset.UtcNow.AddMinutes(-2).ToString("O"),
            Services = [new() { ServiceName = "SnowInventoryServer5", Status = "Running" }]
        });
        store.SnowAtlas![atlasAccId] = (
            [new SharedPlatformConnection { Id = Guid.NewGuid(), AccountId = atlasAccGuid, PlatformType = "SnowAtlas", ConnectionName = "Atlas UK", IsEnabled = true }],
            [new OrbitPlatformCheck
            {
                Id = Guid.NewGuid(),
                AccountId = atlasAccGuid,
                SourcePlatform = "SnowAtlas",
                CheckedAt = DateTimeOffset.UtcNow.AddHours(-1),
                DetailJson = """
                {
                  "total": 1000,
                  "reporting": 920,
                  "reportingDays": 30,
                  "old90": 15,
                  "extenders": [{ "name": "EXT-01", "status": "Stopped", "state": "red", "disabled": false }],
                  "connectors": [{ "name": "M365", "sync": "Error", "message": "Token expired" }]
                }
                """
            }]
        );
        store.OrbitIndicatorRows =
        [
            new OrbitIndicatorRow(
                "Cloud Atlas Co",
                64,
                "amber",
                "2026-12-26T08:00:00Z",
                null,
                false,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                atlasAccId)
        ];

        var support = Client(isolated, "Support");
        var resp = await support.GetFromJsonAsync<JsonObject>("/api/estate-health");
        Assert.NotNull(resp);

        var speEnv3 = resp!["speEnvironments"]!.AsArray().Single(e => (string?)e!["speEnvironment"] == "3")!;
        Assert.Equal("Amber", (string?)speEnv3["worstRag"]);
        Assert.Equal(1, (int)speEnv3["customerCount"]!);

        var tenant = resp["snowAtlasTenants"]!.AsArray().Single(t => (string?)t!["accountId"] == atlasAccId)!;
        Assert.Equal(64, (int?)tenant["orbitScore"]);
        Assert.Equal("Amber", (string?)tenant["orbitRag"]);
        Assert.Equal(1000, (int?)tenant["activeDevices"]);
        Assert.Equal(920, (int?)tenant["reportingDevices"]);
        Assert.Equal(1, (int)tenant["failingConnectorCount"]!);
        Assert.True((bool)tenant["needsAttention"]!);
        Assert.Contains(tenant["attentionReasons"]!.AsArray().Select(x => (string)x!), r => r.Contains("extender red"));

        var slmTenants = resp["snowSlmTenants"]!.AsArray();
        var speSlm = slmTenants.Single(t => (string?)t!["accountId"] == "acc-spe3")!;
        Assert.True((bool)speSlm["isSpeShared"]!);
        Assert.Equal("3", (string?)speSlm["speEnvironment"]);
        Assert.Equal("no-connection", (string?)speSlm["status"]);
    }

    [Fact]
    public async Task Estate_health_includes_snow_slm_reading_counts_and_orbit_score()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var store = isolated.Services.GetRequiredService<InMemoryStore>();

        var slmGuid = Guid.NewGuid();
        var slmAccId = slmGuid.ToString();
        var connId = Guid.NewGuid();
        store.Accounts.Add(new Account
        {
            Id = slmAccId,
            Name = "Dedicated SLM Co",
            CustomerType = "Platform",
            Platform = "SLM",
            PlatformLocation = "Dedicated",
            IsManagedService = true
        });
        store.SnowSlm![slmAccId] = (
            [new SharedPlatformConnection { Id = connId, AccountId = slmGuid, PlatformType = "SnowSLM", ConnectionName = "SLM Dedicated", IsEnabled = true, IsSpeShared = false }],
            [new OrbitPlatformCheck
            {
                Id = Guid.NewGuid(),
                AccountId = slmGuid,
                ConnectionId = connId,
                SourcePlatform = "SnowSLM",
                CheckedAt = DateTimeOffset.UtcNow.AddMinutes(-30),
                DetailJson = """
                {
                  "customerId": "1",
                  "customerName": "Dedicated SLM Co",
                  "total": 500,
                  "inactive": 10,
                  "quarantined": 2,
                  "reporting": 450,
                  "reportingDays": 7,
                  "old90": 18,
                  "usersCount": 420,
                  "applicationsCount": 185,
                  "licencesCount": 90,
                  "agentsChecked": 480,
                  "agents": { "7.0": 480 }
                }
                """
            }]
        );
        store.OrbitIndicatorRows =
        [
            new OrbitIndicatorRow("Dedicated SLM Co", 84, "green", "2026-12-26T08:00:00Z", null, false, null, null, null, null, null, null, null, slmAccId)
        ];

        var support = Client(isolated, "Support");
        var resp = await support.GetFromJsonAsync<JsonObject>("/api/estate-health");
        Assert.NotNull(resp);

        var slm = resp!["snowSlmTenants"]!.AsArray().Single(t => (string?)t!["accountId"] == slmAccId)!;
        Assert.Equal("ok", (string?)slm["status"]);
        Assert.Equal(84, (int?)slm["orbitScore"]);
        Assert.Equal("Green", (string?)slm["orbitRag"]);
        Assert.Equal(500, (int?)slm["activeDevices"]);
        Assert.Equal(450, (int?)slm["reportingDevices"]);
        Assert.Equal(18, (int?)slm["unseen90Days"]);
        Assert.Equal(420, (int?)slm["usersCount"]);
        Assert.Equal(185, (int?)slm["applicationsCount"]);
        Assert.Equal(90, (int?)slm["licencesCount"]);
        Assert.False((bool)slm["isSpeShared"]!);
        Assert.False((bool)slm["needsAttention"]!);
    }

    [Fact]
    public async Task Postgres_repository_tracks_spe_server_accounts_and_dedupes_alert_notifications()
    {
        var options = new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"spe-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SamSyncDbContext(options);

        var accId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accId, Name = "SPE Customer One" });
        db.Users.Add(new SharedUser { Id = userId, FullName = "Owner One", Email = "owner1@example.test", AppRole = "Support", IsActive = true });
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = accId, SamSupportUserId = userId });
        await db.SaveChangesAsync();

        var repo = new PostgresSamSyncRepository(db, new StubBus(), new NoOpOutboundSyncDispatcher());
        var created = await repo.CreateServerAsync(new MasterServer
        {
            ServerName = "SC-SPE4-SLM01",
            HostingType = "SPE",
            SpeEnvironment = "4",
            LinkedAccountIds = [accId.ToString()],
            Owner = "Softcat Owned",
            Purpose = "SLM",
            HardwareSpecStatus = "Green",
            ApplicationVersionStatus = "Green"
        }, "admin@example.test");

        Assert.Equal(ServerMutationStatus.Success, created.Status);
        Assert.Single(created.Server!.ImpactedAccounts);
        Assert.Equal(1, await db.ServerAccounts.CountAsync());

        // First Red heartbeat notifies assigned support owner
        var hbRed = new ServerHeartbeatRequest
        {
            ServerId = created.Server.Id,
            ServerName = "SC-SPE4-SLM01",
            CpuUsagePercent = 98,
            RamUsageGb = 30,
            RamTotalGb = 32
        };
        var res1 = await repo.RecordServerHeartbeatAsync(hbRed);
        Assert.Equal("Red", res1.Server!.MonitorRag);
        Assert.Equal(1, await db.Notifications.CountAsync());

        // Repeated Red heartbeat does not duplicate alert
        await repo.RecordServerHeartbeatAsync(hbRed);
        Assert.Equal(1, await db.Notifications.CountAsync());

        // Recovery to Green resets LastAlertedRag, allowing future transition alerts
        await repo.RecordServerHeartbeatAsync(new ServerHeartbeatRequest
        {
            ServerId = created.Server.Id,
            ServerName = "SC-SPE4-SLM01",
            CpuUsagePercent = 20,
            RamUsageGb = 10,
            RamTotalGb = 32
        });
        await repo.RecordServerHeartbeatAsync(hbRed);
        Assert.Equal(2, await db.Notifications.CountAsync());
    }

    private sealed class StubBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Theory]
    [InlineData("Demo feed (made up)", false)]
    [InlineData("Contoso Snow Atlas", true)]
    public void A_switched_off_connection_needs_attention_unless_it_is_the_demos_made_up_one(string name, bool attention)
    {
        var summary = new SnowAtlasSummary { Status = SnowAtlasReader.Ok, Connection = new SnowAtlasConnectionInfo { Name = name, Enabled = false } };
        var tenant = ServerMonitorRules.BuildSnowAtlasTenant(new Account { Id = "a1", Name = "Contoso" }, summary, null);
        Assert.Equal(attention, tenant.NeedsAttention);
    }
}
