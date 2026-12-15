using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #15: mutating browser requests must carry X-Requested-With: SamSync.</summary>
public sealed class AdversarialCsrfTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private HttpClient AdminClient()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        return client;
    }

    [Theory]
    [InlineData("POST", "/api/notifications/read-all")]
    [InlineData("POST", "/api/auth/logout")]
    [InlineData("PUT", "/api/notifications/preferences")]
    [InlineData("DELETE", "/api/documents/doc-001")]
    public async Task Mutating_request_without_header_is_refused(string method, string path)
    {
        var req = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };
        var res = await AdminClient().SendAsync(req);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("csrf_header_missing", (string?)body!["code"]);
    }

    [Fact]
    public async Task Header_with_the_wrong_value_is_refused()
    {
        var client = AdminClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        var res = await client.PostAsync("/api/notifications/read-all", null);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Mutating_request_with_header_goes_through()
    {
        var client = AdminClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var res = await client.PostAsync("/api/notifications/read-all", null);
        Assert.NotEqual(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.True(res.IsSuccessStatusCode, $"Expected success, got {(int)res.StatusCode}");
    }

    [Fact]
    public async Task Reads_do_not_need_the_header()
    {
        var res = await AdminClient().GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Api_clients_are_exempt_and_still_need_valid_credentials()
    {
        // No cookie and no header: the CSRF check steps aside, and the bogus Bearer token is rejected by auth instead.
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "not-a-real-token");
        var res = await client.PostAsync("/api/notifications/read-all", null);
        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
        var text = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("csrf_header_missing", text);
    }
}
