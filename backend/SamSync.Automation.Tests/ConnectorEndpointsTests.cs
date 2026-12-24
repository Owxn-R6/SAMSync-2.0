using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

public sealed class ConnectorEndpointsTests
{
    [Fact]
    public async Task InternalKeyMiddleware_EnforcesXInternalKeyAcrossAllConnectorEndpoints()
    {
        const string expectedKey = "super-internal-key-123";
        using var factory = new AutomationTestHostFactory(
            _ => AutomationTestHostFactory.JsonResponse(new { result = Array.Empty<object>() }),
            internalKey: expectedKey);

        var client = factory.CreateClient();

        // /health remains open
        var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        // Issue #38: so do the Container Apps probes, which say nothing but "up"
        foreach (var probe in new[] { "/health/live", "/health/ready" })
        {
            var res = await client.GetAsync(probe);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("up", await res.Content.ReadAsStringAsync());
        }
        // ...and nothing else under /health gets past the key
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/health/anything")).StatusCode);

        var endpoints = new[]
        {
            $"/api/connectors/{Guid.NewGuid()}/test",
            "/api/connectors/test-draft",
            "/api/connectors/test-all",
            $"/api/connectors/{Guid.NewGuid()}/poll",
            $"/api/connectors/datasets/{Guid.NewGuid()}/poll",
            "/api/connectors/poll-due",
            "/api/connectors/outbound/process"
        };

        foreach (var path in endpoints)
        {
            var missing = await client.PostAsync(path, null);
            Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

            using var wrongReq = new HttpRequestMessage(HttpMethod.Post, path);
            wrongReq.Headers.Add("X-Internal-Key", "wrong-key");
            var wrong = await client.SendAsync(wrongReq);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var authedReq = new HttpRequestMessage(HttpMethod.Post, "/api/connectors/test-all");
        authedReq.Headers.Add("X-Internal-Key", expectedKey);
        var authedRes = await client.SendAsync(authedReq);
        Assert.Equal(HttpStatusCode.OK, authedRes.StatusCode);
    }

    [Fact]
    public async Task ForceTest_BypassesOpenCircuit_AndResetsCircuitOnSuccess()
    {
        var connId = Guid.NewGuid();
        using var factory = new AutomationTestHostFactory(req =>
        {
            if (req.RequestUri!.PathAndQuery.StartsWith("/api/now/table/sys_user", StringComparison.Ordinal))
            {
                return AutomationTestHostFactory.JsonResponse(new { result = new[] { new { sys_id = "usr-1" } } });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId,
                PlatformType = "ServiceNow",
                ConnectionName = "Prod ServiceNow",
                BaseUrl = "https://demo.service-now.com",
                AuthMode = "BearerToken",
                IsEnabled = true,
                CircuitState = "Open",
                ConsecutiveFailures = 6,
                CircuitOpenedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
                LastError = "Previous timeout"
            });
            await db.SaveChangesAsync();
            await secretStore.SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "sn-token-abc"), null);
        }

        var client = factory.CreateClient();
        var res = await client.PostAsJsonAsync($"/api/connectors/{connId}/test", new { triggeredBy = "admin@softcat.com" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)body!["succeeded"]);
        Assert.Equal("Succeeded", (string?)body["status"]);
        Assert.Equal("Closed", (string?)body["circuitState"]);
        Assert.Equal(0, (int?)body["consecutiveFailures"]);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var conn = await verifyDb.PlatformConnections.FirstAsync(c => c.Id == connId);
        Assert.Equal("Closed", conn.CircuitState);
        Assert.Equal(0, conn.ConsecutiveFailures);
        Assert.Null(conn.CircuitOpenedAt);
        Assert.Null(conn.LastError);
        Assert.Equal("Succeeded", conn.LastTestStatus);

        var log = await verifyDb.ConnectorTestLogs.FirstAsync(l => l.ConnectionId == connId);
        Assert.Equal("Saved", log.TestMode);
        Assert.Equal("Succeeded", log.Status);
        Assert.Equal("admin@softcat.com", log.TriggeredBy);
    }

    [Fact]
    public async Task TestDraft_EnforcesSsrfAndDoesNotPersistSecrets()
    {
        using var factory = new AutomationTestHostFactory(req =>
        {
            if (req.RequestUri!.PathAndQuery.StartsWith("/api/health", StringComparison.Ordinal))
            {
                return AutomationTestHostFactory.JsonResponse(new { items = Array.Empty<object>() });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = factory.CreateClient();

        // SSRF blocked target (Azure IMDS)
        var ssrfRes = await client.PostAsJsonAsync("/api/connectors/test-draft", new
        {
            platformType = "CustomRest",
            baseUrl = "https://169.254.169.254",
            authMode = "BearerToken",
            credentials = new { bearerToken = "draft-secret-xyz" }
        });
        Assert.Equal(HttpStatusCode.OK, ssrfRes.StatusCode);
        var ssrfBody = await ssrfRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.False((bool?)ssrfBody!["succeeded"]);
        Assert.True((bool?)ssrfBody["blockedBySsrf"]);
        Assert.Equal("Blocked", (string?)ssrfBody["status"]);

        // Valid HTTPS draft succeeds without saving to platform_connections or connection_secrets
        var okRes = await client.PostAsJsonAsync("/api/connectors/test-draft", new
        {
            platformType = "CustomRest",
            baseUrl = "https://atlas.example.com",
            authMode = "BearerToken",
            credentials = new { bearerToken = "draft-secret-xyz" }
        });
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);
        var okBody = await okRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)okBody!["succeeded"]);
        Assert.Equal("Draft", (string?)okBody["testMode"]);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.Empty(db.PlatformConnections);
        Assert.Empty(db.ConnectionSecrets);
    }

    [Fact]
    public async Task TestAll_ExecutesAcrossMultipleConnectionsWithParallelScopes()
    {
        var calls = 0;
        using var factory = new AutomationTestHostFactory(req =>
        {
            Interlocked.Increment(ref calls);
            if (req.RequestUri!.PathAndQuery.StartsWith("/api/health", StringComparison.Ordinal))
            {
                return AutomationTestHostFactory.JsonResponse(new { items = Array.Empty<object>() });
            }
            if (req.RequestUri!.PathAndQuery.StartsWith("/api/customers", StringComparison.Ordinal))
            {
                return AutomationTestHostFactory.JsonResponse(new { items = Array.Empty<object>() });
            }
            return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("upstream boom") };
        });

        var disabledId = Guid.NewGuid();
        var openRecoveredId = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();

            for (var i = 0; i < 6; i++)
            {
                var id = i == 0 ? openRecoveredId : Guid.NewGuid();
                db.PlatformConnections.Add(new SharedPlatformConnection
                {
                    Id = id,
                    PlatformType = i % 2 == 0 ? "CustomRest" : "SnowSLM",
                    ConnectionName = $"Conn-{i}",
                    BaseUrl = $"https://conn{i}.example.com",
                    AuthMode = "BearerToken",
                    IsEnabled = true,
                    CircuitState = i == 0 ? "Open" : "Closed",
                    ConsecutiveFailures = i == 0 ? 5 : 0
                });
                await secretStore.SaveAsync(id, null, new ConnectorCredentials(BearerToken: $"tok-{i}"), null);
            }

            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = disabledId,
                PlatformType = "ServiceNow",
                ConnectionName = "Disabled-Conn",
                BaseUrl = "https://disabled.example.com",
                AuthMode = "BearerToken",
                IsEnabled = false
            });

            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();
        var res = await client.PostAsync("/api/connectors/test-all", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(6, (int?)body!["total"]);
        Assert.Equal(6, (int?)body["succeeded"]);
        Assert.Equal(0, (int?)body["failed"]);
        Assert.Equal(6, calls);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var logs = await verifyDb.ConnectorTestLogs.ToListAsync();
        Assert.Equal(6, logs.Count);
        Assert.All(logs, l => Assert.Equal("ForceAll", l.TestMode));
        Assert.DoesNotContain(logs, l => l.ConnectionId == disabledId);

        var recovered = await verifyDb.PlatformConnections.FirstAsync(c => c.Id == openRecoveredId);
        Assert.Equal("Closed", recovered.CircuitState);
        Assert.Equal(0, recovered.ConsecutiveFailures);
    }

    [Fact]
    public async Task CircuitBreaker_TripsAtFiveFailures_PublishesOutbox_AndScrubsSecrets()
    {
        const string secretVal = "top-secret-password-9988";
        var connId = Guid.NewGuid();

        using var factory = new AutomationTestHostFactory(_ =>
            new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent($"Auth failed for Bearer {secretVal} at ?api_key={secretVal}")
            });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId,
                PlatformType = "ServiceNow",
                ConnectionName = "Failing SN",
                BaseUrl = "https://failing.service-now.com",
                AuthMode = "BearerToken",
                RateLimitRpm = 600,
                IsEnabled = true
            });
            await db.SaveChangesAsync();
            await secretStore.SaveAsync(connId, null, new ConnectorCredentials(BearerToken: secretVal), null);
        }

        var client = factory.CreateClient();

        for (var i = 1; i <= 4; i++)
        {
            var r = await client.PostAsync($"/api/connectors/{connId}/test", null);
            var b = await r.Content.ReadFromJsonAsync<JsonObject>();
            Assert.Equal("Closed", (string?)b!["circuitState"]);
            Assert.Equal(i, (int?)b["consecutiveFailures"]);
        }

        // 5th consecutive failure opens the circuit
        var fifth = await client.PostAsync($"/api/connectors/{connId}/test", null);
        var fifthBody = await fifth.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Open", (string?)fifthBody!["circuitState"]);
        Assert.Equal(5, (int?)fifthBody["consecutiveFailures"]);
        Assert.DoesNotContain(secretVal, (string?)fifthBody["message"] ?? string.Empty);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();

        var conn = await verifyDb.PlatformConnections.FirstAsync(c => c.Id == connId);
        Assert.Equal("Open", conn.CircuitState);
        Assert.NotNull(conn.CircuitOpenedAt);
        Assert.DoesNotContain(secretVal, conn.LastError ?? string.Empty);

        var logs = await verifyDb.ConnectorTestLogs.Where(l => l.ConnectionId == connId).ToListAsync();
        Assert.Equal(5, logs.Count);
        Assert.All(logs, l => Assert.DoesNotContain(secretVal, l.Message ?? string.Empty));

        var outbox = await verifyDb.OutboxEvents.Where(e => e.EventType == "automation.connector.circuit_opened").ToListAsync();
        Assert.Single(outbox);
        Assert.Equal("automation", outbox[0].SourceApp);
        Assert.DoesNotContain(secretVal, outbox[0].PayloadJson);

        var audit = await verifyDb.AuditLogs.Where(a => a.Action == "PlatformConnectionCircuitOpened").ToListAsync();
        Assert.Single(audit);
        Assert.Equal("automation", audit[0].SourceApp);
        Assert.DoesNotContain(secretVal, audit[0].DiffJson);
    }

    [Fact]
    public async Task RateLimiter_EnforcesPerConnectionRpm_WithoutTrippingCircuit()
    {
        var connId = Guid.NewGuid();
        using var factory = new AutomationTestHostFactory(_ =>
            AutomationTestHostFactory.JsonResponse(new { items = Array.Empty<object>() }));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId,
                PlatformType = "CustomRest",
                ConnectionName = "RateLimited REST",
                BaseUrl = "https://atlas.example.com",
                AuthMode = "BearerToken",
                RateLimitRpm = 2,
                IsEnabled = true
            });
            await db.SaveChangesAsync();
            await secretStore.SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "tok"), null);
        }

        var client = factory.CreateClient();

        var first = await (await client.PostAsync($"/api/connectors/{connId}/test", null)).Content.ReadFromJsonAsync<JsonObject>();
        var second = await (await client.PostAsync($"/api/connectors/{connId}/test", null)).Content.ReadFromJsonAsync<JsonObject>();
        var third = await (await client.PostAsync($"/api/connectors/{connId}/test", null)).Content.ReadFromJsonAsync<JsonObject>();

        Assert.True((bool?)first!["succeeded"]);
        Assert.True((bool?)second!["succeeded"]);
        Assert.False((bool?)third!["succeeded"]);
        Assert.True((bool?)third["rateLimited"]);
        Assert.Equal(429, (int?)third["httpStatusCode"]);
        Assert.Equal("Blocked", (string?)third["status"]);
        Assert.Equal("Closed", (string?)third["circuitState"]);
        Assert.Equal(0, (int?)third["consecutiveFailures"]);
    }

    [Fact]
    public async Task PollDueAndDatasetPoll_SkipsOpenCircuits_AndPollsDueDatasets()
    {
        var openConnId = Guid.NewGuid();
        var dueConnId = Guid.NewGuid();
        var openDsId = Guid.NewGuid();
        var dueDsId = Guid.NewGuid();
        var notDueDsId = Guid.NewGuid();
        var accountId = Guid.NewGuid();

        using var factory = new AutomationTestHostFactory(req =>
        {
            if (req.RequestUri!.PathAndQuery.StartsWith("/api/now/table/sn_customerservice_case", StringComparison.Ordinal))
            {
                return AutomationTestHostFactory.JsonResponse(new
                {
                    result = new[]
                    {
                        new
                        {
                            sys_id = "case-sys-101",
                            number = "CS00101",
                            short_description = "Polled case",
                            state = "Open",
                            active = true,
                            sys_updated_on = "2026-12-14 12:00:00"
                        }
                    }
                });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();

            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Ltd", IsActive = true });
            db.PlatformConnections.AddRange(
                new SharedPlatformConnection
                {
                    Id = openConnId,
                    AccountId = accountId,
                    PlatformType = "ServiceNow",
                    ConnectionName = "Open Circuit SN",
                    BaseUrl = "https://open.service-now.com",
                    AuthMode = "BearerToken",
                    CircuitState = "Open",
                    IsEnabled = true
                },
                new SharedPlatformConnection
                {
                    Id = dueConnId,
                    AccountId = accountId,
                    PlatformType = "ServiceNow",
                    ConnectionName = "Healthy SN",
                    BaseUrl = "https://healthy.service-now.com",
                    AuthMode = "BearerToken",
                    CircuitState = "Closed",
                    IsEnabled = true
                });

            db.ConnectionDatasets.AddRange(
                new SharedConnectionDataset
                {
                    Id = openDsId,
                    ConnectionId = openConnId,
                    DatasetKey = "cases",
                    DisplayName = "Open Cases",
                    Direction = "Bidirectional",
                    TargetSchema = "shared",
                    TargetTable = "cases",
                    PollingIntervalMinutes = 5,
                    IsEnabled = true,
                    LastPolledAt = null
                },
                new SharedConnectionDataset
                {
                    Id = dueDsId,
                    ConnectionId = dueConnId,
                    DatasetKey = "cases",
                    DisplayName = "Due Cases",
                    Direction = "Bidirectional",
                    TargetSchema = "shared",
                    TargetTable = "cases",
                    PollingIntervalMinutes = 15,
                    IsEnabled = true,
                    LastPolledAt = DateTimeOffset.UtcNow.AddMinutes(-20)
                },
                new SharedConnectionDataset
                {
                    Id = notDueDsId,
                    ConnectionId = dueConnId,
                    DatasetKey = "accounts",
                    DisplayName = "Fresh Accounts",
                    Direction = "Inbound",
                    TargetSchema = "shared",
                    TargetTable = "accounts",
                    PollingIntervalMinutes = 60,
                    IsEnabled = true,
                    LastPolledAt = DateTimeOffset.UtcNow.AddMinutes(-5)
                });

            await db.SaveChangesAsync();
            await secretStore.SaveAsync(dueConnId, null, new ConnectorCredentials(BearerToken: "sn-tok"), null);
        }

        var client = factory.CreateClient();

        // poll-due skips Open circuit (Blocked), skips not-due dataset, and polls dueDsId
        var pollDueRes = await client.PostAsync("/api/connectors/poll-due", null);
        Assert.Equal(HttpStatusCode.OK, pollDueRes.StatusCode);

        var body = await pollDueRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(2, (int?)body!["dueDatasetCount"]);
        Assert.Equal(1, (int?)body["succeededCount"]);
        Assert.Equal(1, (int?)body["blockedCount"]);

        // Single dataset poll + connection poll also work cleanly
        var dsPollRes = await client.PostAsync($"/api/connectors/datasets/{dueDsId}/poll", null);
        Assert.Equal(HttpStatusCode.OK, dsPollRes.StatusCode);
        var dsBody = await dsPollRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)dsBody!["succeeded"]);
        Assert.Equal(1, (int?)dsBody["unchangedCount"]); // same payload hash -> idempotent!

        var connPollRes = await client.PostAsync($"/api/connectors/{dueConnId}/poll", null);
        Assert.Equal(HttpStatusCode.OK, connPollRes.StatusCode);
        var connBody = await connPollRes.Content.ReadFromJsonAsync<JsonObject>();
        // Accounts are read from the cases out (ServiceNowCaseScope): this case names no account, so nothing is asked of
        // ServiceNow (the mock's /accounts 404 is never hit) and the whole connection poll succeeds.
        Assert.True((bool?)connBody!["succeeded"]);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var cases = await verifyDb.Cases.Where(c => c.ServicenowCaseId == "case-sys-101").ToListAsync();
        Assert.Single(cases);
        Assert.Equal("CS00101", cases[0].CaseNumber);
        Assert.False(cases[0].IsVendorCase);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero), cases[0].ServicenowUpdatedAt);
    }

    // Issue #468: a case stored before contact_type was read is re-read by sys_id (GET only) and gets its "raised via"
    [Fact]
    public async Task CasesPoll_ReReadsUnknownCasesStoredWithoutContactType_Once()
    {
        var connId = Guid.NewGuid();
        var dsId = Guid.NewGuid();
        var requests = new List<HttpRequestMessage>();
        using var factory = new AutomationTestHostFactory(req =>
        {
            requests.Add(req);
            var query = Uri.UnescapeDataString(req.RequestUri!.Query);
            return AutomationTestHostFactory.JsonResponse(query.Contains("sys_idINold-1", StringComparison.Ordinal)
                ? new { result = new object[] { new { sys_id = "old-1", number = "CS00900", contact_type = new { value = "web", display_value = "Web" }, sys_updated_on = "2025-01-01 10:00:00" } } }
                : new { result = Array.Empty<object>() });
        });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId, PlatformType = "ServiceNow", ConnectionName = "SN", BaseUrl = "https://example.service-now.com",
                AuthMode = "BearerToken", IsEnabled = true, CircuitState = "Closed"
            });
            db.ConnectionDatasets.Add(new SharedConnectionDataset
            {
                Id = dsId, ConnectionId = connId, DatasetKey = "cases", DisplayName = "Cases", Direction = "Inbound",
                TargetSchema = "shared", TargetTable = "cases", IsEnabled = true, LastWatermark = "2026-12-20 00:00:00"
            });
            db.ConnectorRecords.Add(new SharedConnectorRecord
            {
                Id = Guid.NewGuid(), ConnectionId = connId, DatasetId = dsId, PlatformType = "ServiceNow", DatasetKey = "cases",
                ExternalId = "old-1", PayloadJson = """{"sys_id":"old-1","number":"CS00900"}""", PayloadSha256 = "old"
            });
            db.Cases.Add(new SharedCase { Id = Guid.NewGuid(), CaseNumber = "CS00900", CaseSource = "ServiceNow", ServicenowCaseId = "old-1", State = "Open" });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>().SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "sn-tok"), null);
        }

        var client = factory.CreateClient();
        var first = await (await client.PostAsync($"/api/connectors/datasets/{dsId}/poll", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)first!["succeeded"]);
        Assert.Equal("2026-12-20 00:00:00", (string?)first["nextWatermark"]);  // the old case never moves the watermark
        Assert.Equal(2, requests.Count);

        await client.PostAsync($"/api/connectors/datasets/{dsId}/poll", null);
        Assert.Equal(3, requests.Count);  // read once: the second poll asks only for what changed
        Assert.All(requests, r => Assert.Equal(HttpMethod.Get, r.Method));

        using var verify = factory.Services.CreateScope();
        var c = await verify.ServiceProvider.GetRequiredService<PlatformDbContext>().Cases.SingleAsync(x => x.ServicenowCaseId == "old-1");
        Assert.Equal(CaseOrigin.ServiceNowCustomer, c.RaisedVia);
    }

    // Issue #474: a case ServiceNow no longer returns (deleted, or not visible to us) is asked for twice, then given up on
    [Fact]
    public async Task CasesPoll_StopsReReadingACaseServiceNowDoesNotReturn_AfterTwoTries()
    {
        var connId = Guid.NewGuid();
        var dsId = Guid.NewGuid();
        var requests = new List<HttpRequestMessage>();
        using var factory = new AutomationTestHostFactory(req =>
        {
            requests.Add(req);
            return AutomationTestHostFactory.JsonResponse(new { result = Array.Empty<object>() });
        });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId, PlatformType = "ServiceNow", ConnectionName = "SN", BaseUrl = "https://example.service-now.com",
                AuthMode = "BearerToken", IsEnabled = true, CircuitState = "Closed"
            });
            db.ConnectionDatasets.Add(new SharedConnectionDataset
            {
                Id = dsId, ConnectionId = connId, DatasetKey = "cases", DisplayName = "Cases", Direction = "Inbound",
                TargetSchema = "shared", TargetTable = "cases", IsEnabled = true, LastWatermark = "2026-12-20 00:00:00"
            });
            db.ConnectorRecords.Add(new SharedConnectorRecord
            {
                Id = Guid.NewGuid(), ConnectionId = connId, DatasetId = dsId, PlatformType = "ServiceNow", DatasetKey = "cases",
                ExternalId = "gone-1", PayloadJson = """{"sys_id":"gone-1","number":"CS00901"}""", PayloadSha256 = "old"
            });
            db.Cases.Add(new SharedCase { Id = Guid.NewGuid(), CaseNumber = "CS00901", CaseSource = "ServiceNow", ServicenowCaseId = "gone-1", State = "Open" });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>().SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "sn-tok"), null);
        }

        var client = factory.CreateClient();
        for (var i = 0; i < 4; i++)
            Assert.True((bool?)(await (await client.PostAsync($"/api/connectors/datasets/{dsId}/poll", null)).Content.ReadFromJsonAsync<JsonObject>())!["succeeded"]);

        // 4 polls, plus the re-read on the first two only
        Assert.Equal(2, requests.Count(r => Uri.UnescapeDataString(r.RequestUri!.Query).Contains("sys_idINgone-1", StringComparison.Ordinal)));
        Assert.Equal(6, requests.Count);
        Assert.All(requests, r => Assert.Equal(HttpMethod.Get, r.Method));

        using var verify = factory.Services.CreateScope();
        var stored = await verify.ServiceProvider.GetRequiredService<PlatformDbContext>().ConnectorRecords.SingleAsync(r => r.ExternalId == "gone-1");
        Assert.Equal("old", stored.PayloadSha256);
        Assert.Contains("\"number\":\"CS00901\"", stored.PayloadJson);
    }

    [Fact]
    public async Task OutboundProcess_NeverSendsToServiceNow()
    {
        var connId = Guid.NewGuid();
        var calls = 0;
        using var factory = new AutomationTestHostFactory(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, serviceNowSending: false);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId, PlatformType = "ServiceNow", ConnectionName = "SN",
                BaseUrl = "https://never.service-now.com", AuthMode = "BearerToken", IsEnabled = true
            });
            db.OutboundSyncJobs.Add(new PlatformOutboundSyncJob
            {
                Id = Guid.NewGuid(), ConnectionId = connId, SourceApp = "samsync", EntityTable = "shared.cases",
                EntityId = Guid.NewGuid(), Operation = "Create", IdempotencyKey = "k-off",
                PayloadJson = "{}", Status = "Pending", NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(-5)
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var response = await client.PostAsync("/api/connectors/outbound/process", null);
        response.EnsureSuccessStatusCode();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var job = await db.OutboundSyncJobs.SingleAsync();
            Assert.Equal("NotSent", job.Status);
            Assert.Equal(0, job.RetryCount);
            Assert.Equal(0, (await db.PlatformConnections.SingleAsync()).ConsecutiveFailures);
        }
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task OutboundProcess_HandlesCreateWriteBack_RetryBackoff_AndDeadLetter()
    {
        var connOkId = Guid.NewGuid();
        var connFailId = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var jobOkId = Guid.NewGuid();
        var jobRetryId = Guid.NewGuid();
        var jobDeadId = Guid.NewGuid();
        var jobFutureId = Guid.NewGuid();

        using var factory = new AutomationTestHostFactory(req =>
        {
            if (req.RequestUri!.Host.StartsWith("ok.", StringComparison.OrdinalIgnoreCase) &&
                req.Method == HttpMethod.Post)
            {
                return AutomationTestHostFactory.JsonResponse(new
                {
                    result = new
                    {
                        sys_id = "sn-created-777",
                        number = "CS00777"
                    }
                });
            }

            return new HttpResponseMessage(HttpStatusCode.BadGateway)
            {
                Content = new StringContent("ServiceNow upstream error Bearer secret-abc")
            };
        });

        var now = DateTimeOffset.UtcNow;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();

            db.PlatformConnections.AddRange(
                new SharedPlatformConnection
                {
                    Id = connOkId,
                    PlatformType = "ServiceNow",
                    ConnectionName = "OK SN",
                    BaseUrl = "https://ok.service-now.com",
                    AuthMode = "BearerToken",
                    IsEnabled = true
                },
                new SharedPlatformConnection
                {
                    Id = connFailId,
                    PlatformType = "ServiceNow",
                    ConnectionName = "Fail SN",
                    BaseUrl = "https://fail.service-now.com",
                    AuthMode = "BearerToken",
                    IsEnabled = true
                });

            db.Cases.Add(new SharedCase
            {
                Id = caseId,
                CaseSource = "ServiceNow",
                ShortDescription = "New case from Orbit",
                State = "Open"
            });

            db.OutboundSyncJobs.AddRange(
                new PlatformOutboundSyncJob
                {
                    Id = jobOkId,
                    ConnectionId = connOkId,
                    SourceApp = "orbit",
                    EntityTable = "shared.cases",
                    EntityId = caseId,
                    Operation = "Create",
                    IdempotencyKey = "k-ok",
                    PayloadJson = """{"short_description":"New case from Orbit"}""",
                    Status = "Pending",
                    NextAttemptAt = now.AddSeconds(-5)
                },
                new PlatformOutboundSyncJob
                {
                    Id = jobRetryId,
                    ConnectionId = connFailId,
                    SourceApp = "samsync",
                    EntityTable = "shared.cases",
                    EntityId = Guid.NewGuid(),
                    Operation = "Create",
                    IdempotencyKey = "k-retry",
                    PayloadJson = """{"short_description":"Retry test"}""",
                    Status = "Pending",
                    RetryCount = 0,
                    MaxRetries = 5,
                    NextAttemptAt = now.AddSeconds(-5)
                },
                new PlatformOutboundSyncJob
                {
                    Id = jobDeadId,
                    ConnectionId = connFailId,
                    SourceApp = "samsync",
                    EntityTable = "shared.cases",
                    EntityId = Guid.NewGuid(),
                    Operation = "Create",
                    IdempotencyKey = "k-dead",
                    PayloadJson = """{"short_description":"DeadLetter test"}""",
                    Status = "Failed",
                    RetryCount = 4,
                    MaxRetries = 5,
                    NextAttemptAt = now.AddSeconds(-5)
                },
                new PlatformOutboundSyncJob
                {
                    Id = jobFutureId,
                    ConnectionId = connOkId,
                    SourceApp = "orbit",
                    EntityTable = "shared.cases",
                    EntityId = Guid.NewGuid(),
                    Operation = "Create",
                    IdempotencyKey = "k-future",
                    PayloadJson = """{"short_description":"Future"}""",
                    Status = "Pending",
                    NextAttemptAt = now.AddMinutes(10)
                });

            await db.SaveChangesAsync();
            await secretStore.SaveAsync(connOkId, null, new ConnectorCredentials(BearerToken: "tok-ok"), null);
            await secretStore.SaveAsync(connFailId, null, new ConnectorCredentials(BearerToken: "secret-abc"), null);
        }

        var client = factory.CreateClient();
        var res = await client.PostAsync("/api/connectors/outbound/process", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(3, (int?)body!["claimedCount"]);
        Assert.Equal(1, (int?)body["succeededCount"]);
        Assert.Equal(1, (int?)body["failedCount"]);
        Assert.Equal(1, (int?)body["deadLetterCount"]);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();

        var okJob = await verifyDb.OutboundSyncJobs.FirstAsync(j => j.Id == jobOkId);
        Assert.Equal("Succeeded", okJob.Status);
        Assert.Equal("sn-created-777", okJob.ExternalId);
        Assert.NotNull(okJob.ProcessedAt);

        var updatedCase = await verifyDb.Cases.FirstAsync(c => c.Id == caseId);
        Assert.Equal("sn-created-777", updatedCase.ServicenowCaseId);
        Assert.Equal("CS00777", updatedCase.CaseNumber);

        var retryJob = await verifyDb.OutboundSyncJobs.FirstAsync(j => j.Id == jobRetryId);
        Assert.Equal("Failed", retryJob.Status);
        Assert.Equal(1, retryJob.RetryCount);
        Assert.True(retryJob.NextAttemptAt > now.AddSeconds(10));
        Assert.DoesNotContain("secret-abc", retryJob.LastError ?? string.Empty);

        var deadJob = await verifyDb.OutboundSyncJobs.FirstAsync(j => j.Id == jobDeadId);
        Assert.Equal("DeadLetter", deadJob.Status);
        Assert.Equal(5, deadJob.RetryCount);
        Assert.NotNull(deadJob.ProcessedAt);

        var futureJob = await verifyDb.OutboundSyncJobs.FirstAsync(j => j.Id == jobFutureId);
        Assert.Equal("Pending", futureJob.Status);
    }

    [Fact]
    public async Task OutboundProcess_CoercesPreExistingServicenowCaseIdToPatch_ForUpdateWithoutExternalIdAndDuplicateCreate()
    {
        var connId = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var jobUpdateNullExtId = Guid.NewGuid();
        var jobDuplicateCreate = Guid.NewGuid();
        var observedRequests = new List<(HttpMethod Method, string Path)>();

        using var factory = new AutomationTestHostFactory(req =>
        {
            observedRequests.Add((req.Method, req.RequestUri!.PathAndQuery));
            if (req.Method == HttpMethod.Patch &&
                req.RequestUri.PathAndQuery == "/api/now/table/sn_customerservice_case/sn-existing-sys-999")
            {
                return AutomationTestHostFactory.JsonResponse(new
                {
                    result = new
                    {
                        sys_id = "sn-existing-sys-999",
                        number = "CS00999"
                    }
                });
            }

            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent($"Unexpected {req.Method} {req.RequestUri.PathAndQuery}")
            };
        });

        var now = DateTimeOffset.UtcNow;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();

            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId,
                PlatformType = "ServiceNow",
                ConnectionName = "SN Patch Test",
                BaseUrl = "https://patch.service-now.com",
                AuthMode = "BearerToken",
                IsEnabled = true
            });

            db.Cases.Add(new SharedCase
            {
                Id = caseId,
                CaseSource = "ServiceNow",
                ServicenowCaseId = "sn-existing-sys-999",
                CaseNumber = "CS00999",
                ShortDescription = "Existing case",
                State = "Open"
            });

            db.OutboundSyncJobs.AddRange(
                new PlatformOutboundSyncJob
                {
                    Id = jobUpdateNullExtId,
                    ConnectionId = connId,
                    SourceApp = "samsync",
                    EntityTable = "shared.cases",
                    EntityId = caseId,
                    Operation = "Update",
                    ExternalId = null, // queued before Create finished
                    IdempotencyKey = "k-upd-null",
                    PayloadJson = """{"short_description":"Updated text"}""",
                    Status = "Pending",
                    NextAttemptAt = now.AddSeconds(-10)
                },
                new PlatformOutboundSyncJob
                {
                    Id = jobDuplicateCreate,
                    ConnectionId = connId,
                    SourceApp = "orbit",
                    EntityTable = "shared.cases",
                    EntityId = caseId,
                    Operation = "Create", // duplicate Create
                    ExternalId = null,
                    IdempotencyKey = "k-dup-create",
                    PayloadJson = """{"short_description":"Duplicate create"}""",
                    Status = "Pending",
                    NextAttemptAt = now.AddSeconds(-5)
                });

            await db.SaveChangesAsync();
            await secretStore.SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "tok-patch"), null);
        }

        var client = factory.CreateClient();
        var res = await client.PostAsync("/api/connectors/outbound/process", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(2, (int?)body!["claimedCount"]);
        Assert.Equal(2, (int?)body["succeededCount"]);

        Assert.Equal(2, observedRequests.Count);
        Assert.All(observedRequests, r =>
        {
            Assert.Equal(HttpMethod.Patch, r.Method);
            Assert.Equal("/api/now/table/sn_customerservice_case/sn-existing-sys-999", r.Path);
        });

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var jobs = await verifyDb.OutboundSyncJobs.Where(j => j.EntityId == caseId).ToListAsync();
        Assert.All(jobs, j =>
        {
            Assert.Equal("Succeeded", j.Status);
            Assert.Equal("sn-existing-sys-999", j.ExternalId);
        });
    }

    [Fact]
    public async Task ScrubMessage_RedactsCustomHeaderSecrets_OnFailure()
    {
        const string customHeaderSecret = "custom-header-secret-774411";
        var connId = Guid.NewGuid();

        using var factory = new AutomationTestHostFactory(_ =>
            new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent($"Rejected header value {customHeaderSecret}")
            });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId,
                PlatformType = "CustomRest",
                ConnectionName = "Custom Header Conn",
                BaseUrl = "https://custom.example.com",
                AuthMode = "BearerToken",
                IsEnabled = true
            });
            await db.SaveChangesAsync();
            await secretStore.SaveAsync(connId, null, new ConnectorCredentials(
                BearerToken: "main-tok",
                CustomHeaders: new Dictionary<string, string> { ["X-Partner-Secret"] = customHeaderSecret }), null);
        }

        var client = factory.CreateClient();
        var res = await client.PostAsync($"/api/connectors/{connId}/test", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.False((bool?)body!["succeeded"]);
        Assert.DoesNotContain(customHeaderSecret, (string?)body["message"] ?? string.Empty);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var log = await verifyDb.ConnectorTestLogs.SingleAsync(l => l.ConnectionId == connId);
        Assert.DoesNotContain(customHeaderSecret, log.Message ?? string.Empty);
        Assert.Contains("[REDACTED]", log.Message ?? string.Empty);
    }
}
