using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class DocumentGenerationTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("POST", "/api/documents")]
    [InlineData("PUT", "/api/documents/doc-001")]
    public async Task Saving_out_of_range_days_is_a_400_that_names_the_answer(string method, string url)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        var res = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = JsonContent.Create(new { documentName = "X", answers = new Dictionary<string, string> { ["days_atlas_ih"] = "1000" } })
        });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("answers.days_atlas_ih must be a number of days from 0 to 999.", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task GetPublishedTemplates_ReturnsSeededTemplates()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var res = await client.GetAsync("/api/documents/templates");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var templates = await res.Content.ReadFromJsonAsync<JsonArray>();
        Assert.NotNull(templates);
        Assert.Equal(7, templates!.Count);

        var names = templates.Select(t => (string?)t!["name"]).ToList();
        Assert.Contains("Classic Snow Healthcheck", names);
        Assert.Contains("Classic Snow BuildSheet", names);
        Assert.Contains("Atlas Healthcheck", names);
        Assert.Contains("Atlas Buildsheet", names);
        Assert.Contains("Standard Consultancy", names);
        Assert.Contains("Statement of Work", names);
        Assert.Contains("Statement of Work (by type)", names);

        // ?targetApp=all includes ORBIT QBR Pack as well
        var allRes = await client.GetAsync("/api/documents/templates?targetApp=all");
        Assert.Equal(HttpStatusCode.OK, allRes.StatusCode);
        var allTemplates = await allRes.Content.ReadFromJsonAsync<JsonArray>();
        Assert.NotNull(allTemplates);
        Assert.Equal(8, allTemplates!.Count);
        Assert.Contains("ORBIT QBR Pack", allTemplates.Select(t => (string?)t!["name"]).ToList());
    }

    [Fact]
    public async Task DemoDocumentLifecycle_PreviewGenerateFreezeConflictAndUnfreezeRevision()
    {
        // Isolated WebApplicationFactory instance so doc-001 mutations do not leak to other test classes
        await using var isolatedFactory = factory.WithWebHostBuilder(_ => { });
        var readOnlyClient = isolatedFactory.CreateClient();
        readOnlyClient.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var client = isolatedFactory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        // ReadOnly cannot generate PDFs
        var forbiddenRes = await readOnlyClient.PostAsJsonAsync("/api/documents/doc-001/generate-pdf", new { status = "Draft" });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenRes.StatusCode);

        // 1. Preview non-GUID demo document "doc-001"
        var previewRes = await client.PostAsJsonAsync("/api/documents/doc-001/preview", new
        {
            customFields = new Dictionary<string, string> { ["engagementScope"] = "Q4 Healthcheck" }
        });
        Assert.Equal(HttpStatusCode.OK, previewRes.StatusCode);

        var preview = await previewRes.Content.ReadFromJsonAsync<JsonObject>();
        var renderedHtml = (string?)preview!["renderedHtml"];
        Assert.Contains("Northbridge Financial Group", renderedHtml);
        Assert.Contains("<!DOCTYPE html>", renderedHtml);
        Assert.NotEmpty(preview["tocEntries"]!.AsArray());

        // 2. Generate Draft PDF -> Snapshot v1 (not frozen)
        var draftPdfRes = await client.PostAsJsonAsync("/api/documents/doc-001/generate-pdf", new
        {
            status = "Draft"
        });
        Assert.Equal(HttpStatusCode.OK, draftPdfRes.StatusCode);

        var v1 = await draftPdfRes.Content.ReadFromJsonAsync<JsonObject>();
        var v1Id = (string?)v1!["snapshotId"];
        Assert.Equal(1, (int?)v1["versionNumber"]);
        Assert.Equal("1.0", (string?)v1["versionLabel"]);
        Assert.Equal("Draft", (string?)v1["status"]);
        Assert.False((bool?)v1["isFrozen"]);

        // 3. Generate Final PDF -> Snapshot v2 and freezes doc-001
        var finalPdfRes = await client.PostAsJsonAsync("/api/documents/doc-001/generate-pdf", new
        {
            status = "Final"
        });
        Assert.Equal(HttpStatusCode.OK, finalPdfRes.StatusCode);

        var v2 = await finalPdfRes.Content.ReadFromJsonAsync<JsonObject>();
        var v2Id = (string?)v2!["snapshotId"];
        Assert.Equal(2, (int?)v2["versionNumber"]);
        Assert.Equal("1.1", (string?)v2["versionLabel"]); // minor by default; a Final keeps its draft's number
        Assert.Equal("Final", (string?)v2["status"]);
        Assert.True((bool?)v2["isFrozen"]);

        // 4. Frozen enforcement: PUT /api/documents/doc-001 & POST generate-pdf both return 409 Conflict
        var putFrozenRes = await client.PutAsJsonAsync("/api/documents/doc-001", new
        {
            id = "doc-001",
            documentName = "Attempted Edit While Frozen",
            accountId = "acc-001",
            accountName = "Northbridge Financial Group",
            status = "Draft",
            format = "Classic Snow Healthcheck"
        });
        Assert.Equal(HttpStatusCode.Conflict, putFrozenRes.StatusCode);

        var genWhileFrozenRes = await client.PostAsJsonAsync("/api/documents/doc-001/generate-pdf", new
        {
            status = "Draft"
        });
        Assert.Equal(HttpStatusCode.Conflict, genWhileFrozenRes.StatusCode);

        // 5. List snapshots & download snapshot PDF bytes
        var listSnapRes = await client.GetAsync("/api/documents/doc-001/snapshots");
        Assert.Equal(HttpStatusCode.OK, listSnapRes.StatusCode);
        var snapshots = await listSnapRes.Content.ReadFromJsonAsync<JsonArray>();
        Assert.Equal(2, snapshots!.Count);
        Assert.Equal(2, (int?)snapshots[0]!["versionNumber"]);
        Assert.Equal(1, (int?)snapshots[1]!["versionNumber"]);

        var downloadRes = await client.GetAsync($"/api/documents/doc-001/snapshots/{v2Id}/pdf");
        Assert.Equal(HttpStatusCode.OK, downloadRes.StatusCode);
        Assert.Equal("application/pdf", downloadRes.Content.Headers.ContentType?.MediaType);
        var pdfBytes = await downloadRes.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-1.4", Encoding.ASCII.GetString(pdfBytes, 0, Math.Min(8, pdfBytes.Length)));

        // 6. Unfreeze revision -> transitions back to Draft and allows generating v3 while preserving v1 and v2
        // A new version after a Final needs a reason
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/documents/doc-001/unfreeze-revision", null)).StatusCode);
        var unfreezeRes = await client.PostAsJsonAsync("/api/documents/doc-001/unfreeze-revision", new { reason = "Customer asked for revised figures" });
        Assert.Equal(HttpStatusCode.OK, unfreezeRes.StatusCode);
        var unfrozen = await unfreezeRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Draft", (string?)unfrozen!["status"]);
        Assert.Null(unfrozen["frozenSnapshotId"]);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/documents/doc-001/generate-pdf", new { status = "Draft", change = "huge" })).StatusCode);
        var v3Res = await client.PostAsJsonAsync("/api/documents/doc-001/generate-pdf", new
        {
            status = "Draft",
            change = "major"
        });
        Assert.Equal(HttpStatusCode.OK, v3Res.StatusCode);
        var v3 = await v3Res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(3, (int?)v3!["versionNumber"]);
        Assert.Equal("2.0", (string?)v3["versionLabel"]);
        Assert.Equal("Draft", (string?)v3["status"]);

        var allSnaps = await client.GetFromJsonAsync<JsonArray>("/api/documents/doc-001/snapshots");
        Assert.Equal(3, allSnaps!.Count);
        var versions = allSnaps.Select(s => (int?)s!["versionNumber"]).ToList();
        Assert.Equal([3, 2, 1], versions);
        Assert.Equal(["2.0", "1.1", "1.0"], allSnaps.Select(s => (string?)s!["versionLabel"]).ToList());

        // v1 PDF still downloadable
        var v1Download = await client.GetAsync($"/api/documents/doc-001/snapshots/{v1Id}/pdf");
        Assert.Equal(HttpStatusCode.OK, v1Download.StatusCode);
    }

    [Fact]
    public async Task Documents_PostGetPut_RoundTripsModernDocumentSectionsFlags()
    {
        await using var isolatedFactory = factory.WithWebHostBuilder(_ => { });
        var client = isolatedFactory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        var createRes = await client.PostAsJsonAsync("/api/documents", new
        {
            documentName = "Modern Sections Round-Trip",
            accountId = "acc-001",
            accountName = "Northbridge Financial Group",
            projectId = "prj-001",
            projectName = "Northbridge Q4 Snow Healthcheck",
            consultant = "Alex Mercer",
            documentDate = "2026-12-14",
            status = "Draft",
            format = "Classic Snow Healthcheck",
            sections = new
            {
                includeSignOff = true,
                includeCustomerOverview = false,
                includeSnowServers = true,
                includeSmaccSettings = false,
                includeAtlasPlatformSettings = true,
                includeCurrencyManagement = false,
                includeUsers = true,
                includePlatformUtilisation = false,
                includeSnowAgents = true,
                includeSimConnectors = false,
                includeAdditionalModules = true,
                includeHealthcheckAdvice = false
            }
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var created = await createRes.Content.ReadFromJsonAsync<JsonObject>();
        var docId = (string?)created!["id"];
        Assert.False(string.IsNullOrWhiteSpace(docId));
        Assert.False((bool?)created["sections"]!["includeCustomerOverview"]);
        Assert.True((bool?)created["sections"]!["includeSnowServers"]);
        Assert.False((bool?)created["sections"]!["includeSmaccSettings"]);
        Assert.True((bool?)created["sections"]!["includeAtlasPlatformSettings"]);
        Assert.True((bool?)created["sections"]!["includeCoverLogo"]); // not sent, so the logo stays

        var listRes = await client.GetFromJsonAsync<JsonArray>("/api/documents");
        var fetched = listRes!.First(d => (string?)d!["id"] == docId)!.AsObject();
        Assert.False((bool?)fetched["sections"]!["includeCustomerOverview"]);
        Assert.True((bool?)fetched["sections"]!["includeSnowServers"]);
        Assert.False((bool?)fetched["sections"]!["includeSmaccSettings"]);
        Assert.True((bool?)fetched["sections"]!["includeAtlasPlatformSettings"]);
        Assert.False((bool?)fetched["sections"]!["includeCurrencyManagement"]);
        Assert.True((bool?)fetched["sections"]!["includeUsers"]);
        Assert.False((bool?)fetched["sections"]!["includePlatformUtilisation"]);
        Assert.True((bool?)fetched["sections"]!["includeSnowAgents"]);
        Assert.False((bool?)fetched["sections"]!["includeSimConnectors"]);
        Assert.True((bool?)fetched["sections"]!["includeAdditionalModules"]);
        Assert.False((bool?)fetched["sections"]!["includeHealthcheckAdvice"]);

        var putRes = await client.PutAsJsonAsync($"/api/documents/{docId}", new
        {
            id = docId,
            documentName = "Modern Sections Updated",
            accountId = "acc-001",
            accountName = "Northbridge Financial Group",
            projectId = "prj-001",
            projectName = "Northbridge Q4 Snow Healthcheck",
            consultant = "Alex Mercer",
            documentDate = "2026-12-14",
            status = "Draft",
            format = "Classic Snow Healthcheck",
            sections = new
            {
                includeCoverLogo = false,
                includeSignOff = false,
                includeCustomerOverview = true,
                includeSnowServers = false,
                includeSmaccSettings = true,
                includeAtlasPlatformSettings = false,
                includeCurrencyManagement = true,
                includeUsers = false,
                includePlatformUtilisation = true,
                includeSnowAgents = false,
                includeSimConnectors = true,
                includeAdditionalModules = false,
                includeHealthcheckAdvice = true
            }
        });
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

        var updated = await putRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.False((bool?)updated!["sections"]!["includeSignOff"]);
        Assert.True((bool?)updated["sections"]!["includeCustomerOverview"]);
        Assert.False((bool?)updated["sections"]!["includeSnowServers"]);
        Assert.True((bool?)updated["sections"]!["includeSmaccSettings"]);
        Assert.False((bool?)updated["sections"]!["includeAtlasPlatformSettings"]);
        Assert.True((bool?)updated["sections"]!["includeCurrencyManagement"]);
        Assert.False((bool?)updated["sections"]!["includeUsers"]);
        Assert.True((bool?)updated["sections"]!["includePlatformUtilisation"]);
        Assert.False((bool?)updated["sections"]!["includeSnowAgents"]);
        Assert.True((bool?)updated["sections"]!["includeSimConnectors"]);
        Assert.False((bool?)updated["sections"]!["includeAdditionalModules"]);
        Assert.True((bool?)updated["sections"]!["includeHealthcheckAdvice"]);
        Assert.False((bool?)updated["sections"]!["includeCoverLogo"]);

        var refetched = (await client.GetFromJsonAsync<JsonArray>("/api/documents"))!.First(d => (string?)d!["id"] == docId)!.AsObject();
        Assert.False((bool?)refetched["sections"]!["includeCoverLogo"]);
    }
}
