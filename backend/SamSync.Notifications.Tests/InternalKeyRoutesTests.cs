using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace SamSync.Notifications.Tests;

/// <summary>Issue #681: every route answers 401 without the internal key, except health.</summary>
public sealed class InternalKeyRoutesTests
{
    private const string Key = "test-internal-key-0123456789";

    [Fact]
    public async Task Every_route_but_health_needs_the_internal_key()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("INTERNAL_SERVICE_KEY", Key));
        var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        Assert.True(endpoints.Count > 5, $"Only {endpoints.Count} endpoints were found.");

        var open = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var path = Regex.Replace(endpoint.RoutePattern.RawText!, @"\{[^}]*\}", Guid.Empty.ToString());
            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET", "POST"])
            foreach (var key in new[] { null, "wrong-key" })
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (key is not null) request.Headers.Add("X-Internal-Key", key);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                if (response.StatusCode != HttpStatusCode.Unauthorized) open.Add($"{method} {path}");
            }
        }

        Assert.Equal(["GET /health", "GET /health"], open);
    }
}
