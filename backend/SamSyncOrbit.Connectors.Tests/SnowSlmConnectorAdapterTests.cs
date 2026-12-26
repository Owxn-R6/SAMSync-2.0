using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class SnowSlmConnectorAdapterTests
{
    private static OutboundUrlValidator CreateValidator(string? allowedPrivate = null)
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CONNECTOR_ALLOWED_PRIVATE_HOSTS"] = allowedPrivate
            })
            .Build();
        return new OutboundUrlValidator(new PublicStubDnsResolver(), cfg);
    }

    private static HttpResponseMessage JsonResponse(object payload, HttpStatusCode status = HttpStatusCode.OK)
        => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private static ConnectorConnectionContext SlmCtx(
        string baseUrl = "https://slm.example.com",
        string? cid = null,
        string? metadataJson = null) => new(
            Guid.NewGuid(),
            "SnowSLM",
            baseUrl,
            "BasicApiKey",
            cid,
            new ConnectorCredentials(Username: "svc-slm-api", Password: "super-secret-password"),
            MetadataJson: metadataJson);

    [Fact]
    public async Task TestConnection_RunsSixSteps_ParsesSlm9EnvelopeAndMsDates_WithoutLeakingPii()
    {
        var nowMs = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeMilliseconds();
        var oldMs = DateTimeOffset.UtcNow.AddDays(-120).ToUnixTimeMilliseconds();
        var requests = new List<string>();

        var handler = new MockHttpMessageHandler(req =>
        {
            requests.Add(req.RequestUri!.PathAndQuery);
            Assert.Equal("Basic", req.Headers.Authorization?.Scheme);
            Assert.Contains("$format=json", req.RequestUri.Query, StringComparison.Ordinal);

            return req.RequestUri.AbsolutePath switch
            {
                "/api/customers" => JsonResponse(new
                {
                    Meta = new { Count = 2 },
                    Body = new[]
                    {
                        new { CustomerId = 1, Name = "Contoso Ltd", SiteName = "UK" },
                        new { CustomerId = 2, Name = "Fabrikam PLC", SiteName = "UK" }
                    }
                }),
                "/api/customers/1/computers" => JsonResponse(new
                {
                    Meta = new { Count = 3 },
                    Body = new[]
                    {
                        new { HostName = "SECRET-LAPTOP-001", LastLoggedOnUser = "alice@contoso.test", Status = "Active", OperatingSystem = "Windows 11 Enterprise", ClientVersion = "7.3.1", LastScanDate = $"/Date({nowMs})/" },
                        new { HostName = "SECRET-UNIX-002", LastLoggedOnUser = "bob@contoso.test", Status = "Active", OperatingSystem = "IBM AIX 7.3", ClientVersion = "7.2.0", LastScanDate = $"/Date({oldMs})/" },
                        new { HostName = "SECRET-QUAR-003", LastLoggedOnUser = "charlie@contoso.test", Status = "Quarantined", OperatingSystem = "macOS 15", ClientVersion = "7.3.0", LastScanDate = $"/Date({nowMs})/" }
                    }
                }),
                "/api/customers/1/users" => JsonResponse(new { Meta = new { Count = 42 }, Body = new[] { new { UserName = "alice@contoso.test" } } }),
                "/api/customers/1/applications" => JsonResponse(new { Meta = new { Count = 18 }, Body = new[] { new { Name = "Microsoft 365" } } }),
                "/api/customers/1/licenses" => JsonResponse(new
                {
                    Meta = new { Count = 1 },
                    Body = new[]
                    {
                        new { LicenseId = "LIC-1", ApplicationName = "Microsoft 365 E3", Quantity = 100, Manufacturer = "Microsoft", ExpirationDate = "2027-06-30T00:00:00Z" }
                    }
                }),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        });

        var adapter = new SnowSlmConnectorAdapter(CreateValidator(), new MockConnectorHttpClientFactory(handler));
        var result = await adapter.TestConnectionAsync(SlmCtx());

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Steps);
        Assert.Equal(6, result.Steps!.Count);
        Assert.All(result.Steps, s => Assert.Equal("ok", s.State));
        Assert.Equal("Everything the SLM health reading needs is there.", result.Message);

        Assert.NotNull(result.Preview);
        var previewJson = JsonSerializer.Serialize(result.Preview);
        var stepsJson = JsonSerializer.Serialize(result.Steps);

        // No PII, hostnames, credentials or raw URLs in steps or preview
        Assert.DoesNotContain("SECRET-LAPTOP-001", previewJson);
        Assert.DoesNotContain("alice@contoso.test", previewJson);
        Assert.DoesNotContain("super-secret-password", previewJson);
        Assert.DoesNotContain("slm.example.com", stepsJson);

        Assert.Contains(result.Preview!.Figures, f => f.Label == "Active devices" && f.Value == "2");
        Assert.Contains(result.Preview.Figures, f => f.Label == "Quarantined devices" && f.Value == "1");
        Assert.Contains(result.Preview.Figures, f => f.Label == "Not seen for 90+ days" && f.Value == "1");
        Assert.Contains(result.Preview.Figures, f => f.Label == "Users" && f.Value == "42");
        Assert.Contains(result.Preview.Figures, f => f.Label == "Applications" && f.Value == "18");
        Assert.Contains(result.Preview.Figures, f => f.Label == "Licences" && f.Value == "1");
        Assert.Contains(result.Preview.Tables, t => t.Title == "Agent versions" && t.Rows.Any(r => r[0] == "unix 7.2"));
        Assert.Contains(result.Preview.Tables, t => t.Title == "Operating systems" && t.Rows.Any(r => r[0] == "Windows"));
        Assert.Contains(result.Preview.Tables, t => t.Title == "Licences" && t.Rows.Any(r => r[0] == "Microsoft 365 E3"));
    }

    [Fact]
    public async Task TestConnection_AllowsPartialOptionalFailures_AndRejectsBadAuthHtmlOrInvalidCid()
    {
        // Optional Users 403 and Applications 404 still succeed
        var partialHandler = new MockHttpMessageHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/customers" => JsonResponse(new { Body = new[] { new { CustomerId = "1", Name = "Acme" } } }),
            "/api/customers/1/computers" => JsonResponse(new { Meta = new { Count = 5 }, Body = Array.Empty<object>() }),
            "/api/customers/1/users" => new HttpResponseMessage(HttpStatusCode.Forbidden),
            "/api/customers/1/applications" => new HttpResponseMessage(HttpStatusCode.NotFound),
            "/api/customers/1/licenses" => JsonResponse(new { Meta = new { Count = 0 }, Body = Array.Empty<object>() }),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        var partialAdapter = new SnowSlmConnectorAdapter(CreateValidator(), new MockConnectorHttpClientFactory(partialHandler));
        var partial = await partialAdapter.TestConnectionAsync(SlmCtx());
        Assert.True(partial.Succeeded);
        Assert.Contains("optional", partial.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("bad", partial.Steps!.Single(s => s.Name == "Users").State);
        Assert.Equal("bad", partial.Steps!.Single(s => s.Name == "Applications").State);
        Assert.Equal("skip", partial.Steps!.Single(s => s.Name == "Licences").State);

        // 401 on Sign in stops immediately with friendly redacted message
        var authFailHandler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("bad password super-secret-password")
        });
        var authAdapter = new SnowSlmConnectorAdapter(CreateValidator(), new MockConnectorHttpClientFactory(authFailHandler));
        var authRes = await authAdapter.TestConnectionAsync(SlmCtx());
        Assert.False(authRes.Succeeded);
        Assert.DoesNotContain("super-secret-password", authRes.Message);
        Assert.DoesNotContain("slm.example.com", authRes.Message);
        Assert.Contains("API Users", authRes.Message);

        // HTML reply (non-JSON) reported cleanly
        var htmlHandler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html><body>IIS login page</body></html>", Encoding.UTF8, "text/html")
        });
        var htmlAdapter = new SnowSlmConnectorAdapter(CreateValidator(), new MockConnectorHttpClientFactory(htmlHandler));
        var htmlRes = await htmlAdapter.TestConnectionAsync(SlmCtx());
        Assert.False(htmlRes.Succeeded);
        Assert.Contains("not with JSON", htmlRes.Message);

        // Invalid Customer ID rejected before any HTTP call
        var zeroCalls = new CountingHttpHandler(_ => JsonResponse(new { Body = Array.Empty<object>() }));
        var cidAdapter = new SnowSlmConnectorAdapter(CreateValidator(), new MockConnectorHttpClientFactory(zeroCalls));
        var cidRes = await cidAdapter.TestConnectionAsync(SlmCtx(cid: "../etc/passwd"));
        Assert.False(cidRes.Succeeded);
        Assert.Equal(0, zeroCalls.CallCount);
    }

    [Fact]
    public async Task PollTechnicalHealth_SupportsSharedSpeMultipleCustomers_AndOptionalLicences()
    {
        var recentIso = DateTimeOffset.UtcNow.AddDays(-1).ToString("O");
        var handler = new MockHttpMessageHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/customers" => JsonResponse(new
            {
                Body = new[]
                {
                    new { CustomerId = "10", Name = "Alpha SPE" },
                    new { CustomerId = "20", Name = "Beta SPE" }
                }
            }),
            "/api/customers/10/computers" => JsonResponse(new
            {
                Meta = new { Count = 1 },
                Body = new[] { new { HostName = "ALPHA-PC", Status = "Active", OperatingSystem = "Windows 11", ClientVersion = "7.4.0", LastScanDate = recentIso } }
            }),
            "/api/customers/20/computers" => JsonResponse(new
            {
                Meta = new { Count = 2 },
                Body = new[]
                {
                    new { HostName = "BETA-PC-1", Status = "Active", OperatingSystem = "Ubuntu 24.04", ClientVersion = "7.3.2", LastScanDate = recentIso },
                    new { HostName = "BETA-PC-2", Status = "Inactive", OperatingSystem = "Ubuntu 24.04", ClientVersion = "7.3.2", LastScanDate = recentIso }
                }
            }),
            "/api/customers/10/licenses" => JsonResponse(new
            {
                Meta = new { Count = 1 },
                Body = new[] { new { LicenseId = "L-10", ApplicationName = "Snow Inventory", Quantity = 50, ExpirationDate = "2027-01-31" } }
            }),
            "/api/customers/20/licenses" => JsonResponse(new
            {
                Meta = new { Count = 0 },
                Body = Array.Empty<object>()
            }),
            _ => JsonResponse(new { Meta = new { Count = 0 }, Body = Array.Empty<object>() })
        });

        var adapter = new SnowSlmConnectorAdapter(CreateValidator(), new MockConnectorHttpClientFactory(handler));

        // readLicences = true includes licences array
        var withLic = await adapter.PollDatasetAsync(
            SlmCtx(metadataJson: """{"readLicences":true,"reportingDays":14}"""),
            new ConnectorPollRequest(SnowSlmDatasets.TechnicalHealth));
        Assert.True(withLic.Succeeded);
        Assert.Equal(2, withLic.Records.Count);

        using var doc10 = JsonDocument.Parse(withLic.Records.Single(r => r.ExternalId == "10").PayloadJson);
        Assert.Equal(1, doc10.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(14, doc10.RootElement.GetProperty("reportingDays").GetInt32());
        Assert.Single(doc10.RootElement.GetProperty("licences").EnumerateArray());
        Assert.DoesNotContain("ALPHA-PC", withLic.Records[0].PayloadJson);

        using var doc20 = JsonDocument.Parse(withLic.Records.Single(r => r.ExternalId == "20").PayloadJson);
        Assert.Equal(1, doc20.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(1, doc20.RootElement.GetProperty("inactive").GetInt32());

        // readLicences = false omits licences array
        var withoutLic = await adapter.PollDatasetAsync(
            SlmCtx(metadataJson: """{"readLicences":false}"""),
            new ConnectorPollRequest(SnowSlmDatasets.TechnicalHealth));
        Assert.True(withoutLic.Succeeded);
        using var docNoLic = JsonDocument.Parse(withoutLic.Records.Single(r => r.ExternalId == "10").PayloadJson);
        Assert.False(docNoLic.RootElement.TryGetProperty("licences", out _));
    }

    [Fact]
    public async Task PushOutbound_ReturnsReadOnlyFailure()
    {
        var adapter = new SnowSlmConnectorAdapter(CreateValidator());
        var res = await adapter.PushOutboundAsync(
            SlmCtx(),
            new ConnectorOutboundRequest(Guid.NewGuid(), "shared.accounts", Guid.NewGuid(), "Update", "1", "{}"));
        Assert.False(res.Succeeded);
        Assert.Contains("read-only", res.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConnectionSettings_RejectsUnsafePathOverrides()
    {
        var settings = SnowSlmConnectionSettings.Read("""
            {
              "targetPct": 999,
              "reportingDays": 99,
              "customersPath": "//evil.example/api",
              "computersPath": "/api/no-placeholder/computers",
              "usersPath": "/api/custom/{cid}/users",
              "applicationsPath": "/api/../secret/{cid}"
            }
            """);
        Assert.Equal(SnowSlmConnectionSettings.DefaultTargetPct, settings.TargetPct);
        Assert.Equal(SnowSlmConnectionSettings.DefaultReportingDays, settings.ReportingDays);
        Assert.Equal(SnowSlmConnectionSettings.DefaultCustomersPath, settings.CustomersPath);
        Assert.Equal(SnowSlmConnectionSettings.DefaultComputersPath, settings.ComputersPath);
        Assert.Equal("/api/custom/{cid}/users", settings.UsersPath);
        Assert.Equal(SnowSlmConnectionSettings.DefaultApplicationsPath, settings.ApplicationsPath);
    }

    private sealed class PublicStubDnsResolver : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(new[] { IPAddress.Parse("198.51.100.25") });
    }

    private sealed class MockConnectorHttpClientFactory(HttpMessageHandler handler) : IConnectorHttpClientFactory
    {
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null)
            => new(handler, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(10) };
    }

    private sealed class MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class CountingHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request));
        }
    }
}
