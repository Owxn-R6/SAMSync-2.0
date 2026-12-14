using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Orbit.Api.Auth;
using Orbit.Api.Controllers;
using Orbit.Api.Data;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace Orbit.Api.Tests;

/// <summary>Runs Orbit.Api in local demo mode (no connection string): sample data in, edits kept in memory.</summary>
public sealed class OrbitApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    /// <summary>The only customers allowed in DemoData: fictional names. A real customer name here fails the build.</summary>
    private static readonly HashSet<string> FictionalCustomers = new(StringComparer.Ordinal)
    {
        "Contoso Pharma", "Fabrikam Bank", "Adatum Borough Council", "Proseware University", "Alpine Ski House", "Blue Yonder Airlines",
        "Margies Travel", "Tailwind Traders", "Contoso Motors Ltd", "University of Northwind", "Fabrikam Water Services",
        "Woodgrove Building Society", "Wide World University", "Litware Cleaning UK", "Contoso Retail", "Fabrikam Health",
        "Tailspin Councils", "Northwind Logistics",
    };

    private HttpClient Client()
    {
        var c = factory.CreateClient();
        c.DefaultRequestHeaders.Add("X-Dashboard", "1");
        return c;
    }

    [Fact]
    public async Task Health_reports_demo_mode_without_a_database()
    {
        var h = await Client().GetFromJsonAsync<JsonObject>("/api/health");
        Assert.Equal("ok", (string?)h!["status"]);
        Assert.Equal("memory", (string?)h["mode"]);
        Assert.Equal("not-configured", (string?)h["database"]);
    }

    [Fact]
    public async Task Every_screen_route_answers()
    {
        var c = Client();
        foreach (var route in new[] { "state", "settings", "tech", "engagement", "commercial", "trends", "analysts", "diagnostics",
                     "engagement/config", "engagement/setup", "suggestions", "case-stats?days=7", "elp/book?keys=atlas%3Acontoso-pharma",
                     "tech/detail?key=atlas%3Acontoso-pharma", "engagement/customer?id=contoso-pharma", "customer-cases?name=Contoso%20Pharma" })
        {
            var r = await c.GetAsync("/api/" + route);
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{route}: {(int)r.StatusCode}");
            Assert.NotNull(await r.Content.ReadFromJsonAsync<JsonNode>());
        }
    }

    [Fact]
    public async Task Sample_data_has_only_fictional_customers()
    {
        var tech = await Client().GetFromJsonAsync<JsonObject>("/api/tech");
        var scores = tech!["scores"]!.AsObject();
        Assert.Equal(18, scores.Count);
        foreach (var (key, _) in scores)
        {
            var name = key.StartsWith("spe:") ? key.Split(':', 3)[2] : null;
            if (name is not null) Assert.True(FictionalCustomers.Contains(name), $"Not a fictional customer: {name}");
        }

        var eng = await Client().GetFromJsonAsync<JsonObject>("/api/engagement");
        foreach (var c in eng!["customers"]!.AsArray()) { var n = (string?)c?["name"] ?? string.Empty; Assert.True(FictionalCustomers.Contains(n), $"Not a fictional customer: {n}"); }
    }

    [Fact]
    public async Task Post_without_dashboard_header_is_refused()
    {
        var c = factory.CreateClient();
        var r = await c.PostAsJsonAsync("/api/mute", new { name = "Contoso Pharma", days = 7 });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Mute_shows_in_state_then_clears()
    {
        var c = Client();
        var r = await (await c.PostAsJsonAsync("/api/mute", new { name = "Fabrikam Bank", days = 7 })).Content.ReadFromJsonAsync<JsonObject>();
        Assert.NotNull(r!["muted"]!["fabrikam bank"]);

        var s = await c.GetFromJsonAsync<JsonObject>("/api/state");
        Assert.NotNull(s!["muted"]!["fabrikam bank"]);

        await c.PostAsJsonAsync("/api/mute", new { name = "Fabrikam Bank", days = 0 });
        s = await c.GetFromJsonAsync<JsonObject>("/api/state");
        Assert.Null(s!["muted"]!["fabrikam bank"]);
    }

    [Fact]
    public async Task Settings_never_keep_connections_or_secrets()
    {
        var c = Client();
        var body = new JsonObject
        {
            ["qbrEmailTo"] = "team@example.com",
            ["atlas"] = new JsonObject { ["tenants"] = new JsonArray(new JsonObject { ["id"] = "x", ["clientSecret"] = "should-not-be-kept" }) },
            ["serviceNow"] = new JsonObject { ["password"] = "should-not-be-kept" },
        };
        var r = await c.PostAsJsonAsync("/api/settings", body);
        r.EnsureSuccessStatusCode();
        var raw = await c.GetStringAsync("/api/settings");
        Assert.Contains("team@example.com", raw);
        Assert.DoesNotContain("should-not-be-kept", raw);
    }

    [Fact]
    public async Task Engagement_plan_round_trip()
    {
        var c = Client();
        var add = await (await c.PostAsJsonAsync("/api/engagement/plan", new { id = "tailwind-traders", text = "Ran a reports session", kind = "action" }))
            .Content.ReadFromJsonAsync<JsonObject>();
        var entryId = (string)add!["added"]!["id"]!;

        var detail = await c.GetFromJsonAsync<JsonObject>("/api/engagement/customer?id=tailwind-traders");
        Assert.True(detail!["plan"]!.AsArray().Any(p => (string?)p?["id"] == entryId));
    }

    [Fact]
    public async Task Desktop_only_features_are_gone()
    {
        var r = await Client().PostAsJsonAsync("/api/backup/secrets-export", new { passphrase = "x" });
        Assert.Equal(HttpStatusCode.Gone, r.StatusCode);
    }

    [Fact]
    public void Query_order_and_escaping_do_not_matter()
    {
        Assert.Equal(DemoReadModel.NormaliseQuery("key=atlas%3Ax&period=month"), DemoReadModel.NormaliseQuery("period=month&key=atlas:x"));
        Assert.Equal("_", DemoReadModel.NormaliseQuery(""));
    }

    [Fact]
    public void Sample_dates_move_with_time()
    {
        var node = JsonNode.Parse("""{"at":"2026-12-10T10:00:00.0000000Z","day":"2026-12-10","name":"2026 plan","n":[ "2026-12-11" ]}""");
        DemoReadModel.ShiftDates(node, TimeSpan.FromDays(3));
        Assert.Equal("2026-12-13T10:00:00.0000000Z", (string?)node!["at"]);
        Assert.Equal("2026-12-13", (string?)node["day"]);
        Assert.Equal("2026 plan", (string?)node["name"]);
        Assert.Equal("2026-12-14", (string?)node["n"]![0]);
    }

    [Fact]
    public void Name_keys_match_the_PowerShell_build()
    {
        Assert.Equal("contoso retail", OrbitController.NameKey("  Contoso   Retail "));
    }

    [Fact]
    public void Read_model_without_a_folder_is_empty_not_broken()
    {
        var m = new DemoReadModel(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), new FakeTimeProvider(), NullLogger.Instance);
        Assert.Null(m.Get("tech", new Microsoft.AspNetCore.Http.QueryCollection()));
    }

    [Fact]
    public async Task ConnectorData_returns_empty_paged_result_in_demo_mode_and_clamps_paging()
    {
        var c = Client();
        var r = await c.GetAsync("/api/connector-data?limit=999&offset=-5");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var body = await r.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(0, (int?)body!["total"]);
        Assert.Equal(200, (int?)body["limit"]);
        Assert.Equal(0, (int?)body["offset"]);
        Assert.Empty(body["items"]!.AsArray());
    }

    [Fact]
    public async Task ConnectorData_passes_filters_and_returns_records_when_query_service_configured()
    {
        var spyQuery = new SpyConnectorDataQueryService();
        var connId = Guid.NewGuid();
        var acctId = Guid.NewGuid();

        using var customFactory = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IConnectorDataQueryService>();
                services.AddSingleton<IConnectorDataQueryService>(spyQuery);
            });
        });

        var c = customFactory.CreateClient();
        var res = await c.GetFromJsonAsync<JsonObject>(
            $"/api/connector-data?connectionId={connId}&platformType=SnowAtlas&datasetKey=devices_summary&accountId={acctId}&externalId=ext-1&search=device&limit=25&offset=10");

        Assert.NotNull(spyQuery.LastQuery);
        Assert.Equal(connId, spyQuery.LastQuery!.ConnectionId);
        Assert.Equal("SnowAtlas", spyQuery.LastQuery.PlatformType);
        Assert.Equal("devices_summary", spyQuery.LastQuery.DatasetKey);
        Assert.Equal(acctId, spyQuery.LastQuery.AccountId);
        Assert.Equal("ext-1", spyQuery.LastQuery.ExternalId);
        Assert.Equal("device", spyQuery.LastQuery.Search);
        Assert.Equal(25, spyQuery.LastQuery.Limit);
        Assert.Equal(10, spyQuery.LastQuery.Offset);
        Assert.Equal(1, (int?)res!["total"]);
        Assert.Single(res["items"]!.AsArray());
    }

    [Fact]
    public async Task Get_raise_case_and_plan_case_stay_strictly_readonly_even_when_ServiceNow_connected()
    {
        var spyDispatcher = new SpyOutboundSyncDispatcher();
        var fakeGateway = new FakeOrbitServiceNowGateway(Guid.NewGuid());

        using var customFactory = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IOutboundSyncDispatcher>();
                services.RemoveAll<IOrbitServiceNowGateway>();
                services.AddSingleton<IOutboundSyncDispatcher>(spyDispatcher);
                services.AddSingleton<IOrbitServiceNowGateway>(fakeGateway);
            });
        });

        var c = customFactory.CreateClient();
        var r1 = await c.GetFromJsonAsync<JsonObject>("/api/raise-case?key=atlas:contoso-pharma&kind=inventory");
        var r2 = await c.GetFromJsonAsync<JsonObject>("/api/engagement/plan-case?id=contoso-pharma&entryId=e1");

        Assert.Equal(OrbitController.ServiceNowNotConnected, (string?)r1!["error"]);
        Assert.Equal(OrbitController.ServiceNowNotConnected, (string?)r2!["error"]);
        Assert.Empty(spyDispatcher.Requests);
        Assert.Equal(0, fakeGateway.CreatedCasesCount);
    }

    [Fact]
    public async Task Post_raise_case_and_plan_case_enforce_csrf_and_OrbitWrite_policy()
    {
        var noHeaderClient = factory.CreateClient();
        var rNoHeader1 = await noHeaderClient.PostAsJsonAsync("/api/raise-case", new { key = "atlas:contoso-pharma" });
        var rNoHeader2 = await noHeaderClient.PostAsJsonAsync("/api/engagement/plan-case", new { id = "contoso-pharma", entryId = "p1" });
        Assert.Equal(HttpStatusCode.Forbidden, rNoHeader1.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rNoHeader2.StatusCode);

        var readOnlyClient = Client();
        readOnlyClient.DefaultRequestHeaders.Add("X-Dev-Role", Roles.ReadOnly);
        var rReadOnly1 = await readOnlyClient.PostAsJsonAsync("/api/raise-case", new { key = "atlas:contoso-pharma" });
        var rReadOnly2 = await readOnlyClient.PostAsJsonAsync("/api/engagement/plan-case", new { id = "contoso-pharma", entryId = "p1" });
        Assert.Equal(HttpStatusCode.Forbidden, rReadOnly1.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rReadOnly2.StatusCode);

        var writerClient = Client();
        writerClient.DefaultRequestHeaders.Add("X-Dev-Role", Roles.Consultant);
        var rDemo1 = await (await writerClient.PostAsJsonAsync("/api/raise-case", new { key = "atlas:contoso-pharma" })).Content.ReadFromJsonAsync<JsonObject>();
        var rDemo2 = await (await writerClient.PostAsJsonAsync("/api/engagement/plan-case", new { id = "contoso-pharma", entryId = "p1" })).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(OrbitController.ServiceNowNotConnected, (string?)rDemo1!["error"]);
        Assert.Equal(OrbitController.ServiceNowNotConnected, (string?)rDemo2!["error"]);
    }

    [Fact]
    public async Task Post_raise_case_and_plan_case_enqueue_outbound_jobs_when_ServiceNow_connected()
    {
        var snConnId = Guid.NewGuid();
        var spyDispatcher = new SpyOutboundSyncDispatcher();
        var fakeGateway = new FakeOrbitServiceNowGateway(snConnId);

        using var customFactory = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IOutboundSyncDispatcher>();
                services.RemoveAll<IOrbitServiceNowGateway>();
                services.AddSingleton<IOutboundSyncDispatcher>(spyDispatcher);
                services.AddSingleton<IOrbitServiceNowGateway>(fakeGateway);
            });
        });

        var c = customFactory.CreateClient();
        c.DefaultRequestHeaders.Add("X-Dashboard", "1");
        c.DefaultRequestHeaders.Add("X-Dev-Role", Roles.Consultant);

        var raiseRes = await c.PostAsJsonAsync("/api/raise-case", new
        {
            key = "atlas:contoso-pharma",
            kind = "inventory",
            name = "Contoso Pharma",
            title = "46 stale devices in Contoso Pharma",
            description = "Devices have not reported in 7+ days.",
            priority = "P2"
        });
        Assert.Equal(HttpStatusCode.OK, raiseRes.StatusCode);
        var raiseJson = await raiseRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)raiseJson!["ok"]);
        Assert.True((bool?)raiseJson["queued"]);
        Assert.Equal(snConnId.ToString(), (string?)raiseJson["connectionId"]);

        var planRes = await c.PostAsJsonAsync("/api/engagement/plan-case", new
        {
            id = "contoso-pharma",
            entryId = "plan-001",
            name = "Contoso Pharma",
            title = "Schedule QBR and agent remediation"
        });
        Assert.Equal(HttpStatusCode.OK, planRes.StatusCode);
        var planJson = await planRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)planJson!["ok"]);
        Assert.True((bool?)planJson["queued"]);

        Assert.Equal(2, spyDispatcher.Requests.Count);
        Assert.Equal("orbit", spyDispatcher.Requests[0].SourceApp);
        Assert.Equal("shared.cases", spyDispatcher.Requests[0].EntityTable);
        Assert.Equal("Create", spyDispatcher.Requests[0].Operation);
        Assert.Equal(snConnId, spyDispatcher.Requests[0].ConnectionId);
        Assert.Equal("orbit:plan-case:contoso-pharma:plan-001", spyDispatcher.Requests[1].IdempotencyKey);
    }

    [Fact]
    public async Task Post_plan_case_retry_with_existing_idempotency_key_skips_duplicate_local_case_creation()
    {
        var snConnId = Guid.NewGuid();
        var existingJobId = Guid.NewGuid();
        var existingCaseId = Guid.NewGuid();
        var spyDispatcher = new SpyOutboundSyncDispatcher();
        var fakeGateway = new FakeOrbitServiceNowGateway(snConnId);
        fakeGateway.ExistingJobs["orbit:plan-case:contoso-pharma:plan-dup"] = (existingJobId, existingCaseId);

        using var customFactory = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IOutboundSyncDispatcher>();
                services.RemoveAll<IOrbitServiceNowGateway>();
                services.AddSingleton<IOutboundSyncDispatcher>(spyDispatcher);
                services.AddSingleton<IOrbitServiceNowGateway>(fakeGateway);
            });
        });

        var c = customFactory.CreateClient();
        c.DefaultRequestHeaders.Add("X-Dashboard", "1");
        c.DefaultRequestHeaders.Add("X-Dev-Role", Roles.Consultant);

        var res = await c.PostAsJsonAsync("/api/engagement/plan-case", new
        {
            id = "contoso-pharma",
            entryId = "plan-dup",
            name = "Contoso Pharma",
            title = "Retry action item"
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var json = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)json!["ok"]);
        Assert.True((bool?)json["queued"]);
        Assert.True((bool?)json["deduplicated"]);
        Assert.Equal(existingJobId.ToString(), (string?)json["jobId"]);
        Assert.Equal(existingCaseId.ToString(), (string?)json["caseId"]);
        Assert.Equal(0, fakeGateway.CreatedCasesCount);
        Assert.Empty(spyDispatcher.Requests);
    }

    [Fact]
    public async Task PostgresOrbitReadModel_overlays_live_checks_signals_and_metrics_onto_tech_and_state()
    {
        var c = Client();
        var tech = await c.GetFromJsonAsync<JsonObject>("/api/tech");
        var state = await c.GetFromJsonAsync<JsonObject>("/api/state");
        Assert.NotNull(tech);
        Assert.NotNull(state);

        var accountId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var accounts = new List<SharedAccount>
        {
            new() { Id = accountId, Name = "Contoso Pharma", IsActive = true }
        };
        var identifiers = new List<SharedAccountIdentifier>
        {
            new()
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                IdentifierType = "orbit_legacy_key",
                IdentifierValue = "atlas:contoso-pharma",
                MappingStatus = "Mapped"
            },
            new()
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                IdentifierType = "snow_atlas_slug",
                IdentifierValue = "contoso-pharma",
                MappingStatus = "Mapped"
            }
        };
        var checks = new List<OrbitPlatformCheck>
        {
            new()
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                SourcePlatform = "SnowAtlas",
                Status = "Warning",
                CheckedAt = now,
                StaleDeviceCount = 150,
                QuarantineCount = 12
            }
        };
        var openSignals = new List<OrbitSignal>
        {
            new()
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                SignalKey = "inventory",
                Severity = "Red",
                Status = "Open",
                Title = "150 devices stale in Snow Atlas",
                RecommendedAction = "Investigate Snow agent heartbeat",
                DetectedAt = now
            }
        };
        var metrics = new List<OrbitAccountMetricDaily>
        {
            new()
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                MetricDate = DateOnly.FromDateTime(now.UtcDateTime),
                SourcePlatform = "SnowAtlas",
                TotalDeviceCount = 1000,
                ActiveDeviceCount = 850,
                StaleDeviceCount = 150,
                TechHealthScore = 62m
            }
        };
        var connections = new List<SharedPlatformConnection>
        {
            new()
            {
                Id = Guid.NewGuid(),
                PlatformType = "ServiceNow",
                ConnectionName = "Prod SN",
                BaseUrl = "https://softcat.service-now.com",
                IsEnabled = true
            }
        };

        PostgresOrbitReadModel.ApplyLiveTelemetryOverlay("tech", tech!, accounts, identifiers, checks, openSignals, metrics, connections, now);
        var contosoScore = tech!["scores"]!["atlas:contoso-pharma"]!.AsObject();
        Assert.Equal(62, (int?)contosoScore["score"]);
        Assert.Equal("amber", (string?)contosoScore["band"]);
        Assert.True((bool?)contosoScore["live"]);
        Assert.Equal(1000, (int?)contosoScore["totalDevices"]);
        Assert.Equal(850, (int?)contosoScore["activeDevices"]);
        Assert.Equal(150, (int?)contosoScore["staleDevices"]);
        Assert.Single(contosoScore["issues"]!.AsArray());
        Assert.Equal("150 devices stale in Snow Atlas", (string?)contosoScore["issues"]![0]!["text"]);

        PostgresOrbitReadModel.ApplyLiveTelemetryOverlay("state", state!, accounts, identifiers, checks, openSignals, metrics, connections, now);
        Assert.Equal("connected", (string?)state!["sn"]!["status"]);
        Assert.Equal("https://softcat.service-now.com", (string?)state["sn"]!["instance"]);
        var tenant = state["atlas"]!["tenants"]!.AsArray().OfType<JsonObject>().First(t => (string?)t["id"] == "contoso-pharma");
        Assert.Equal(1000, (int?)tenant["total"]);
        Assert.Equal(850, (int?)tenant["recent"]);
        Assert.Equal(150, (int?)tenant["stale"]);
        Assert.Equal("late", (string?)tenant["status"]);
        Assert.Contains(state["events"]!.AsArray().OfType<JsonObject>(), e => ((string?)e["title"] ?? "").Contains("150 devices stale in Snow Atlas"));
    }

    [Fact]
    public void OrbitApi_has_zero_reference_to_Connectors_assembly()
    {
        var referenced = typeof(Program).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name)
            .ToList();
        Assert.DoesNotContain("SamSyncOrbit.Connectors", referenced);
    }

    private sealed class SpyConnectorDataQueryService : IConnectorDataQueryService
    {
        public ConnectorDataQuery? LastQuery { get; private set; }

        public Task<ConnectorDataPageResult> QueryAsync(ConnectorDataQuery query, CancellationToken ct = default)
        {
            LastQuery = query;
            return Task.FromResult(new ConnectorDataPageResult(
                Total: 1,
                Limit: query.Limit,
                Offset: query.Offset,
                Items: [new { id = Guid.NewGuid(), externalId = "ext-1", platformType = "SnowAtlas" }]));
        }
    }

    private sealed class SpyOutboundSyncDispatcher : IOutboundSyncDispatcher
    {
        public List<OutboundSyncJobRequest> Requests { get; } = [];

        public Task<Guid> EnqueueAsync(OutboundSyncJobRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return Task.FromResult(Guid.NewGuid());
        }
    }

    private sealed class FakeOrbitServiceNowGateway(Guid? activeConnectionId) : IOrbitServiceNowGateway
    {
        public Dictionary<string, (Guid JobId, Guid EntityId)> ExistingJobs { get; } = new(StringComparer.Ordinal);
        public int CreatedCasesCount { get; private set; }

        public Task<Guid?> FindActiveConnectionIdAsync(Guid? accountId, CancellationToken ct = default)
            => Task.FromResult(activeConnectionId);

        public Task<Guid?> ResolveAccountIdAsync(string? key, string? name, CancellationToken ct = default)
            => Task.FromResult<Guid?>(null);

        public Task<(Guid JobId, Guid EntityId)?> FindExistingOutboundJobAsync(string idempotencyKey, CancellationToken ct = default)
            => Task.FromResult(ExistingJobs.TryGetValue(idempotencyKey, out var hit) ? ((Guid, Guid)?)hit : null);

        public Task<Guid> CreateLocalCaseAsync(
            Guid? accountId,
            string shortDescription,
            string description,
            string priority,
            OrbitActor actor,
            CancellationToken ct = default)
        {
            CreatedCasesCount++;
            return Task.FromResult(Guid.NewGuid());
        }
    }
}
