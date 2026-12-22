using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSyncOrbit.Documents;
using Xunit;

namespace Admin.Api.Tests;

public sealed class DocumentStudioTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly byte[] MinimalValidPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82
    ];

    [Fact]
    public async Task Variables_Returns211LegacyTagsAndDotPathCatalog()
    {
        var client = factory.CreateBrowserClient();
        var res = await client.GetAsync("/api/document-studio/variables");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.NotNull(body);

        var legacyFieldTags = body!["allLegacyFieldTags"]!.AsArray().Select(n => (string?)n).ToList();
        var legacySectionTags = body["allLegacySectionTags"]!.AsArray().Select(n => (string?)n).ToList();
        var variableKeys = body["variables"]!.AsArray().Select(n => (string?)n!["key"]).ToList();

        Assert.Equal(211, legacyFieldTags.Count);
        Assert.Equal(37, legacySectionTags.Count);
        Assert.Contains("Customer_Name", legacyFieldTags);
        Assert.Contains("customer_name", legacyFieldTags);
        Assert.Contains("SLM_MinimumHostsToAutoGenerateAsDataCentre", legacyFieldTags);
        Assert.Contains("account.name", variableKeys);
        Assert.Contains("orbit.latestCheck.status", variableKeys);
    }

    [Fact]
    public async Task Templates_ReturnsSeeded6_PreviewReturnsHtml_AndTestPdfReturnsPdfBytes()
    {
        var client = factory.CreateBrowserClient();
        var listRes = await client.GetAsync("/api/document-studio/templates");
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);

        var listBody = await listRes.Content.ReadFromJsonAsync<JsonObject>();
        var templates = listBody!["templates"]!.AsArray();
        Assert.True(templates.Count >= 6);

        var names = templates.Select(t => (string?)t!["name"]).ToList();
        foreach (var expected in new[]
                 {
                     "Classic Snow Healthcheck",
                     "Classic Snow BuildSheet",
                     "Atlas Healthcheck",
                     "Atlas Buildsheet",
                     "Standard Consultancy",
                     "Statement of Work",
                     "ORBIT QBR Pack"
                 })
        {
            Assert.Contains(expected, names);
        }

        var healthcheckId = (string?)templates.First(t => (string?)t!["name"] == "Classic Snow Healthcheck")!["id"];
        Assert.False(string.IsNullOrWhiteSpace(healthcheckId));

        // Preview returns rendered A4 HTML
        var previewRes = await client.PostAsJsonAsync($"/api/document-studio/templates/{healthcheckId}/preview", new { });
        Assert.Equal(HttpStatusCode.OK, previewRes.StatusCode);

        var previewBody = await previewRes.Content.ReadFromJsonAsync<JsonObject>();
        var combinedHtml = (string?)previewBody!["combinedPreviewHtml"];
        var indexHtml = (string?)previewBody["indexHtml"];
        Assert.Contains("@page", combinedHtml);
        Assert.Contains("A4 portrait", combinedHtml);
        Assert.Contains("data:image/png;base64,", combinedHtml);
        Assert.Contains("<!DOCTYPE html>", indexHtml);
        Assert.NotEmpty(previewBody["tocEntries"]!.AsArray());

        // Test PDF returns application/pdf bytes (%PDF-1.4)
        var pdfRes = await client.PostAsJsonAsync($"/api/document-studio/templates/{healthcheckId}/test-pdf", new { });
        Assert.Equal(HttpStatusCode.OK, pdfRes.StatusCode);
        Assert.Equal("application/pdf", pdfRes.Content.Headers.ContentType?.MediaType);

        var pdfBytes = await pdfRes.Content.ReadAsByteArrayAsync();
        var pdfHeader = Encoding.ASCII.GetString(pdfBytes, 0, Math.Min(8, pdfBytes.Length));
        Assert.StartsWith("%PDF-1.4", pdfHeader);
    }

    [Fact]
    public async Task Templates_SaveShowWhenRulesRoundTrip_AndRejectUnknownOps()
    {
        var client = factory.CreateBrowserClient(); // #236: writes need the X-Requested-With header
        const string schemaJson = """
            { "sections": [ { "sectionKey": "scope", "moduleKey": "Sow", "title": "Scope",
              "blocks": [ { "type": "HeadingNarrative", "title": "On-site",
                            "showWhen": { "any": [ { "field": "deliveryMode", "op": "equals", "value": "On-site" } ] } } ] } ] }
            """;

        var created = await client.PostAsJsonAsync("/api/document-studio/templates",
            new { name = $"SOW rules {Guid.NewGuid():N}", documentType = "Standard Consultancy", targetApp = "samsync", schemaJson });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var body = await created.Content.ReadFromJsonAsync<JsonObject>();
        var rule = body!["schema"]!["sections"]![0]!["blocks"]![0]!["showWhen"]!["any"]![0]!;
        Assert.Equal("deliveryMode", (string?)rule["field"]);
        Assert.Equal("On-site", (string?)rule["value"]);

        var bad = await client.PostAsJsonAsync("/api/document-studio/templates",
            new { name = "SOW bad rule", documentType = "Standard Consultancy", targetApp = "samsync",
                  schemaJson = schemaJson.Replace("\"equals\"", "\"eval\"") });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Assets_AcceptsValidPng_RejectsSvgAndOversizedPayloads()
    {
        var client = factory.CreateBrowserClient();

        // 1. Valid PNG upload
        using (var form = new MultipartFormDataContent())
        {
            var fileContent = new ByteArrayContent(MinimalValidPng);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(fileContent, "file", "test-logo.png");
            form.Add(new StringContent("Test Studio Logo"), "name");
            form.Add(new StringContent($"test-logo-{Guid.NewGuid():N}"[..20]), "assetKey");

            var uploadRes = await client.PostAsync("/api/document-studio/assets", form);
            Assert.Equal(HttpStatusCode.Created, uploadRes.StatusCode);

            var uploaded = await uploadRes.Content.ReadFromJsonAsync<JsonObject>();
            var assetId = (string?)uploaded!["id"];
            Assert.Equal("image/png", (string?)uploaded["contentType"]);

            // Fetch raw bytes
            var rawRes = await client.GetAsync($"/api/document-studio/assets/{assetId}/raw");
            Assert.Equal(HttpStatusCode.OK, rawRes.StatusCode);
            Assert.Equal("image/png", rawRes.Content.Headers.ContentType?.MediaType);
            var rawBytes = await rawRes.Content.ReadAsByteArrayAsync();
            Assert.Equal(MinimalValidPng, rawBytes);

            // Clean up
            var delRes = await client.DeleteAsync($"/api/document-studio/assets/{assetId}");
            Assert.Equal(HttpStatusCode.NoContent, delRes.StatusCode);
        }

        // 2. Reject SVG via image/svg+xml
        using (var svgForm = new MultipartFormDataContent())
        {
            var svgContent = new ByteArrayContent(Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"));
            svgContent.Headers.ContentType = new MediaTypeHeaderValue("image/svg+xml");
            svgForm.Add(svgContent, "file", "evil.svg");

            var svgRes = await client.PostAsync("/api/document-studio/assets", svgForm);
            Assert.Equal(HttpStatusCode.BadRequest, svgRes.StatusCode);
        }

        // 3. Reject SVG payload disguised with image/png MIME & filename
        using (var spoofedSvgForm = new MultipartFormDataContent())
        {
            var svgContent = new ByteArrayContent(Encoding.UTF8.GetBytes("<svg onload=\"alert(1)\"></svg>"));
            svgContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            spoofedSvgForm.Add(svgContent, "file", "spoofed.png");

            var spoofRes = await client.PostAsync("/api/document-studio/assets", spoofedSvgForm);
            Assert.Equal(HttpStatusCode.BadRequest, spoofRes.StatusCode);
        }

        // 4. Reject > 2 MB payload (400 or 413)
        using (var largeForm = new MultipartFormDataContent())
        {
            var oversized = new byte[HtmlSanitizer.MaxRasterAssetBytes + 1];
            Array.Copy(MinimalValidPng, oversized, MinimalValidPng.Length);
            var largeContent = new ByteArrayContent(oversized);
            largeContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            largeForm.Add(largeContent, "file", "too-big.png");

            var largeRes = await client.PostAsync("/api/document-studio/assets", largeForm);
            Assert.True(
                largeRes.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge,
                $"Expected 400 or 413 for >2MB payload, got {(int)largeRes.StatusCode}");
        }
    }

    [Fact]
    public async Task CloneAndPublish_WorkAndEnforceAdminOnlyAuthorization()
    {
        var adminClient = factory.CreateBrowserClient();
        var listBody = await adminClient.GetFromJsonAsync<JsonObject>("/api/document-studio/templates");
        var sourceId = (string?)listBody!["templates"]!.AsArray()[0]!["id"];
        Assert.False(string.IsNullOrWhiteSpace(sourceId));

        // Non-admin role (Consultant) rejected with 403 across Document Studio endpoints
        var nonAdminClient = factory.CreateBrowserClient();
        nonAdminClient.DefaultRequestHeaders.Add("X-Demo-Role", "Consultant");

        Assert.Equal(HttpStatusCode.Forbidden, (await nonAdminClient.GetAsync("/api/document-studio/variables")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nonAdminClient.GetAsync("/api/document-studio/templates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nonAdminClient.PostAsync($"/api/document-studio/templates/{sourceId}/clone", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await nonAdminClient.PostAsync($"/api/document-studio/templates/{sourceId}/publish", null)).StatusCode);

        using (var form = new MultipartFormDataContent())
        {
            var fileContent = new ByteArrayContent(MinimalValidPng);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(fileContent, "file", "blocked.png");
            Assert.Equal(HttpStatusCode.Forbidden, (await nonAdminClient.PostAsync("/api/document-studio/assets", form)).StatusCode);
        }

        // Admin can clone and publish
        var cloneRes = await adminClient.PostAsync($"/api/document-studio/templates/{sourceId}/clone", null);
        Assert.Equal(HttpStatusCode.Created, cloneRes.StatusCode);

        var cloned = await cloneRes.Content.ReadFromJsonAsync<JsonObject>();
        var cloneId = (string?)cloned!["id"];
        Assert.Equal("Draft", (string?)cloned["status"]);
        Assert.Equal(1, (int?)cloned["version"]);
        Assert.Contains("(Copy)", (string?)cloned["name"]);

        var publishRes = await adminClient.PostAsync($"/api/document-studio/templates/{cloneId}/publish", null);
        Assert.Equal(HttpStatusCode.OK, publishRes.StatusCode);

        var published = await publishRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Published", (string?)published!["status"]);
        Assert.NotNull(published["publishedAt"]);

        // Re-publishing increments version
        var republishRes = await adminClient.PostAsync($"/api/document-studio/templates/{cloneId}/publish", null);
        Assert.Equal(HttpStatusCode.OK, republishRes.StatusCode);
        var republished = await republishRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(2, (int?)republished!["version"]);

        // Clean up cloned template
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/document-studio/templates/{cloneId}")).StatusCode);
    }
}
