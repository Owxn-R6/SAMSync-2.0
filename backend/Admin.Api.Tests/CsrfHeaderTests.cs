using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Admin.Api.Tests;

internal static class BrowserClient
{
    /// <summary>A client that sends what the admin console's own pages send.</summary>
    public static HttpClient CreateBrowserClient(this WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        return client;
    }
}

public sealed class CsrfHeaderTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("POST", "/api/api-clients")]
    [InlineData("PUT", "/api/users/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/users/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/auth/logout")]
    public async Task A_change_without_the_header_is_refused(string method, string path)
    {
        var response = await factory.CreateClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("csrf_header_missing", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task With_the_header_it_goes_through_and_reads_never_need_it()
    {
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateBrowserClient().PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/api/auth/me")).StatusCode);
    }
}
