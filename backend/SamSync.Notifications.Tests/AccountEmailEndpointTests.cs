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

    [Fact]
    public async Task Customer_email_returns_skipped_when_unconfigured_and_validates_inputs()
    {
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync<JsonElement>("/api/customer-email");
        Assert.False(status.GetProperty("configured").GetBoolean());

        using var skipped = await client.PostAsJsonAsync("/api/customer-email", new
        {
            to = new[] { "a@example.test" },
            cc = new[] { "b@example.test" },
            replyTo = "staff@softcat.com",
            subject = "Service update",
            text = "Hello",
        });
        Assert.Equal(HttpStatusCode.OK, skipped.StatusCode);
        var skippedBody = await skipped.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Skipped", skippedBody.GetProperty("status").GetString());
        Assert.False(skippedBody.GetProperty("configured").GetBoolean());

        using var emptyTo = await client.PostAsJsonAsync("/api/customer-email", new
        {
            to = Array.Empty<string>(),
            cc = Array.Empty<string>(),
            subject = "Service update",
            text = "Hello",
        });
        Assert.Equal(HttpStatusCode.BadRequest, emptyTo.StatusCode);

        using var badReplyTo = await client.PostAsJsonAsync("/api/customer-email", new
        {
            to = new[] { "a@example.test" },
            cc = Array.Empty<string>(),
            replyTo = "not-an-email",
            subject = "Service update",
            text = "Hello",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badReplyTo.StatusCode);
    }
}
