using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// The document tabs (sign-off, customer overview, healthcheck advice, currencies,
/// SMACC/Atlas settings, contact imports, agents) must survive a save and reload.
/// </summary>
public sealed class DocumentContentPersistenceTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Actor = "consultant@example.test";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static async Task<(PlatformDbContext Db, PostgresSamSyncRepository Repo, Guid AccountId)> NewRepoAsync()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"doc-content-{Guid.NewGuid():N}")
            .Options;
        var db = new PlatformDbContext(options);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Pharma" });
        await db.SaveChangesAsync();
        return (db, new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher()), accountId);
    }

    /// <summary>Builds a document the way the frontend sends it: tab fields at the top level.</summary>
    private static SamDocument FromFrontendJson(string json) => JsonSerializer.Deserialize<SamDocument>(json, Web)!;

    private static string FullDocumentJson(Guid accountId) => $$"""
        {
          "documentName": "Contoso Pharma Q4 Atlas Healthcheck",
          "accountId": "{{accountId}}",
          "documentDate": "2026-11-06",
          "status": "Draft",
          "format": "Atlas Healthcheck",
          "inventoriedDevices": 0,
          "portalUrl": "",
          "orderReference": "ORD-91306",
          "purchaseOrderNumber": "PO-CP-2231",
          "scopeOfWorkName": "Q4 Atlas Healthcheck",
          "detailsOfWork": "Reviewed connectors and licence positions.",
          "generatedFileName": "Contoso Pharma - Atlas Healthcheck.pdf",
          "projectTasks": [{ "id": "t1", "taskName": "Kick-off", "version": "1.0", "taskStatus": "Completed" }],
          "overviewInventoriedDevices": 4820,
          "overviewLicensedDevices": 5000,
          "overviewRenewalDate": "2027-03-31",
          "overviewSupportCases12M": 7,
          "recommendations": [
            { "id": "r1", "severity": "PRIORITY IMPROVEMENTS REQUIRED", "comment": "Microsoft 365 connector failing. Re-authorise the app registration." },
            { "id": "r2", "severity": "BEST PRACTICE ADJUSTMENTS", "comment": "Enable quarantine deletion after 180 days." }
          ],
          "currencies": [
            { "id": "c1", "currencyName": "GBP", "description": "Pound sterling", "currencyRate": 1, "isBaseCurrency": true, "healthcheckState": "Green", "comment": "" }
          ],
          "contactImports": [
            { "id": "ci1", "importName": "HR feed", "importFile": "hr.csv", "status": "Complete", "importedRecords": 4100, "failedRecords": 3 }
          ],
          "agents": [
            { "id": "a1", "agentName": "Windows agent", "operatingSystem": "Windows", "endpointAddress": "https://ingest.example.test", "agentVersion": "7.2", "loggingLevel": "Info", "cloudAppMetering": true }
          ],
          "smaccSettings": { "portalUrl": "https://contoso.snowsoftware.io", "portalAuthMethod": "SSO", "adDeviceDiscovery": true },
          "atlasSettings": { "portalAuthMethod": "SSO", "externalAccess": "Disabled" },
          "notATabField": "should be dropped"
        }
        """;

    [Fact]
    public async Task Postgres_repository_round_trips_every_tab()
    {
        var (db, repo, accountId) = await NewRepoAsync();
        await using var _ = db;

        var created = await repo.CreateDocumentAsync(
            FromFrontendJson($$"""{ "documentName": "Contoso Pharma Q4 Atlas Healthcheck", "accountId": "{{accountId}}" }"""), Actor);

        var result = await repo.UpdateDocumentAsync(created.Id, FromFrontendJson(FullDocumentJson(accountId)), Actor);
        Assert.Equal(DocumentMutationStatus.Success, result.Status);

        db.ChangeTracker.Clear();
        var reloaded = (await repo.GetDocumentsAsync()).Single();
        var json = JsonSerializer.SerializeToNode(reloaded, Web)!.AsObject();

        Assert.Equal("ORD-91306", (string?)json["orderReference"]);
        Assert.Equal("PO-CP-2231", (string?)json["purchaseOrderNumber"]);
        Assert.Equal("Kick-off", (string?)json["projectTasks"]![0]!["taskName"]);
        Assert.Equal(5000, (int?)json["overviewLicensedDevices"]);
        Assert.Equal("2027-03-31", (string?)json["overviewRenewalDate"]);
        Assert.Equal(7, (int?)json["overviewSupportCases12M"]);
        Assert.Equal("GBP", (string?)json["currencies"]![0]!["currencyName"]);
        Assert.Equal(4100, (int?)json["contactImports"]![0]!["importedRecords"]);
        Assert.Equal("Windows agent", (string?)json["agents"]![0]!["agentName"]);
        Assert.Equal("Disabled", (string?)json["atlasSettings"]!["externalAccess"]);
        Assert.Null(json["notATabField"]);

        // The aliased fields land in their real columns and come back under both names.
        Assert.Equal(4820, (int?)json["inventoriedDevices"]);
        Assert.Equal(4820, (int?)json["overviewInventoriedDevices"]);
        Assert.Equal("https://contoso.snowsoftware.io", (string?)json["portalUrl"]);
        Assert.Equal("https://contoso.snowsoftware.io", (string?)json["smaccSettings"]!["portalUrl"]);

        var recs = json["recommendations"]!.AsArray();
        Assert.Equal(2, recs.Count);
        Assert.Equal("PRIORITY IMPROVEMENTS REQUIRED", (string?)recs[0]!["severity"]);
        Assert.Equal("Microsoft 365 connector failing", (string?)recs[0]!["title"]);

        // The generator reads advice from document_recommendations and currencies from currencies_json.
        var rows = await db.DocumentRecommendations.Where(r => r.ArchivedAt == null).OrderBy(r => r.SortOrder).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal("Enable quarantine deletion after 180 days", rows[1].Title);
        var entity = await db.Documents.SingleAsync();
        Assert.Contains("\"base\":\"Yes\"", entity.CurrenciesJson);
        Assert.Contains("\"rag\":\"Green\"", entity.CurrenciesJson);
    }

    [Fact]
    public async Task Postgres_repository_keeps_tab_content_when_a_save_leaves_it_out()
    {
        var (db, repo, accountId) = await NewRepoAsync();
        await using var _ = db;

        var created = await repo.CreateDocumentAsync(FromFrontendJson(FullDocumentJson(accountId)), Actor);
        Assert.Equal(2, await db.DocumentRecommendations.CountAsync());

        // A rename from a client that doesn't send the tabs must not wipe them.
        var rename = FromFrontendJson($$"""{ "documentName": "Renamed", "accountId": "{{accountId}}", "inventoriedDevices": 4820 }""");
        await repo.UpdateDocumentAsync(created.Id, rename, Actor);

        db.ChangeTracker.Clear();
        var json = JsonSerializer.SerializeToNode((await repo.GetDocumentsAsync()).Single(), Web)!.AsObject();
        Assert.Equal("Renamed", (string?)json["documentName"]);
        Assert.Equal("ORD-91306", (string?)json["orderReference"]);
        Assert.Equal(2, json["recommendations"]!.AsArray().Count);

        // Sending an empty advice list clears it (the old rows are archived, not deleted).
        var cleared = FromFrontendJson($$"""{ "documentName": "Renamed", "accountId": "{{accountId}}", "recommendations": [] }""");
        await repo.UpdateDocumentAsync(created.Id, cleared, Actor);
        Assert.Equal(0, await db.DocumentRecommendations.CountAsync(r => r.ArchivedAt == null));
        Assert.Equal(2, await db.DocumentRecommendations.CountAsync(r => r.ArchivedAt != null));
    }

    [Fact]
    public void Validate_rejects_oversized_content_and_too_many_recommendations()
    {
        var big = new string('x', DocumentContentMapper.MaxContentBytes);
        var oversized = FromFrontendJson(JsonSerializer.Serialize(new { documentName = "Big", detailsOfWork = big }));
        Assert.NotNull(DocumentContentMapper.Validate(oversized));

        var many = Enumerable.Range(0, DocumentContentMapper.MaxRecommendations + 1)
            .Select(i => new { severity = "BEST PRACTICE ADJUSTMENTS", comment = $"Item {i}" });
        var tooMany = FromFrontendJson(JsonSerializer.Serialize(new { documentName = "Many", recommendations = many }));
        Assert.NotNull(DocumentContentMapper.Validate(tooMany));

        // Unknown keys don't count towards the limit, because they are never stored.
        var junk = FromFrontendJson(JsonSerializer.Serialize(new { documentName = "Junk", somethingElse = big }));
        Assert.Null(DocumentContentMapper.Validate(junk));
    }

    [Fact]
    public async Task Api_round_trips_tab_content_through_put_and_get()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = isolated.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        var docs = await client.GetFromJsonAsync<JsonArray>("/api/documents");
        var doc = docs!.First(d => (string?)d!["frozenSnapshotId"] is null)!.AsObject();
        var id = (string)doc["id"]!;

        doc["purchaseOrderNumber"] = "PO-API-1";
        doc["recommendations"] = JsonNode.Parse("""[{ "id": "x", "severity": "ENHANCED UTILISATION OPPORTUNITIES", "comment": "Turn on SaaS metering." }]""");
        doc["overviewInventoriedDevices"] = 1234;

        var put = await client.PutAsJsonAsync($"/api/documents/{id}", doc);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var after = (await client.GetFromJsonAsync<JsonArray>("/api/documents"))!.First(d => (string?)d!["id"] == id)!;
        Assert.Equal("PO-API-1", (string?)after["purchaseOrderNumber"]);
        Assert.Equal("Turn on SaaS metering.", (string?)after["recommendations"]![0]!["comment"]);
        Assert.Equal(1234, (int?)after["inventoriedDevices"]);
    }

    [Fact]
    public async Task Api_rejects_oversized_document_content()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = isolated.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        var docs = await client.GetFromJsonAsync<JsonArray>("/api/documents");
        var doc = docs!.First(d => (string?)d!["frozenSnapshotId"] is null)!.AsObject();
        doc["detailsOfWork"] = new string('x', DocumentContentMapper.MaxContentBytes + 10);

        var put = await client.PutAsJsonAsync($"/api/documents/{(string)doc["id"]!}", doc);
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
