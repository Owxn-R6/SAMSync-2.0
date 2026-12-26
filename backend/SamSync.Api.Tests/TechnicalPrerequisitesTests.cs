using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class TechnicalPrerequisitesTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class CapturingPdfRenderer(bool fail = false) : IPdfRenderer
    {
        public string CapturedHtml { get; private set; } = string.Empty;

        public Task<byte[]> RenderHtmlToPdfAsync(
            RenderedDocumentBundle bundle,
            PdfRenderOptions? options = null,
            CancellationToken ct = default)
        {
            if (fail)
            {
                throw new HttpRequestException("Gotenberg down", null, HttpStatusCode.ServiceUnavailable);
            }

            CapturedHtml = bundle.IndexHtml;
            return Task.FromResult(Encoding.ASCII.GetBytes("%PDF-1.4\n%Test\n%%EOF\n"));
        }
    }

    [Fact]
    public async Task GetOptions_ReturnsSupportedPlatformsConnectorsAndLocalComponents()
    {
        var client = factory.CreateClient();
        var res = await client.GetAsync("/api/document-generation/prerequisites/options");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.NotNull(body);
        var platforms = body!["platforms"]!.AsArray().Select(x => (string?)x!["key"]).ToList();
        var connectors = body["connectors"]!.AsArray().Select(x => (string?)x!["key"]).ToList();
        var locals = body["localComponents"]!.AsArray().Select(x => (string?)x!["key"]).ToList();

        Assert.Contains("snow-atlas", platforms);
        Assert.Contains("snow-license-manager", platforms);
        Assert.Contains("microsoft-365", connectors);
        Assert.Contains("inventory-gateway", locals);
    }

    [Fact]
    public async Task Endpoints_EnforceAuthenticationAndDocumentsReadScope()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var store = app.Services.GetRequiredService<InMemoryStore>();
        var apiAuth = app.Services.GetRequiredService<ApiClientAuthService>();

        var limitedClient = new SharedApiClient
        {
            Id = Guid.NewGuid(),
            Name = "Cases Only",
            ClientId = "cases-only-client",
            PermissionsJson = UnifiedApiPermissionCatalog.SerializePermissions(
                new Dictionary<string, string> { ["cases"] = UnifiedApiPermissionCatalog.LevelRead }),
            IsActive = true,
        };
        store.ApiClients.Add(limitedClient);
        var limitedToken = apiAuth.IssueAccessToken(limitedClient, out _);

        // 401 on invalid bearer token
        var unauth = app.CreateClient();
        unauth.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await unauth.GetAsync("/api/document-generation/prerequisites/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await unauth.PostAsJsonAsync("/api/document-generation/projects/prj-001/prerequisites-pdf", new { })).StatusCode);

        // 403 when API client lacks documents:read scope
        var forbidden = app.CreateClient();
        forbidden.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", limitedToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.GetAsync("/api/document-generation/prerequisites/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.PostAsJsonAsync("/api/document-generation/projects/prj-001/prerequisites-pdf", new { })).StatusCode);
    }

    [Fact]
    public async Task GeneratePdf_UnknownProject_Returns404()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        var res = await client.PostAsJsonAsync("/api/document-generation/projects/prj-does-not-exist/prerequisites-pdf", new { });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Theory]
    [InlineData("unknown-platform", null, null)]
    [InlineData(null, "unknown-connector", null)]
    [InlineData(null, null, "unknown-local")]
    public async Task GeneratePdf_InvalidOptions_Return400(string? platform, string? connector, string? local)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        var res = await client.PostAsJsonAsync("/api/document-generation/projects/prj-001/prerequisites-pdf", new
        {
            platform,
            connectors = connector is null ? null : new[] { connector },
            localComponents = local is null ? null : new[] { local },
        });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task GeneratePdf_ValidSelection_ReturnsPdfAndRendersOnlySelectedOptions()
    {
        var capture = new CapturingPdfRenderer();
        await using var app = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(services => services.AddSingleton<IPdfRenderer>(capture)));

        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        var res = await client.PostAsJsonAsync("/api/document-generation/projects/prj-001/prerequisites-pdf", new
        {
            platform = "snow-license-manager",
            connectors = new[] { "microsoft-365" },
            localComponents = new[] { "inventory-gateway" },
        });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/pdf", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition?.DispositionType);
        Assert.EndsWith(".pdf", res.Content.Headers.ContentDisposition?.FileNameStar ?? res.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

        var bytes = await res.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-1.4", Encoding.ASCII.GetString(bytes, 0, Math.Min(8, bytes.Length)));

        Assert.Contains("Northbridge Financial Group", capture.CapturedHtml);
        Assert.Contains("Northbridge Q4 Snow Healthcheck", capture.CapturedHtml);
        Assert.Contains("ORD-91002", capture.CapturedHtml);
        Assert.Contains("Snow License Manager", capture.CapturedHtml);
        Assert.Contains("Microsoft 365", capture.CapturedHtml);
        Assert.Contains("Inventory Gateway / SIM Server", capture.CapturedHtml);

        Assert.DoesNotContain("Adobe Creative Cloud", capture.CapturedHtml);
        Assert.DoesNotContain("Flexera One", capture.CapturedHtml);
        Assert.DoesNotContain("Endpoint Inventory Agents", capture.CapturedHtml);
    }

    [Fact]
    public async Task GeneratePdf_WhenPdfRendererFails_Returns503()
    {
        var failing = new CapturingPdfRenderer(fail: true);
        await using var app = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(services => services.AddSingleton<IPdfRenderer>(failing)));

        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        var res = await client.PostAsJsonAsync("/api/document-generation/projects/prj-001/prerequisites-pdf", new { });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
    }
}
