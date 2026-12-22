using Microsoft.AspNetCore.Hosting;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SamSyncOrbit.Connectors.Secrets;
using Xunit;

namespace Admin.Api.Tests;

public sealed class AdversarialAdminApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("Production", null)]
    [InlineData("Staging", null)]
    [InlineData("Development", "ca-samsync-dev")] // Azure dev runs as Development
    public void Startup_without_a_database_is_refused_outside_local_development(string environment, string? containerAppName)
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting("ConnectionStrings:Default", "");
            b.UseSetting("CONTAINER_APP_NAME", containerAppName);
        });

        var error = Assert.Throws<InvalidOperationException>(() => app.CreateClient());
        Assert.Contains("ConnectionStrings:Default must be set", error.Message);
    }

    [Fact]
    public async Task Local_development_still_starts_without_a_database()
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:Default", "");
        });

        var res = await app.CreateClient().GetAsync("/api/auth/me");
        Assert.Equal(System.Net.HttpStatusCode.OK, res.StatusCode);
    }

    private const string TestSigningKey = "test-signing-key-at-least-32-chars-0123456789";

    [Fact]
    public async Task PutConnection_MetadataOnly_PreservesStoredSecretInSecretStore_AndHint()
    {
        var client = factory.CreateBrowserClient();
        const string initialSecret = "prod-client-secret-7788";

        var createRes = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = "ServiceNow",
            displayName = "SN Adversarial",
            baseUrl = "https://adv.service-now.com",
            authMode = "OAuthClientCredentials",
            credentials = new
            {
                clientId = "sn-client-adv",
                clientSecret = initialSecret,
                tokenUrl = "https://adv.service-now.com/oauth_token.do"
            }
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<JsonObject>();
        var connId = Guid.Parse((string)created!["id"]!);

        Assert.True((bool?)created["hasCredentials"]);
        Assert.Equal("sn-client-adv", (string?)created["clientIdDisplay"]);
        Assert.Equal("••••7788", (string?)created["secretHint"]);

        // Metadata-only PUT omitting credentials entirely
        var put1 = await client.PutAsJsonAsync($"/api/connections/{connId}", new
        {
            platformType = "ServiceNow",
            displayName = "SN Adversarial Updated",
            baseUrl = "https://adv.service-now.com",
            authMode = "OAuthClientCredentials",
            rateLimitRpm = 240,
            isEnabled = false
        });
        Assert.Equal(HttpStatusCode.OK, put1.StatusCode);
        var put1Body = await put1.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)put1Body!["hasCredentials"]);
        Assert.Equal("sn-client-adv", (string?)put1Body["clientIdDisplay"]);
        Assert.Equal("••••7788", (string?)put1Body["secretHint"]);

        // Verify the underlying IConnectorSecretStore still holds the intact secret
        using (var scope = factory.Services.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>();
            var stored = await store.GetAsync(connId, null);
            Assert.NotNull(stored);
            Assert.Equal("sn-client-adv", stored!.ClientId);
            Assert.Equal(initialSecret, stored.ClientSecret);
        }

        // Cleanup
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/connections/{connId}")).StatusCode);
    }

    [Fact]
    public async Task ProxyToAutoEngine_ScrubsSecretSubstringsFromUpstreamHttpErrorsAndExceptions()
    {
        const string draftSecret = "draft-secret-token-xyz987";
        const string draftApiKey = "draft-apikey-554433";
        const string draftPassword = "draft-password-112233";

        var callCount = 0;
        var handler = new StubHandler(_ =>
        {
            callCount++;
            if (callCount == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadGateway)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        error = $"Upstream failed: Bearer {draftSecret} apiKey={draftApiKey} password={draftPassword}"
                    }), Encoding.UTF8, "application/json")
                };
            }

            throw new HttpRequestException($"Socket error calling https://user:{draftPassword}@sn.example.com?api_key={draftApiKey} with {draftSecret}");
        });

        await using var proxyFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AUTO_ENGINE_URL"] = "https://auto-engine.test",
                    ["INTERNAL_SERVICE_KEY"] = "internal-test-key-001",
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new SingleHandlerFactory(handler));
            });
        });

        var client = proxyFactory.CreateBrowserClient();

        // 1. Upstream HTTP error response must scrub all secret substrings
        var res1 = await client.PostAsJsonAsync("/api/connections/test-draft", new
        {
            platformType = "ServiceNow",
            baseUrl = "https://sn.example.com",
            authMode = "OAuthClientCredentials",
            credentials = new
            {
                clientId = "cid",
                clientSecret = draftSecret,
                apiKey = draftApiKey,
                password = draftPassword
            }
        });
        Assert.Equal(HttpStatusCode.BadGateway, res1.StatusCode);
        var raw1 = await res1.Content.ReadAsStringAsync();
        Assert.DoesNotContain(draftSecret, raw1, StringComparison.Ordinal);
        Assert.DoesNotContain(draftApiKey, raw1, StringComparison.Ordinal);
        Assert.DoesNotContain(draftPassword, raw1, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", raw1, StringComparison.Ordinal);

        // 2. Upstream HttpRequestException must also scrub all secret substrings
        var res2 = await client.PostAsJsonAsync("/api/connections/test-draft", new
        {
            platformType = "ServiceNow",
            baseUrl = "https://sn.example.com",
            authMode = "BasicApiKey",
            credentials = new
            {
                username = "svc",
                password = draftPassword,
                apiKey = draftApiKey,
                bearerToken = draftSecret
            }
        });
        Assert.Equal(HttpStatusCode.BadGateway, res2.StatusCode);
        var raw2 = await res2.Content.ReadAsStringAsync();
        Assert.DoesNotContain(draftSecret, raw2, StringComparison.Ordinal);
        Assert.DoesNotContain(draftApiKey, raw2, StringComparison.Ordinal);
        Assert.DoesNotContain(draftPassword, raw2, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", raw2, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostgresMode_WithoutAutoEngineUrl_Returns503ForAllProxyRoutes_WhileCatalogStillWorks()
    {
        await using var pgFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTO_ENGINE_URL", "");
            builder.UseSetting("AUTH_SIGNING_KEY", TestSigningKey);

            builder.ConfigureTestServices(services =>
            {
                var bootstrapDescriptors = services
                    .Where(d => d.ServiceType == typeof(IHostedService) &&
                                d.ImplementationType == typeof(AdminSchemaBootstrapService))
                    .ToList();
                foreach (var d in bootstrapDescriptors)
                {
                    services.Remove(d);
                }

                services.AddTransient<TestAdminAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(opts =>
                {
                    if (opts.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme))
                    {
                        scheme.HandlerType = typeof(TestAdminAuthHandler);
                    }
                });
            });
        });

        var client = pgFactory.CreateBrowserClient();
        var dummyId = Guid.NewGuid();

        foreach (var path in new[]
        {
            $"/api/connections/{dummyId}/test",
            $"/api/connections/{dummyId}/poll",
            $"/api/connections/datasets/{dummyId}/poll"
        })
        {
            var r = await client.PostAsync(path, null);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        }

        var catalogRes = await client.GetAsync("/api/connections/catalog");
        Assert.Equal(HttpStatusCode.OK, catalogRes.StatusCode);
    }

    private sealed class TestAdminAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()),
                new Claim(ClaimTypes.Name, "Test Admin"),
                new Claim(ClaimTypes.Email, "admin@softcat.com"),
                new Claim(ClaimTypes.Role, "Admin"),
            };
            var identity = new ClaimsIdentity(claims, AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class SingleHandlerFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    [Fact]
    public async Task ImpersonationHandoff_RejectsAdminTarget()
    {
        // Issue #13: an Admin may not impersonate another Admin. 10000000-...-0002 is the second demo Admin.
        var client = factory.CreateBrowserClient();
        var res = await client.PostAsJsonAsync("/api/users/impersonate/handoff", new
        {
            targetUserId = "10000000-0000-0000-0000-000000000002",
            targetApp = "samsync",
            reason = "Adversarial test",
        });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }
}
