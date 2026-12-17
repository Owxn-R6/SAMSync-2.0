using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

public sealed class FlexeraCaseIngestTests
{
    private const string InternalKey = "flexera-ingest-key";

    private static object Payload(string number, string subject, string status, bool? isClosed = null, string? modified = null) => new
    {
        externalId = number,
        payloadJson = JsonSerializer.Serialize(new
        {
            caseNumber = number,
            recordId = "500" + number,
            subject,
            status,
            priority = "P2 - High",
            createdDate = "2026-12-01T09:00:00Z",
            lastModifiedDate = modified ?? "2026-12-15T10:00:00Z",
            isClosed,
            fields = new Dictionary<string, string> { ["CaseNumber"] = number },
        }),
        sourceUpdatedAt = modified ?? "2026-12-15T10:00:00Z",
    };

    private static (Guid ConnId, Guid DatasetId) Seed(AutomationTestHostFactory factory, bool enabled = true)
    {
        var connId = Guid.NewGuid();
        var dsId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = connId,
            PlatformType = "FlexeraCommunity",
            ConnectionName = "Flexera Community",
            BaseUrl = "https://community.flexera.com",
            AuthMode = "None",
            IsEnabled = enabled,
        });
        db.ConnectionDatasets.Add(new SharedConnectionDataset
        {
            Id = dsId,
            ConnectionId = connId,
            DatasetKey = "cases",
            DisplayName = "Flexera cases",
            TargetSchema = "shared",
            TargetTable = "cases",
            PollingIntervalMinutes = 30,
        });
        db.SaveChanges();
        return (connId, dsId);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, object body, string? key = InternalKey)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/connectors/ingest") { Content = JsonContent.Create(body) };
        if (key is not null) req.Headers.Add("X-Internal-Key", key);
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task Ingest_SavesFlexeraCases_AndUpdatesThemOnTheNextRun()
    {
        using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage(HttpStatusCode.NotFound), internalKey: InternalKey);
        var (connId, dsId) = Seed(factory);
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(client, new { }, key: null)).StatusCode);

        var first = await PostAsync(client, new
        {
            platformType = "FlexeraCommunity",
            datasetKey = "cases",
            succeeded = true,
            message = "Read 2 Flexera case(s).",
            records = new[] { Payload("02900001", "Agent crash", "Open"), Payload("02900002", "Import fails", "Closed", isClosed: true) },
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var res = await first.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(2, (int?)res!["insertedCount"]);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var cases = await db.Cases.OrderBy(c => c.VendorCaseRef).ToListAsync();
            Assert.Equal(2, cases.Count);
            Assert.All(cases, c => Assert.Equal("Flexera", c.CaseSource));
            Assert.All(cases, c => Assert.Equal("Flexera", c.VendorName));
            Assert.All(cases, c => Assert.True(c.IsVendorCase));
            Assert.All(cases, c => Assert.Null(c.ServicenowCaseId));
            Assert.Equal("02900001", cases[0].CaseNumber);
            Assert.Equal("Agent crash", cases[0].ShortDescription);
            Assert.Equal("Open", cases[0].State);
            Assert.True(cases[0].IsActive);
            Assert.False(cases[1].IsActive);
            Assert.NotNull(cases[1].ClosedAt);

            var ds = await db.ConnectionDatasets.SingleAsync(d => d.Id == dsId);
            Assert.Equal("Succeeded", ds.LastPollStatus);
            Assert.Equal(2, ds.LastRecordCount);
        }

        var second = await PostAsync(client, new
        {
            platformType = "FlexeraCommunity",
            datasetKey = "cases",
            connectionId = connId,
            succeeded = true,
            records = new[] { Payload("02900001", "Agent crash", "Closed", isClosed: true, modified: "2026-12-16T08:00:00Z") },
        });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            Assert.Equal(2, await db.Cases.CountAsync());
            var updated = await db.Cases.SingleAsync(c => c.VendorCaseRef == "02900001");
            Assert.Equal("Closed", updated.State);
            Assert.False(updated.IsActive);
        }
    }

    [Fact]
    public async Task Ingest_RecordsAFailedRunWithoutTouchingCases()
    {
        using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage(HttpStatusCode.NotFound), internalKey: InternalKey);
        var (connId, dsId) = Seed(factory);
        var client = factory.CreateClient();

        var res = await PostAsync(client, new
        {
            platformType = "FlexeraCommunity",
            datasetKey = "cases",
            succeeded = false,
            message = "Sign-in to the Flexera Community was refused.",
            records = new[] { Payload("02900009", "ignored", "Open") },
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.Equal(0, await db.Cases.CountAsync());
        var ds = await db.ConnectionDatasets.SingleAsync(d => d.Id == dsId);
        Assert.Equal("Failed", ds.LastPollStatus);
        Assert.Contains("refused", ds.LastError);
        var conn = await db.PlatformConnections.SingleAsync(c => c.Id == connId);
        Assert.Equal(1, conn.ConsecutiveFailures);
    }

    [Fact]
    public async Task Ingest_RefusesOtherPlatformsBadPayloadsAndMissingConnections()
    {
        using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage(HttpStatusCode.NotFound), internalKey: InternalKey);
        var client = factory.CreateClient();

        // Nothing to save into yet
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(client, new { platformType = "FlexeraCommunity", datasetKey = "cases", succeeded = true, records = Array.Empty<object>() })).StatusCode);

        Seed(factory);

        // Only push-only platforms may send records in: ServiceNow data can't be forged this way
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, new { platformType = "ServiceNow", datasetKey = "cases", succeeded = true, records = Array.Empty<object>() })).StatusCode);

        var notJson = new { externalId = "1", payloadJson = "not json" };
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, new { platformType = "FlexeraCommunity", datasetKey = "cases", succeeded = true, records = new[] { notJson } })).StatusCode);

        var noId = new { externalId = " ", payloadJson = "{}" };
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, new { platformType = "FlexeraCommunity", datasetKey = "cases", succeeded = true, records = new[] { noId } })).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(client, new { platformType = "FlexeraCommunity", datasetKey = "accounts", succeeded = true, records = Array.Empty<object>() })).StatusCode);

        // A second enabled connection makes the target ambiguous
        Seed(factory);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(client, new { platformType = "FlexeraCommunity", datasetKey = "cases", succeeded = true, records = Array.Empty<object>() })).StatusCode);
    }

    [Fact]
    public async Task PollDue_NeverPollsAPushOnlyPlatform()
    {
        using var factory = new AutomationTestHostFactory(_ => throw new InvalidOperationException("no outbound call expected"), internalKey: InternalKey);
        var (_, dsId) = Seed(factory);
        var client = factory.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/connectors/poll-due");
        req.Headers.Add("X-Internal-Key", InternalKey);
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(0, (int?)body!["dueDatasetCount"]);

        using var manual = new HttpRequestMessage(HttpMethod.Post, $"/api/connectors/datasets/{dsId}/poll");
        manual.Headers.Add("X-Internal-Key", InternalKey);
        var manualRes = await client.SendAsync(manual);
        var manualBody = await manualRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Blocked", (string?)manualBody!["status"]);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.Null((await db.ConnectionDatasets.SingleAsync(d => d.Id == dsId)).LastPollStatus);
    }

    [Fact]
    public async Task Pipeline_ServiceNowCaseNeverAdoptsAFlexeraCaseWithTheSameNumber()
    {
        var opts = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"flexera-sn-{Guid.NewGuid():N}").Options;
        await using var db = new PlatformDbContext(opts);
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var flexera = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "FlexeraCommunity", ConnectionName = "F", AuthMode = "None" };
        var sn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthClientCredentials" };
        db.PlatformConnections.AddRange(flexera, sn);
        await db.SaveChangesAsync();

        await pipeline.UpsertAndProjectAsync(db, flexera, null, "cases",
            [new ConnectorPolledRecord("CS0001", """{"caseNumber":"CS0001","subject":"Flexera side","status":"Open"}""", null)]);
        await pipeline.UpsertAndProjectAsync(db, sn, null, "cases",
            [new ConnectorPolledRecord("sys-1", """{"sys_id":"sys-1","number":"CS0001","short_description":"ServiceNow side"}""", null)]);

        var flexCase = await db.Cases.SingleAsync(c => c.CaseSource == "Flexera");
        Assert.Equal("Flexera side", flexCase.ShortDescription);
        Assert.Null(flexCase.ServicenowCaseId);
        var snCase = await db.Cases.SingleAsync(c => c.CaseSource == "ServiceNow");
        Assert.Equal("ServiceNow side", snCase.ShortDescription);
    }

    [Fact]
    public async Task Pipeline_ServiceNowCaseNeverAdoptsAVendorCaseRaisedInSamSync()
    {
        var opts = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"vendor-sn-{Guid.NewGuid():N}").Options;
        await using var db = new PlatformDbContext(opts);
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var sn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthClientCredentials" };
        db.PlatformConnections.Add(sn);
        db.Cases.Add(new SharedCase { Id = Guid.NewGuid(), CaseSource = "Internal", IsVendorCase = true, CaseNumber = "CS0002", ShortDescription = "Vendor side" });
        await db.SaveChangesAsync();

        await pipeline.UpsertAndProjectAsync(db, sn, null, "cases",
            [new ConnectorPolledRecord("sys-2", """{"sys_id":"sys-2","number":"CS0002","short_description":"ServiceNow side"}""", null)]);

        var vendor = await db.Cases.SingleAsync(c => c.IsVendorCase);
        Assert.Equal("Vendor side", vendor.ShortDescription);
        Assert.Null(vendor.ServicenowCaseId);
        Assert.Equal("ServiceNow side", (await db.Cases.SingleAsync(c => c.ServicenowCaseId == "sys-2")).ShortDescription);
    }
}
