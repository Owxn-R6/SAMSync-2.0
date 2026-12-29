using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class ConnectorAdaptersTests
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

    [Fact]
    public async Task ServiceNowAdapter_TestPollAndOutbound_EnforcesUtcWatermarkFieldsAndLoopTags()
    {
        var validator = CreateValidator();
        var mockHandler = new MockHttpMessageHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            if (req.Method == HttpMethod.Post && path == "/oauth_token.do")
            {
                return JsonResponse(new { access_token = "snow-oauth-token-123", expires_in = 3600 });
            }

            if (req.Method == HttpMethod.Get && path.StartsWith("/api/now/table/sys_user", StringComparison.Ordinal))
            {
                Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
                Assert.Equal("snow-oauth-token-123", req.Headers.Authorization?.Parameter);
                return JsonResponse(new { result = new[] { new { sys_id = "usr-1" } } });
            }

            if (req.Method == HttpMethod.Get && path.StartsWith("/api/now/table/sn_customerservice_case", StringComparison.Ordinal))
            {
                var decoded = Uri.UnescapeDataString(path);
                // Non-UTC watermark "2026-12-01T11:30:00+02:00" must normalize to UTC "2026-12-01 09:30:00", less the 2 minute overlap
                Assert.Contains("sys_updated_on>=2026-12-01 09:28:00^ORDERBYsys_updated_on^ORDERBYsys_id", decoded);
                Assert.Contains("sysparm_fields=sys_id,number,short_description,sys_updated_on,u_samsync_sync_origin", decoded);
                Assert.Contains("sysparm_display_value=all", decoded);
                Assert.Contains("sysparm_exclude_reference_link=true", decoded);

                return JsonResponse(new
                {
                    result = new object[]
                    {
                        new
                        {
                            sys_id = "case-echo-1",
                            number = "CS0001001",
                            short_description = "Echo from SAMSync",
                            u_samsync_sync_origin = "SAMSyncOrbit",
                            correlation_id = "samsync:00000000-0000-0000-0000-000000000001",
                            sys_updated_on = "2026-12-01 10:00:00"
                        },
                        new
                        {
                            sys_id = "case-inbound-2",
                            number = "CS0001002",
                            short_description = "External update",
                            u_samsync_sync_origin = "",
                            sys_updated_on = "2026-12-01 10:15:00"
                        }
                    }
                });
            }

            if ((req.Method == HttpMethod.Post || req.Method == HttpMethod.Patch) &&
                path.StartsWith("/api/now/table/sn_customerservice_case", StringComparison.Ordinal))
            {
                return JsonResponse(new
                {
                    result = new
                    {
                        sys_id = "sn-created-sys-id-99",
                        number = "CS0009999"
                    }
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var adapter = new ServiceNowConnectorAdapter(validator, new MockConnectorHttpClientFactory(mockHandler), sendingEnabled: true);
        var ctx = new ConnectorConnectionContext(
            ConnectionId: Guid.NewGuid(),
            PlatformType: "ServiceNow",
            BaseUrl: "https://demo.service-now.com",
            AuthMode: "OAuthClientCredentials",
            TenantOrSiteKey: null,
            Credentials: new ConnectorCredentials(
                ClientId: "cid",
                ClientSecret: "csec",
                TokenUrl: "https://demo.service-now.com/oauth_token.do"));

        var testRes = await adapter.TestConnectionAsync(ctx);
        Assert.True(testRes.Succeeded);
        Assert.Equal(200, testRes.HttpStatusCode);

        var pollRes = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest(
            DatasetKey: "cases",
            SelectedFields: ["sys_id", "number", "short_description"],
            Watermark: "2026-12-01T11:30:00+02:00"));

        Assert.True(pollRes.Succeeded);
        Assert.Equal(1, pollRes.SkippedEchoCount);
        Assert.Single(pollRes.Records);
        Assert.Equal("case-inbound-2", pollRes.Records[0].ExternalId);
        Assert.Equal("2026-12-01 10:15:00", pollRes.NextWatermark);

        // Outbound Create injects correlation_id; Create and Update both inject u_samsync_sync_origin
        var jobId = Guid.NewGuid();
        var outboundCreate = await adapter.PushOutboundAsync(ctx, new ConnectorOutboundRequest(
            JobId: jobId,
            EntityTable: "shared.cases",
            EntityId: Guid.NewGuid(),
            Operation: "Create",
            ExternalId: null,
            PayloadJson: """{"short_description":"Customer escalation"}"""));

        Assert.True(outboundCreate.Succeeded);
        Assert.Equal("sn-created-sys-id-99", outboundCreate.ExternalId);
        Assert.Equal("CS0009999", outboundCreate.ExternalNumber);

        var postReq = mockHandler.CapturedBodies.Last();
        using var postDoc = JsonDocument.Parse(postReq);
        Assert.Equal($"samsync:{jobId:D}", postDoc.RootElement.GetProperty("correlation_id").GetString());
        Assert.Equal("SAMSyncOrbit", postDoc.RootElement.GetProperty("u_samsync_sync_origin").GetString());

        var patchRes = await adapter.PushOutboundAsync(ctx, new ConnectorOutboundRequest(
            JobId: jobId,
            EntityTable: "shared.cases",
            EntityId: Guid.NewGuid(),
            Operation: "Update",
            ExternalId: "sn-created-sys-id-99",
            PayloadJson: """{"state":"Resolved"}"""));
        Assert.True(patchRes.Succeeded);
        Assert.Equal(HttpMethod.Patch, mockHandler.CapturedMethods.Last());
        using (var patchDoc = JsonDocument.Parse(mockHandler.CapturedBodies.Last()))
        {
            // Issue #447: an update never replaces the label the case was raised with (e.g. ORBIT|<problem>)
            Assert.False(patchDoc.RootElement.TryGetProperty("correlation_id", out _));
            Assert.Equal("SAMSyncOrbit", patchDoc.RootElement.GetProperty("u_samsync_sync_origin").GetString());
        }

        // An update with a blank correlation_id doesn't clear ServiceNow's; one the caller gives is kept
        foreach (var (given, expected) in new[] { ("\"\"", (string?)null), ("null", null), ("\"ORBIT|disk-full\"", "ORBIT|disk-full") })
        {
            var res = await adapter.PushOutboundAsync(ctx, new ConnectorOutboundRequest(
                JobId: jobId,
                EntityTable: "shared.cases",
                EntityId: Guid.NewGuid(),
                Operation: "Update",
                ExternalId: "sn-created-sys-id-99",
                PayloadJson: $$"""{"state":"Resolved","correlation_id":{{given}}}"""));
            Assert.True(res.Succeeded);
            using var doc = JsonDocument.Parse(mockHandler.CapturedBodies.Last());
            Assert.Equal(expected, doc.RootElement.TryGetProperty("correlation_id", out var c) ? c.GetString() : null);
        }

        // Issue #369: a correlation_id the caller set (ORBIT's ORBIT|<problem>) is kept; a blank one still falls back
        foreach (var (given, expected) in new[] { ("\"ORBIT|disk-full\"", "ORBIT|disk-full"), ("\"  \"", $"samsync:{jobId:D}"), ("null", $"samsync:{jobId:D}") })
        {
            var res = await adapter.PushOutboundAsync(ctx, new ConnectorOutboundRequest(
                JobId: jobId,
                EntityTable: "shared.cases",
                EntityId: Guid.NewGuid(),
                Operation: "Create",
                ExternalId: null,
                PayloadJson: $$"""{"short_description":"From ORBIT","correlation_id":{{given}}}"""));
            Assert.True(res.Succeeded);
            using var doc = JsonDocument.Parse(mockHandler.CapturedBodies.Last());
            Assert.Equal(expected, doc.RootElement.GetProperty("correlation_id").GetString());
            Assert.Equal("SAMSyncOrbit", doc.RootElement.GetProperty("u_samsync_sync_origin").GetString());
        }
    }

    [Fact]
    public async Task AllAdapters_BlockSsrfOnTokenUrlAndNextLink()
    {
        var validator = CreateValidator();

        // 1. TokenUrl SSRF check (IMDS)
        var tokenHandler = new MockHttpMessageHandler(_ => JsonResponse(new { }));
        var snowAdapter = new ServiceNowConnectorAdapter(validator, new MockConnectorHttpClientFactory(tokenHandler));
        var badTokenCtx = new ConnectorConnectionContext(
            Guid.NewGuid(),
            "ServiceNow",
            "https://demo.service-now.com",
            "OAuthClientCredentials",
            null,
            new ConnectorCredentials(ClientId: "a", ClientSecret: "b", TokenUrl: "https://169.254.169.254/oauth_token"));

        var tokenBlocked = await snowAdapter.TestConnectionAsync(badTokenCtx);
        Assert.False(tokenBlocked.Succeeded);
        Assert.True(tokenBlocked.BlockedBySsrf);
        Assert.Empty(tokenHandler.CapturedMethods);

        // 2. Pagination nextLink SSRF check (generic REST adapter; Snow Atlas has its own reader now, tested in SamSync.Automation.Tests)
        var atlasHandler = new MockHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/oauth/token")
                return JsonResponse(new { access_token = "atlas-tok" });

            return JsonResponse(new
            {
                items = new[] { new { tenantId = "t-1", slug = "acme", name = "Acme", updatedAt = "2026-12-01T10:00:00Z" } },
                nextLink = "http://127.0.0.1:8080/steal-secrets"
            });
        });

        var atlasAdapter = new GenericRestOAuth2ConnectorAdapter(validator, new MockConnectorHttpClientFactory(atlasHandler), "CustomRest");
        var atlasCtx = new ConnectorConnectionContext(
            Guid.NewGuid(),
            "CustomRest",
            "https://api.snowatlas.example",
            "OAuthClientCredentials",
            null,
            new ConnectorCredentials(ClientId: "c", ClientSecret: "s"));

        var atlasPoll = await atlasAdapter.PollDatasetAsync(atlasCtx, new ConnectorPollRequest("tenants"));
        Assert.False(atlasPoll.Succeeded);
        Assert.True(atlasPoll.BlockedBySsrf);
        Assert.Equal(2, atlasHandler.CapturedMethods.Count); // token + page 1 only; nextLink never requested

        // 3. ServiceNow Link header SSRF check
        var snowLinkHandler = new MockHttpMessageHandler(_ =>
        {
            var resp = JsonResponse(new
            {
                result = new[] { new { sys_id = "acct-1", name = "Contoso", sys_updated_on = "2026-12-01 08:00:00" } }
            });
            resp.Headers.TryAddWithoutValidation("Link", "<https://169.254.169.254/latest/meta-data>; rel=\"next\"");
            return resp;
        });

        var snowLinkAdapter = new ServiceNowConnectorAdapter(validator, new MockConnectorHttpClientFactory(snowLinkHandler));
        var snowLinkCtx = new ConnectorConnectionContext(
            Guid.NewGuid(), "ServiceNow", "https://demo.service-now.com", "BearerToken", null,
            new ConnectorCredentials(BearerToken: "tok"));
        var snowLinkPoll = await snowLinkAdapter.PollDatasetAsync(snowLinkCtx, new ConnectorPollRequest("accounts"));
        Assert.False(snowLinkPoll.Succeeded);
        Assert.True(snowLinkPoll.BlockedBySsrf);
        Assert.Single(snowLinkHandler.CapturedMethods);

        // 4. Cross-host pagination nextLink rejection (even for another valid public HTTPS host)
        var crossHostHandler = new MockHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/oauth/token")
                return JsonResponse(new { access_token = "atlas-tok" });

            return JsonResponse(new
            {
                items = new[] { new { tenantId = "t-1", slug = "acme", name = "Acme", updatedAt = "2026-12-01T10:00:00Z" } },
                nextLink = "https://attacker.public.example/steal-bearer-token?page=2"
            });
        });

        var crossHostAtlas = new GenericRestOAuth2ConnectorAdapter(validator, new MockConnectorHttpClientFactory(crossHostHandler), "CustomRest");
        var crossHostPoll = await crossHostAtlas.PollDatasetAsync(atlasCtx, new ConnectorPollRequest("tenants"));
        Assert.False(crossHostPoll.Succeeded);
        Assert.True(crossHostPoll.BlockedBySsrf);
        Assert.Equal(2, crossHostHandler.CapturedMethods.Count); // token + page 1 only; cross-host nextLink never requested

        // 5. CustomHeaders secret values are scrubbed from HTTP error responses
        var customHeaderErrHandler = new MockHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("Rejected token custom-secret-hdr-999", Encoding.UTF8, "text/plain")
            });
        var customHeaderAdapter = new GenericRestOAuth2ConnectorAdapter(validator, new MockConnectorHttpClientFactory(customHeaderErrHandler), "CustomRest");
        var customHeaderCtx = new ConnectorConnectionContext(
            Guid.NewGuid(), "CustomRest", "https://custom.api.example", "BearerToken", null,
            new ConnectorCredentials(BearerToken: "bt-1", CustomHeaders: new Dictionary<string, string> { ["X-Tenant-Auth"] = "custom-secret-hdr-999" }));
        var customHeaderRes = await customHeaderAdapter.TestConnectionAsync(customHeaderCtx);
        Assert.False(customHeaderRes.Succeeded);
        Assert.DoesNotContain("custom-secret-hdr-999", customHeaderRes.Message);
        Assert.Contains("[REDACTED]", customHeaderRes.Message);
    }

    [Fact]
    public async Task SnowSlm_Aternity_And_GenericRestAdapters_PollSuccessfully()
    {
        var validator = CreateValidator();

        // SnowSLM
        var slmHandler = new MockHttpMessageHandler(req =>
        {
            Assert.Equal("slm-api-key", req.Headers.GetValues("X-API-Key").Single());
            if (req.RequestUri!.AbsolutePath == "/api/customers")
                return JsonResponse(new { items = new[] { new { customerId = "c1", customerName = "Fabrikam", serverName = "SLM-01", appVersion = "9.34", updatedAt = "2026-12-10T10:00:00Z" } } });
            if (req.RequestUri.AbsolutePath == "/api/customers/c1/computers")
                return JsonResponse(new { Meta = new { Count = 1 }, Body = new[] { new { Status = "Active", OperatingSystem = "Windows 11", ClientVersion = "7.3.0", LastScanDate = "2026-12-25T10:00:00Z" } } });
            if (req.RequestUri.AbsolutePath is "/api/customers/c1/users" or "/api/customers/c1/applications" or "/api/customers/c1/licenses")
                return JsonResponse(new { Meta = new { Count = 0 }, Body = Array.Empty<object>() });
            if (req.RequestUri.AbsolutePath == "/api/health-metrics")
                return JsonResponse(new { items = new[] { new { customerId = "c1", totalDevices = 200, activeDevices = 195, staleDevices = 5, quarantineCount = 0, dujStatus = "OK", updatedAt = "2026-12-10T11:00:00Z" } } });
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var slm = new SnowSlmConnectorAdapter(validator, new MockConnectorHttpClientFactory(slmHandler));
        var slmCtx = new ConnectorConnectionContext(Guid.NewGuid(), "SnowSLM", "https://slm.example.com", "BasicApiKey", "c1", new ConnectorCredentials(ApiKey: "slm-api-key", Username: "svc", Password: "pw"));
        Assert.True((await slm.TestConnectionAsync(slmCtx)).Succeeded);
        Assert.Single((await slm.PollDatasetAsync(slmCtx, new("customers"))).Records);
        Assert.Single((await slm.PollDatasetAsync(slmCtx, new("technical_health"))).Records);
        Assert.Single((await slm.PollDatasetAsync(slmCtx, new("health_metrics"))).Records);

        // Aternity (OData pagination)
        var aternityHandler = new MockHttpMessageHandler(req =>
        {
            if (req.RequestUri!.PathAndQuery.Contains("page=2", StringComparison.Ordinal))
            {
                return JsonResponse(new { value = new[] { new { accountCode = "ACC2", totalDevices = 50, activeDevices = 48, staleDevices = 2, techHealthScore = 91.5, updatedAt = "2026-12-10T13:00:00Z" } } });
            }

            return JsonResponse(new
            {
                value = new[] { new { accountCode = "ACC1", totalDevices = 100, activeDevices = 98, staleDevices = 2, techHealthScore = 95.0, updatedAt = "2026-12-10T12:00:00Z" } },
                @odata_nextLink = (string?)null
            }.ToDictionaryForOData("https://eu.aternity.example/aternity.odata/v2/DEVICES?page=2"));
        });
        var aternity = new AternityConnectorAdapter(validator, new MockConnectorHttpClientFactory(aternityHandler));
        var aternityCtx = new ConnectorConnectionContext(Guid.NewGuid(), "Aternity", "https://eu.aternity.example", "BearerToken", null, new ConnectorCredentials(BearerToken: "at-tok"));
        Assert.True((await aternity.TestConnectionAsync(aternityCtx)).Succeeded);
        var aternityPoll = await aternity.PollDatasetAsync(aternityCtx, new("device_health"));
        Assert.True(aternityPoll.Succeeded);
        Assert.Equal(2, aternityPoll.Records.Count);

        // GenericRestOAuth2 (CustomRest & FlexeraOne)
        var restHandler = new MockHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/oauth/token")
                return JsonResponse(new { access_token = "rest-tok" });
            if (req.RequestUri.AbsolutePath == "/v1/custom")
                return JsonResponse(new { data = new { rows = new[] { new { customId = "row-1", modified = "2026-12-11T08:00:00Z", val = 42 } } } });
            if (req.RequestUri.AbsolutePath == "/api/v1/inventory")
                return JsonResponse(new { items = new[] { new { orgId = "org-99", orgName = "Northwind", deviceCount = 120, activeCount = 118, updatedAt = "2026-12-11T09:00:00Z" } } });
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var customRest = new GenericRestOAuth2ConnectorAdapter(validator, new MockConnectorHttpClientFactory(restHandler), "CustomRest");
        var customCtx = new ConnectorConnectionContext(
            Guid.NewGuid(), "CustomRest", "https://custom.api.example", "OAuthClientCredentials", null,
            new ConnectorCredentials(ClientId: "cid", ClientSecret: "csec", Scope: "read:all"),
            MetadataJson: """{"endpointPath":"/v1/custom","testPath":"/v1/custom","itemsJsonPath":"data.rows","externalIdField":"customId","updatedAtField":"modified"}""");
        Assert.True((await customRest.TestConnectionAsync(customCtx)).Succeeded);
        var customPoll = await customRest.PollDatasetAsync(customCtx, new("records", Watermark: "2026-12-01T00:00:00Z"));
        Assert.True(customPoll.Succeeded);
        Assert.Single(customPoll.Records);
        Assert.Equal("row-1", customPoll.Records[0].ExternalId);

        var flexera = new GenericRestOAuth2ConnectorAdapter(validator, new MockConnectorHttpClientFactory(restHandler), "FlexeraOne");
        var flexeraCtx = new ConnectorConnectionContext(
            Guid.NewGuid(), "FlexeraOne", "https://api.flexera.example", "OAuthClientCredentials", null,
            new ConnectorCredentials(ClientId: "fcid", ClientSecret: "fcsec"));
        var flexeraPoll = await flexera.PollDatasetAsync(flexeraCtx, new("inventory_summary"));
        Assert.True(flexeraPoll.Succeeded);
        Assert.Single(flexeraPoll.Records);
        Assert.Equal("org-99", flexeraPoll.Records[0].ExternalId);
    }

    private static HttpResponseMessage JsonResponse(object body)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };

    private sealed class PublicStubDnsResolver : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(new[] { IPAddress.Parse("198.51.100.25") });
    }

    private sealed class MockConnectorHttpClientFactory(MockHttpMessageHandler handler) : IConnectorHttpClientFactory
    {
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null)
            => new(handler, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(10) };
    }

    private sealed class MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpMethod> CapturedMethods { get; } = [];
        public List<string> CapturedBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedMethods.Add(request.Method);
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            CapturedBodies.Add(body);
            return responder(request);
        }
    }
}

internal static class ODataTestExtensions
{
    public static Dictionary<string, object?> ToDictionaryForOData(this object obj, string nextLink)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(obj));
        var dict = new Dictionary<string, object?>
        {
            ["value"] = JsonSerializer.Deserialize<object>(doc.RootElement.GetProperty("value").GetRawText()),
            ["@odata.nextLink"] = nextLink
        };
        return dict;
    }
}
