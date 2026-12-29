using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #681: every endpoint has an authorization policy, or is named here as open to callers who aren't signed in.</summary>
public sealed class EndpointPolicyTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    // Sign-in and health; the API 404 and the single-page app's files; and inbound hooks, which check their own secret
    private static readonly string[] Open =
    [
        "ANY /api/{**slug}",
        "GET api/health",
        "GET,HEAD {*path:nonfile}",
        "POST api/auth/forgot-password",
        "POST api/auth/login",
        "POST api/auth/logout",
        "POST hooks/automation/{id:guid}",
    ];

    [Fact]
    public void Every_endpoint_has_a_policy_or_is_on_the_open_list()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var open = endpoints
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null || e.Metadata.GetMetadata<IAuthorizeData>() is null)
            .Select(e => $"{string.Join(",", e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"])} {e.RoutePattern.RawText}")
            .Order(StringComparer.Ordinal).ToArray();

        Assert.True(endpoints.Count > 50, $"Only {endpoints.Count} endpoints were found.");
        // Exact, so a route that gains a policy or goes away also leaves this list
        Assert.True(Open.Order(StringComparer.Ordinal).SequenceEqual(open), "The endpoints with no policy are now:\n" + string.Join("\n", open));
    }
}
