using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #12: an admin with a temporary password can only change it or sign out until they have.</summary>
public sealed class AdversarialMustChangePasswordTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TestSigningKey = "test-signing-key-at-least-32-chars-0123456789";

    private WebApplicationFactory<Program> WithTemporaryPassword(bool mustChange) => factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
        builder.UseSetting("AUTO_ENGINE_URL", "");
        builder.UseSetting("AUTH_SIGNING_KEY", TestSigningKey);
        builder.ConfigureTestServices(services =>
        {
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) &&
                                                  d.ImplementationType == typeof(AdminSchemaBootstrapService)).ToList())
            {
                services.Remove(d);
            }

            services.AddSingleton(new TemporaryPasswordFlag(mustChange));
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

    [Theory]
    [InlineData("/api/connections/catalog")]
    [InlineData("/api/users")]
    [InlineData("/api/audit")]
    public async Task Admin_pages_are_refused_until_the_password_is_changed(string path)
    {
        await using var app = WithTemporaryPassword(true);
        var res = await app.CreateBrowserClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(MustChangePasswordMiddleware.Code, (string?)body!["code"]);
    }

    [Fact]
    public async Task Me_says_the_password_must_be_changed()
    {
        await using var app = WithTemporaryPassword(true);
        var res = await app.CreateBrowserClient().GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)body!["mustChangePassword"]);
    }

    [Fact]
    public async Task Without_a_temporary_password_the_console_works()
    {
        await using var app = WithTemporaryPassword(false);
        var client = app.CreateBrowserClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/connections/catalog")).StatusCode);
        var me = await client.GetFromJsonAsync<JsonObject>("/api/auth/me");
        Assert.False((bool?)me!["mustChangePassword"]);
    }

    private sealed record TemporaryPasswordFlag(bool MustChange);

    private sealed class TestAdminAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        TemporaryPasswordFlag flag)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()),
                new(ClaimTypes.Name, "Test Admin"),
                new(ClaimTypes.Email, "admin@example.test"),
                new(ClaimTypes.Role, "Admin"),
            };
            if (flag.MustChange)
            {
                claims.Add(new Claim(AdminSignedCookieAuthHandler.MustChangePasswordClaim, "true"));
            }

            var identity = new ClaimsIdentity(claims, AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }
}
