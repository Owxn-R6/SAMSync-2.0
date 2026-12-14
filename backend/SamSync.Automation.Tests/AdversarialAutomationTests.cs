using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

public sealed class AdversarialAutomationTests
{
    [Fact]
    public async Task TestAll_ConcurrentMixedOutcomes_Across8Connections_ProducesAccurateCountsAndIsolatedDbWrites()
    {
        var ssrfConnId = Guid.NewGuid();
        var failConnId = Guid.NewGuid();
        var openConnId = Guid.NewGuid();
        var okCount = 0;

        using var factory = new AutomationTestHostFactory(req =>
        {
            var host = req.RequestUri!.Host;
            if (host.StartsWith("fail.", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("bad gateway") };
            }

            Interlocked.Increment(ref okCount);
            if (req.RequestUri.PathAndQuery.StartsWith("/api/now/table/sys_user", StringComparison.Ordinal))
            {
                return AutomationTestHostFactory.JsonResponse(new { result = new[] { new { sys_id = "u1" } } });
            }
            if (req.RequestUri.PathAndQuery.StartsWith("/api/v1/tenants", StringComparison.Ordinal))
            {
                return AutomationTestHostFactory.JsonResponse(new { items = Array.Empty<object>() });
            }
            return AutomationTestHostFactory.JsonResponse(new { items = Array.Empty<object>() });
        });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();

            for (var i = 0; i < 5; i++)
            {
                var id = Guid.NewGuid();
                db.PlatformConnections.Add(new SharedPlatformConnection
                {
                    Id = id,
                    PlatformType = i % 2 == 0 ? "SnowAtlas" : "SnowSLM",
                    ConnectionName = $"Healthy-{i}",
                    BaseUrl = $"https://ok{i}.example.com",
                    AuthMode = "BearerToken",
                    IsEnabled = true
                });
                await secretStore.SaveAsync(id, null, new ConnectorCredentials(BearerToken: $"tok-{i}"), null);
            }

            // Open circuit connection that recovers during Force Test All
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = openConnId,
                PlatformType = "ServiceNow",
                ConnectionName = "OpenRecover",
                BaseUrl = "https://recover.service-now.com",
                AuthMode = "BearerToken",
                IsEnabled = true,
                CircuitState = "Open",
                ConsecutiveFailures = 5
            });
            await secretStore.SaveAsync(openConnId, null, new ConnectorCredentials(BearerToken: "tok-open"), null);

            // Upstream failure connection
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = failConnId,
                PlatformType = "SnowAtlas",
                ConnectionName = "UpstreamFail",
                BaseUrl = "https://fail.example.com",
                AuthMode = "BearerToken",
                IsEnabled = true
            });
            await secretStore.SaveAsync(failConnId, null, new ConnectorCredentials(BearerToken: "tok-fail"), null);

            // SSRF blocked connection (IMDS IPv4-mapped IPv6)
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = ssrfConnId,
                PlatformType = "ServiceNow",
                ConnectionName = "SsrfBlocked",
                BaseUrl = "https://[::ffff:169.254.169.254]",
                AuthMode = "BearerToken",
                IsEnabled = true
            });
            await secretStore.SaveAsync(ssrfConnId, null, new ConnectorCredentials(BearerToken: "tok-ssrf"), null);

            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();
        var res = await client.PostAsync("/api/connectors/test-all", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(8, (int?)body!["total"]);
        Assert.Equal(6, (int?)body["succeeded"]);
        Assert.Equal(1, (int?)body["failed"]);
        Assert.Equal(1, (int?)body["blocked"]);
        Assert.Equal(6, okCount);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.Equal(8, await verifyDb.ConnectorTestLogs.CountAsync());
        var recovered = await verifyDb.PlatformConnections.FirstAsync(c => c.Id == openConnId);
        Assert.Equal("Closed", recovered.CircuitState);
        Assert.Equal(0, recovered.ConsecutiveFailures);
    }

    [Fact]
    public async Task CircuitBreaker_BlocksPollingAndOutboundAtFifthFailure_AvoidsDuplicateOutbox_AndRecoversOnForceTest()
    {
        var shouldFail = true;
        var connId = Guid.NewGuid();
        var dsId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var jobId = Guid.NewGuid();

        using var factory = new AutomationTestHostFactory(req =>
        {
            if (shouldFail)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("upstream down") };
            }

            if (req.RequestUri!.PathAndQuery.StartsWith("/api/now/table/sys_user", StringComparison.Ordinal))
            {
                return AutomationTestHostFactory.JsonResponse(new { result = new[] { new { sys_id = "u1" } } });
            }

            return AutomationTestHostFactory.JsonResponse(new
            {
                result = new[]
                {
                    new { sys_id = "case-1", number = "CS0001", short_description = "Recovered", state = "Open", sys_updated_on = "2026-12-14 12:00:00" }
                }
            });
        });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var secretStore = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();

            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId,
                AccountId = accountId,
                PlatformType = "ServiceNow",
                ConnectionName = "SN Breaker",
                BaseUrl = "https://breaker.service-now.com",
                AuthMode = "BearerToken",
                RateLimitRpm = 600,
                IsEnabled = true
            });
            db.ConnectionDatasets.Add(new SharedConnectionDataset
            {
                Id = dsId,
                ConnectionId = connId,
                DatasetKey = "cases",
                DisplayName = "Cases",
                Direction = "Bidirectional",
                TargetSchema = "shared",
                TargetTable = "cases",
                PollingIntervalMinutes = 5,
                IsEnabled = true,
                LastPolledAt = null
            });
            db.OutboundSyncJobs.Add(new PlatformOutboundSyncJob
            {
                Id = jobId,
                ConnectionId = connId,
                SourceApp = "orbit",
                EntityTable = "shared.cases",
                EntityId = Guid.NewGuid(),
                Operation = "Create",
                IdempotencyKey = "k-breaker-1",
                PayloadJson = """{"short_description":"Deferred while open"}""",
                Status = "Pending",
                NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(-10)
            });

            await db.SaveChangesAsync();
            await secretStore.SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "sn-tok"), null);
        }

        var client = factory.CreateClient();

        // Fail 4 times via Force Test -> remains Closed
        for (var i = 1; i <= 4; i++)
        {
            var r = await client.PostAsync($"/api/connectors/{connId}/test", null);
            var j = await r.Content.ReadFromJsonAsync<JsonObject>();
            Assert.False((bool?)j!["succeeded"]);
            Assert.Equal("Closed", (string?)j["circuitState"]);
        }

        // 5th consecutive failure trips circuit to Open
        var fifth = await (await client.PostAsync($"/api/connectors/{connId}/test", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Open", (string?)fifth!["circuitState"]);

        // 6th failure via Force Test while Open increments failures but must NOT emit duplicate circuit_opened event
        var sixth = await (await client.PostAsync($"/api/connectors/{connId}/test", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Open", (string?)sixth!["circuitState"]);
        Assert.Equal(6, (int?)sixth["consecutiveFailures"]);

        // Poll-due, dataset poll, connection poll, and outbound/process are blocked/deferred while Open
        var pollDueBlocked = await (await client.PostAsync("/api/connectors/poll-due", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, (int?)pollDueBlocked!["blockedCount"]);
        Assert.Equal(0, (int?)pollDueBlocked["succeededCount"]);

        var dsPollBlocked = await (await client.PostAsync($"/api/connectors/datasets/{dsId}/poll", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.False((bool?)dsPollBlocked!["succeeded"]);
        Assert.Equal("Blocked", (string?)dsPollBlocked["status"]);

        var outboundDeferred = await (await client.PostAsync("/api/connectors/outbound/process", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, (int?)outboundDeferred!["deferredCount"]);
        Assert.Equal(0, (int?)outboundDeferred["succeededCount"]);

        // Upstream recovers -> manual Force Test bypasses Open circuit and resets it to Closed
        shouldFail = false;
        var forceTest = await (await client.PostAsync($"/api/connectors/{connId}/test", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)forceTest!["succeeded"]);
        Assert.Equal("Closed", (string?)forceTest["circuitState"]);
        Assert.Equal(0, (int?)forceTest["consecutiveFailures"]);

        // Subsequent poll-due immediately succeeds after Force Test recovery
        var pollDueRecovered = await (await client.PostAsync("/api/connectors/poll-due", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, (int?)pollDueRecovered!["succeededCount"]);
        Assert.Equal(0, (int?)pollDueRecovered["blockedCount"]);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var openedEvents = await verifyDb.OutboxEvents.Where(e => e.EventType == "automation.connector.circuit_opened").ToListAsync();
        Assert.Single(openedEvents);
        var closedAudits = await verifyDb.AuditLogs.Where(a => a.Action == "PlatformConnectionCircuitClosed").ToListAsync();
        Assert.Single(closedAudits);
    }

    [Fact]
    public async Task UpsertPipeline_HandlesMissingNullNonStringAccountIds_AndExoticSnowAtlasRoles_WithoutThrowing()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"adv-pipeline-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var mappedAcctId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = mappedAcctId, Name = "Mapped Co", IsActive = true });

        var snUnmapped = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "BearerToken", AccountId = null };
        var atlasUnmapped = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "SnowAtlas", ConnectionName = "AtlasU", AuthMode = "BearerToken", AccountId = null };
        var atlasMapped = new SharedPlatformConnection { Id = Guid.NewGuid(), AccountId = mappedAcctId, PlatformType = "SnowAtlas", ConnectionName = "AtlasM", AuthMode = "BearerToken" };
        var slmUnmapped = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "SnowSLM", ConnectionName = "SLM", AuthMode = "BasicApiKey", AccountId = null };
        var aternityUnmapped = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "Aternity", ConnectionName = "Aternity", AuthMode = "BearerToken", AccountId = null };
        db.PlatformConnections.AddRange(snUnmapped, atlasUnmapped, atlasMapped, slmUnmapped, aternityUnmapped);
        await db.SaveChangesAsync();

        // Missing, null, empty, object, boolean account fields on ServiceNow contacts
        var snContacts = await pipeline.UpsertAndProjectAsync(db, snUnmapped, null, "contacts",
        [
            new("c-missing", """{"sys_id":"c-missing","name":"Missing Acct"}""", DateTimeOffset.UtcNow),
            new("c-null", """{"sys_id":"c-null","name":"Null Acct","account":null}""", DateTimeOffset.UtcNow),
            new("c-empty-obj", """{"sys_id":"c-empty-obj","name":"Empty Obj","account":{}}""", DateTimeOffset.UtcNow),
            new("c-bool", """{"sys_id":"c-bool","name":"Bool Acct","account":false}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(4, snContacts.InsertedCount);
        Assert.Equal(4, snContacts.UnmappedAccountCount);
        Assert.Equal(0, snContacts.CanonicalProjectedCount);

        // Missing/null account_id on SnowAtlas tenants, devices_summary, SnowSLM health_metrics, Aternity device_health
        var atlasTenants = await pipeline.UpsertAndProjectAsync(db, atlasUnmapped, null, "tenants",
        [
            new("t-unmapped", """{"tenantId":"t-unmapped","slug":"unmapped","name":"Unmapped Tenant","status":"Healthy"}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, atlasTenants.UnmappedAccountCount);

        var slmHealth = await pipeline.UpsertAndProjectAsync(db, slmUnmapped, null, "health_metrics",
        [
            new("cust-unmapped", """{"customerId":"cust-unmapped","totalDevices":10,"staleDevices":1}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, slmHealth.UnmappedAccountCount);

        var aternityHealth = await pipeline.UpsertAndProjectAsync(db, aternityUnmapped, null, "device_health",
        [
            new("code-unmapped", """{"accountCode":"code-unmapped","totalDevices":10}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, aternityHealth.UnmappedAccountCount);

        Assert.Empty(db.OrbitPlatformChecks);
        Assert.Empty(db.Contacts);

        // SnowAtlas users with unknown, null, empty, numeric, and object roles
        var usersRes = await pipeline.UpsertAndProjectAsync(db, atlasMapped, null, "users",
        [
            new("u-unknown", """{"id":"u-unknown","username":"u1","email":"u1@ex.com","role":"Global Root Wizard"}""", DateTimeOffset.UtcNow),
            new("u-null", """{"id":"u-null","username":"u2","email":"u2@ex.com","role":null}""", DateTimeOffset.UtcNow),
            new("u-empty", """{"id":"u-empty","username":"u3","email":"u3@ex.com","role":"   "}""", DateTimeOffset.UtcNow),
            new("u-obj", """{"id":"u-obj","username":"u4","email":"u4@ex.com","role":{"name":"Viewer"}}""", DateTimeOffset.UtcNow),
            new("u-valid-case", """{"id":"u-valid-case","username":"u5","email":"u5@ex.com","role":"licensing administrator"}""", DateTimeOffset.UtcNow)
        ]);

        Assert.Equal(5, usersRes.InsertedCount);
        Assert.Equal(5, usersRes.CanonicalProjectedCount);

        var u1 = await db.Contacts.FirstAsync(c => c.SnowPortalUsername == "u1");
        Assert.Null(u1.AccountPermission);
        Assert.Equal("Global Root Wizard", u1.JobRole);

        var u2 = await db.Contacts.FirstAsync(c => c.SnowPortalUsername == "u2");
        Assert.Null(u2.AccountPermission);

        var u4 = await db.Contacts.FirstAsync(c => c.SnowPortalUsername == "u4");
        Assert.Null(u4.AccountPermission);

        var u5 = await db.Contacts.FirstAsync(c => c.SnowPortalUsername == "u5");
        Assert.Equal("Licensing Administrator", u5.AccountPermission);
    }

    [Fact]
    public async Task OutboundCreateWriteBack_UsesPatchWithSysIdOnSubsequentUpdate_PreventingDuplicateCreate()
    {
        var connId = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var createJobId = Guid.NewGuid();
        var updateJobId = Guid.NewGuid();
        var requests = new List<(HttpMethod Method, string Path)>();

        using var factory = new AutomationTestHostFactory(req =>
        {
            requests.Add((req.Method, req.RequestUri!.AbsolutePath));
            if (req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath == "/api/now/table/sn_customerservice_case")
            {
                return AutomationTestHostFactory.JsonResponse(new
                {
                    result = new { sys_id = "sn-sys-888", number = "CS00888" }
                });
            }
            if (req.Method == HttpMethod.Patch && req.RequestUri.AbsolutePath == "/api/now/table/sn_customerservice_case/sn-sys-888")
            {
                return AutomationTestHostFactory.JsonResponse(new
                {
                    result = new { sys_id = "sn-sys-888", number = "CS00888" }
                });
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
                ConnectionName = "SN Outbound",
                BaseUrl = "https://outbound.service-now.com",
                AuthMode = "BearerToken",
                IsEnabled = true
            });

            // Case starts with blank CaseNumber and null ServicenowCaseId
            db.Cases.Add(new SharedCase
            {
                Id = caseId,
                CaseSource = "ServiceNow",
                CaseNumber = null,
                ServicenowCaseId = null,
                ShortDescription = "Initial issue",
                State = "Open"
            });

            db.OutboundSyncJobs.Add(new PlatformOutboundSyncJob
            {
                Id = createJobId,
                ConnectionId = connId,
                SourceApp = "samsync",
                EntityTable = "shared.cases",
                EntityId = caseId,
                Operation = "Create",
                ExternalId = null,
                IdempotencyKey = $"samsync:case:{caseId:N}:create",
                PayloadJson = """{"short_description":"Initial issue"}""",
                Status = "Pending",
                NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(-5)
            });

            await db.SaveChangesAsync();
            await secretStore.SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "sn-tok"), null);
        }

        var client = factory.CreateClient();

        // 1. Process Create -> POST + write-back sys_id & case_number
        var createRes = await (await client.PostAsync("/api/connectors/outbound/process", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, (int?)createRes!["succeededCount"]);

        string writtenBackSysId;
        using (var midScope = factory.Services.CreateScope())
        {
            var midDb = midScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var caseEntity = await midDb.Cases.FirstAsync(c => c.Id == caseId);
            Assert.Equal("sn-sys-888", caseEntity.ServicenowCaseId);
            Assert.Equal("CS00888", caseEntity.CaseNumber);
            writtenBackSysId = caseEntity.ServicenowCaseId!;

            // Enqueue subsequent Update using written-back ServicenowCaseId
            midDb.OutboundSyncJobs.Add(new PlatformOutboundSyncJob
            {
                Id = updateJobId,
                ConnectionId = connId,
                SourceApp = "samsync",
                EntityTable = "shared.cases",
                EntityId = caseId,
                Operation = "Update",
                ExternalId = writtenBackSysId,
                IdempotencyKey = $"samsync:case:{caseId:N}:update:1",
                PayloadJson = """{"state":"Resolved"}""",
                Status = "Pending",
                NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(-1)
            });
            await midDb.SaveChangesAsync();
        }

        // 2. Process Update -> PATCH (must NOT send a second POST)
        var updateRes = await (await client.PostAsync("/api/connectors/outbound/process", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, (int?)updateRes!["succeededCount"]);

        Assert.Equal(2, requests.Count);
        Assert.Equal((HttpMethod.Post, "/api/now/table/sn_customerservice_case"), requests[0]);
        Assert.Equal((HttpMethod.Patch, "/api/now/table/sn_customerservice_case/sn-sys-888"), requests[1]);
    }
}
