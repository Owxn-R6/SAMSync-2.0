using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Which other sites may call the APIs from a browser: the Vite dev server only on a developer's PC.</summary>
public sealed class CorsOriginsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    [Fact]
    public void A_developers_pc_defaults_to_the_dev_server()
        => Assert.Equal(["http://localhost:5173"], CorsOrigins.From(Config(), "http://localhost:5173"));

    [Fact]
    public void In_azure_no_other_site_is_allowed_unless_set()
        => Assert.Empty(CorsOrigins.From(Config(("CONTAINER_APP_NAME", "ca-samsync-api-dev")), "http://localhost:5173"));

    [Fact]
    public void A_configured_list_is_used_as_given()
        => Assert.Equal(["https://a.example", "https://b.example"],
            CorsOrigins.From(Config(("CONTAINER_APP_NAME", "ca-x"), (CorsOrigins.Setting, " https://a.example , https://b.example ")), "http://localhost:5173"));

    [Theory]
    [InlineData("https://evil.example", false)]
    [InlineData("http://localhost:5173", true)]
    public async Task Only_allowed_sites_pass_the_preflight(string origin, bool allowed)
    {
        using var req = new HttpRequestMessage(HttpMethod.Options, "/api/accounts");
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "POST");
        var res = await factory.CreateClient().SendAsync(req);
        Assert.Equal(allowed, res.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) && values.Contains(origin));
    }
}
