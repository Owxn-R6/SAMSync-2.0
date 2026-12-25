using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class SamSyncApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Health_reports_in_memory_demo_mode()
    {
        var client = factory.CreateClient();
        var res = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("healthy", (string?)body!["status"]);
        Assert.Equal("InMemory", (string?)body["dataMode"]);
    }

    [Fact]
    public async Task Health_tells_a_signed_out_caller_only_that_it_answers()
    {
        // Demo mode signs every request in, so this calls the controller with no user, as production sees a signed-out browser.
        var controller = new SamSync.Api.Controllers.HealthController(new InMemorySamSyncRepository(new InMemoryStore()),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ADMIN_CONSOLE_URL"] = "https://admin.example.test",
                ["ORBIT_SITE_URL"] = "https://orbit.example.test",
            }).Build())
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() },
        };

        var ok = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await controller.Get(CancellationToken.None));
        var body = System.Text.Json.JsonSerializer.SerializeToNode(ok.Value)!.AsObject();
        Assert.Equal(["status"], body.Select(p => p.Key));
    }

    [Fact]
    public async Task Impersonation_handoff_takes_the_token_in_a_post_body_not_the_address()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.GetAsync("/api/auth/impersonate/consume?token=x")).StatusCode);
        // Demo mode has no handoffs to claim, so it just says done; the live path is covered by the token tests.
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/impersonate/consume", new { token = "x" })).StatusCode);
    }

    [Fact]
    public async Task ConnectorData_returns_empty_paged_result_in_demo_mode_and_clamps_paging()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        var res = await client.GetAsync("/api/connector-data?limit=500&offset=-10");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(0, (int?)body!["total"]);
        Assert.Equal(200, (int?)body["limit"]);
        Assert.Equal(0, (int?)body["offset"]);
        Assert.Empty(body["items"]!.AsArray());
    }

    [Fact]
    public async Task ConnectorData_queries_and_filters_connector_records_in_postgres_mode()
    {
        var dbName = $"samsync-conn-data-{Guid.NewGuid():N}";
        var connA = Guid.NewGuid();
        var connB = Guid.NewGuid();
        var acct1 = Guid.NewGuid();

        using var seededFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<PlatformDbContext>>();
                services.RemoveAll<PlatformDbContext>();
                services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
            });
        });

        using (var scope = seededFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.ConnectorRecords.AddRange(
                new SharedConnectorRecord
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connA,
                    AccountId = acct1,
                    PlatformType = "ServiceNow",
                    DatasetKey = "cases",
                    ExternalId = "SN-CASE-001",
                    PayloadSha256 = "sha1",
                    PayloadJson = """{"number":"CS001","short_description":"VPN issue"}""",
                    CanonicalEntityTable = "shared.cases",
                    SyncedAt = DateTimeOffset.UtcNow.AddMinutes(-5)
                },
                new SharedConnectorRecord
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connB,
                    AccountId = acct1,
                    PlatformType = "SnowAtlas",
                    DatasetKey = "devices_summary",
                    ExternalId = "ATLAS-DEV-002",
                    PayloadSha256 = "sha2",
                    PayloadJson = """{"totalDevices":120,"staleDevices":4}""",
                    CanonicalEntityTable = "orbit.platform_checks",
                    SyncedAt = DateTimeOffset.UtcNow
                },
                new SharedConnectorRecord
                {
                    Id = Guid.NewGuid(),
                    ConnectionId = connA,
                    AccountId = acct1,
                    PlatformType = "ServiceNow",
                    DatasetKey = "cases",
                    ExternalId = "SN-CASE-ARCHIVED",
                    PayloadSha256 = "sha3",
                    PayloadJson = """{"number":"CS999"}""",
                    ArchivedAt = DateTimeOffset.UtcNow
                });
            await db.SaveChangesAsync();
        }

        var client = seededFactory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");

        // Unfiltered returns 2 non-archived records ordered by SyncedAt descending
        var all = await client.GetFromJsonAsync<JsonObject>("/api/connector-data");
        Assert.Equal(2, (int?)all!["total"]);
        Assert.Equal("ATLAS-DEV-002", (string?)all["items"]!.AsArray()[0]!["externalId"]);

        // Filter by platformType + datasetKey
        var snOnly = await client.GetFromJsonAsync<JsonObject>("/api/connector-data?platformType=servicenow&datasetKey=cases");
        Assert.Equal(1, (int?)snOnly!["total"]);
        Assert.Equal("SN-CASE-001", (string?)snOnly["items"]!.AsArray()[0]!["externalId"]);

        // Filter by connectionId + accountId + externalId + search
        var bySearch = await client.GetFromJsonAsync<JsonObject>(
            $"/api/connector-data?connectionId={connB}&accountId={acct1}&externalId=ATLAS-DEV-002&search=atlas-dev");
        Assert.Equal(1, (int?)bySearch!["total"]);

        // Pagination offset skips first item
        var paged = await client.GetFromJsonAsync<JsonObject>("/api/connector-data?limit=1&offset=1");
        Assert.Equal(2, (int?)paged!["total"]);
        Assert.Equal(1, (int?)paged["limit"]);
        Assert.Equal(1, (int?)paged["offset"]);
        Assert.Single(paged["items"]!.AsArray());
        Assert.Equal("SN-CASE-001", (string?)paged["items"]!.AsArray()[0]!["externalId"]);
    }

    [Fact]
    public async Task Demo_mode_registers_NoOpOutboundSyncDispatcher()
    {
        using var scope = factory.Services.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IOutboundSyncDispatcher>();
        Assert.IsType<NoOpOutboundSyncDispatcher>(dispatcher);

        var id = await dispatcher.EnqueueAsync(new OutboundSyncJobRequest(
            Guid.NewGuid(),
            "samsync",
            "shared.cases",
            Guid.NewGuid(),
            "Create",
            null,
            "demo-key-1",
            new { title = "Test" }));
        Assert.NotEqual(Guid.Empty, id);
    }

    [Fact]
    public async Task PostgresOutboundSyncDispatcher_enqueues_and_deduplicates_idempotency_key()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"outbound-dedupe-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);

        var dispatcher = new PostgresOutboundSyncDispatcher(db);
        var req = new OutboundSyncJobRequest(
            ConnectionId: Guid.NewGuid(),
            SourceApp: "samsync",
            EntityTable: "shared.cases",
            EntityId: Guid.NewGuid(),
            Operation: "Create",
            ExternalId: null,
            IdempotencyKey: "samsync:case:idemp-1",
            Payload: new { short_description = "Test case" });

        var firstId = await dispatcher.EnqueueAsync(req);
        var secondId = await dispatcher.EnqueueAsync(req);

        Assert.Equal(firstId, secondId);
        Assert.Equal(1, await db.OutboundSyncJobs.CountAsync());
        var job = await db.OutboundSyncJobs.SingleAsync();
        Assert.Equal("Pending", job.Status);
        Assert.Equal("samsync", job.SourceApp);
    }

    [Fact]
    public async Task ServiceNow_raise_and_updates_are_stored_as_not_sent()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"repo-outbound-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);

        var accountId = Guid.NewGuid();
        var snConnId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount
        {
            Id = accountId,
            Name = "Contoso Pharma",
            ServicenowAccountId = "sn-acct-99"
        });
        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = snConnId,
            PlatformType = "ServiceNow",
            ConnectionName = "Prod ServiceNow",
            BaseUrl = "https://example.service-now.com",
            AuthMode = "OAuthClientCredentials",
            IsEnabled = true
        });
        db.ConnectionDatasets.Add(new SharedConnectionDataset
        {
            Id = Guid.NewGuid(),
            ConnectionId = snConnId,
            DatasetKey = "cases",
            Direction = "Bidirectional",
            IsEnabled = true
        });
        await db.SaveChangesAsync();

        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new PostgresOutboundSyncDispatcher(db));

        var created = await repo.CreateCaseAsync(new SupportCase
        {
            AccountName = "Contoso Pharma",
            Priority = "P2",
            State = "Open",
            ShortDescription = "Agents stopped reporting",
            IsActive = true
        }, "consultant@softcat.com");
        var caseId = Guid.Parse(created.Id);
        await repo.CreateNoteAsync(new TimelineNote { EntityType = "Case", EntityId = created.Id, Body = "Not linked yet" }, "consultant@softcat.com");
        // Saving a case no longer raises it: that is an explicit action
        Assert.Equal(0, await db.OutboundSyncJobs.CountAsync());

        var raised = await repo.RaiseCaseInServiceNowAsync(created.Id);
        Assert.Equal(200, raised.StatusCode);
        Assert.Equal("Agents stopped reporting", raised.Preview!.Payload["short_description"]);
        Assert.Equal("sn-acct-99", raised.Preview.Payload["account"]);
        Assert.Equal("2", raised.Preview.Payload["priority"]);
        Assert.False(raised.Preview.Payload.ContainsKey("state"));
        Assert.Contains("contact", raised.Preview.Missing);
        Assert.Contains("assignment_group", raised.Preview.Missing);
        await repo.RaiseCaseInServiceNowAsync(created.Id);
        var createJob = await db.OutboundSyncJobs.SingleAsync();
        Assert.Equal(("Create", "NotSent", snConnId), (createJob.Operation, createJob.Status, createJob.ConnectionId));
        Assert.StartsWith("No assignment group is configured", raised.Preview.GroupNote);

        // With none of its own, the case takes the first group the connector's cases dataset is filtered to
        (await db.ConnectionDatasets.SingleAsync(d => d.ConnectionId == snConnId && d.DatasetKey == "cases")).FilterConfigJson =
            """{"query":"active=true^assignment_group=grp-1^ORassignment_group=grp-2"}""";
        await db.SaveChangesAsync();
        var defaulted = (await repo.RaiseCaseInServiceNowAsync(created.Id)).Preview!;
        Assert.Equal("grp-1", defaulted.Payload["assignment_group"]);
        Assert.DoesNotContain("assignment_group", defaulted.Missing);
        Assert.EndsWith("2 groups are configured there; the first is used.", defaulted.GroupNote);
        Assert.Contains("grp-1", (await db.OutboundSyncJobs.AsNoTracking().SingleAsync()).PayloadJson);

        (await db.Cases.SingleAsync(c => c.Id == caseId)).AssignmentGroup = "Own group";
        await db.SaveChangesAsync();
        var own = (await repo.RaiseCaseInServiceNowAsync(created.Id)).Preview!;
        Assert.Equal(("Own group", null), (own.Payload["assignment_group"], own.GroupNote));
        (await db.Cases.SingleAsync(c => c.Id == caseId)).AssignmentGroup = null;
        await db.SaveChangesAsync();

        // As the ServiceNow sync would once the case is there (people can't type the ID)
        (await db.Cases.SingleAsync(c => c.Id == caseId)).ServicenowCaseId = "sn-sys-456";
        await db.SaveChangesAsync();
        Assert.Equal(400, (await repo.RaiseCaseInServiceNowAsync(created.Id)).StatusCode);

        SupportCase Edit() => new() { AccountName = "Contoso Pharma", Priority = "P1", State = "Awaiting Customer", ShortDescription = "Agents stopped reporting", IsActive = true };
        await repo.UpdateCaseAsync(created.Id, Edit(), "consultant@softcat.com");
        await repo.UpdateCaseAsync(created.Id, Edit(), "consultant@softcat.com"); // nothing changed, nothing recorded
        var update = await db.OutboundSyncJobs.SingleAsync(j => j.Operation == "Update");
        Assert.Equal(("NotSent", "sn-sys-456"), (update.Status, update.ExternalId));
        Assert.Equal("""{"priority":"1","state":"Awaiting Info"}""", update.PayloadJson);

        await repo.CreateNoteAsync(new TimelineNote { EntityType = "Case", EntityId = created.Id, Body = "Rang them" }, "consultant@softcat.com");
        var note = (await db.OutboundSyncJobs.ToListAsync()).Single(j => j.PayloadJson.Contains("work_notes"));
        Assert.Contains("(Sync): Rang them", note.PayloadJson);
        Assert.Equal("NotSent", note.Status);
        Assert.DoesNotContain("comments", note.PayloadJson);
        Assert.All(await db.OutboundSyncJobs.ToListAsync(), j => Assert.Equal("NotSent", j.Status));
    }

    [Fact]
    public async Task PostgresSamSyncRepository_skips_outbound_sync_when_ServiceNow_disabled()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"repo-outbound-disabled-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);

        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            PlatformType = "ServiceNow",
            ConnectionName = "Disabled ServiceNow",
            BaseUrl = "https://example.service-now.com",
            AuthMode = "OAuthClientCredentials",
            IsEnabled = false
        });
        await db.SaveChangesAsync();

        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new PostgresOutboundSyncDispatcher(db));
        await repo.CreateCaseAsync(new SupportCase
        {
            Priority = "P3",
            State = "Open",
            ShortDescription = "Local only case",
            IsActive = true
        }, "consultant@softcat.com");

        Assert.Equal(0, await db.OutboundSyncJobs.CountAsync());
    }

    [Fact]
    public void SamSyncApi_has_zero_reference_to_Connectors_assembly()
    {
        var referenced = typeof(Program).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name)
            .ToList();
        Assert.DoesNotContain("SamSyncOrbit.Connectors", referenced);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
