using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SamSync.Notifications.Tests;

/// <summary>Issue #148: the engine's one-off account email says plainly when there's no email connection, and checks what it's given.</summary>
public sealed class AccountEmailEndpointTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Without_an_email_connection_it_says_so_and_sends_nothing()
    {
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync<JsonElement>("/api/account-email");
        Assert.False(status.GetProperty("configured").GetBoolean());

        using var response = await client.PostAsJsonAsync("/api/account-email", new { to = "a@example.test", subject = "Reset your password", text = "Hello" });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Skipped", body.GetProperty("status").GetString());
        Assert.False(body.GetProperty("configured").GetBoolean());
    }

    [Theory]
    [InlineData("not-an-address", "Subject", "Text")]
    [InlineData("a@example.test", "", "Text")]
    [InlineData("a@example.test", "Subject", "")]
    public async Task It_refuses_a_bad_request(string to, string subject, string text)
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/account-email", new { to, subject, text });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
