using System.Net;
using System.Text.Encodings.Web;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>api/connections is served by several controllers; every route must stay where the admin console expects it, admin-only.</summary>
public sealed class ConnectionsRoutesTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Id = "00000000-0000-0000-0000-000000000001";

    public static readonly TheoryData<string, string> Routes = new()
    {
        { "GET", "api/connections" },
        { "POST", "api/connections" },
        { "POST", "api/connections/customers" },
        { "PUT", "api/connections/{id:guid}" },
        { "DELETE", "api/connections/{id:guid}" },
        { "PUT", "api/connections/{id:guid}/credentials" },
        { "DELETE", "api/connections/{id:guid}/credentials" },
        { "POST", "api/connections/{id:guid}/toggle" },
        { "POST", "api/connections/{id:guid}/test" },
        { "POST", "api/connections/test-draft" },
        { "POST", "api/connections/test-all" },
        { "POST", "api/connections/{id:guid}/reset-circuit" },
        { "GET", "api/connections/test-logs" },
        { "GET", "api/connections/catalog" },
        { "GET", "api/connections/{id:guid}/datasets" },
        { "POST", "api/connections/{id:guid}/datasets" },
        { "PUT", "api/connections/datasets/{datasetId:guid}" },
        { "DELETE", "api/connections/datasets/{datasetId:guid}" },
        { "POST", "api/connections/datasets/{datasetId:guid}/poll" },
        { "GET", "api/connections/datasets" },
        { "POST", "api/connections/datasets/poll-all" },
        { "GET", "api/connections/datasets/poll-all" },
        { "POST", "api/connections/{id:guid}/poll" },
        { "GET", "api/connections/outbound-jobs" },
        { "POST", "api/connections/outbound-jobs/{jobId:guid}/retry" },
        { "POST", "api/connections/outbound-jobs/process" },
        { "GET", "api/connections/{id:guid}/auto-raise" },
        { "PUT", "api/connections/{id:guid}/auto-raise" },
        { "POST", "api/connections/{id:guid}/auto-raise/on" },
        { "POST", "api/connections/{id:guid}/auto-raise/off" },
        { "POST", "api/connections/{id:guid}/oauth/start" },
        { "POST", "api/connections/oauth/callback" },
    };

    [Fact]
    public void Exactly_these_routes_exist_and_every_one_is_admin_only()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("api/connections", StringComparison.Ordinal) == true)
            .ToList();

        var actual = endpoints
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal);
        var expected = Routes.Select(r => $"{r[0]} {r[1]}").Order(StringComparer.Ordinal);
        Assert.Equal(expected, actual);

        Assert.All(endpoints, e =>
        {
            Assert.Null(e.Metadata.GetMetadata<IAllowAnonymous>());
            Assert.Contains(e.Metadata.GetOrderedMetadata<IAuthorizeData>(), a => a.Policy == AdminPolicies.AdminOnly);
        });
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Each_route_resolves_and_refuses_an_anonymous_caller(string method, string template)
    {
        var path = "/" + template.Replace("{id:guid}", Id).Replace("{datasetId:guid}", Id).Replace("{jobId:guid}", Id);

        var response = await Anonymous().CreateBrowserClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        // 401 needs a matched endpoint: an unknown path or method gets 404/405 or the SPA fallback instead.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_connections_path_is_not_mistaken_for_a_route()
    {
        var response = await Anonymous().CreateBrowserClient().PostAsync($"/api/connections/{Id}/no-such-action", null);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // The default test host signs everyone in as the demo admin; this one signs nobody in.
    private WebApplicationFactory<Program> Anonymous() => factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        s.AddAuthentication(NobodyHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, NobodyHandler>(NobodyHandler.SchemeName, _ => { })));

    private sealed class NobodyHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Nobody";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
    }
}
