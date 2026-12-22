using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>The OAuth sign-in return must only accept a state value this API signed, for the admin who started it.</summary>
public sealed class AdversarialConnectionSignInTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string B64Url(string s)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [Theory]
    [InlineData("")]
    [InlineData("not-a-state")]
    [InlineData("a.b.c")]
    [InlineData("eyJ9.AAAA")]
    public async Task Callback_RefusesMissingOrMalformedState(string state)
    {
        var client = factory.CreateBrowserClient();
        var res = await client.PostAsJsonAsync("/api/connections/oauth/callback", new { code = "abc", state });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Callback_RefusesAForgedState_EvenWithAPlausiblePayload()
    {
        var client = factory.CreateBrowserClient();
        var payload = JsonSerializer.Serialize(new
        {
            C = Guid.NewGuid(),
            U = (Guid?)null,
            R = "https://attacker.example/",
            E = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds(),
            N = "00",
        });
        var forged = $"{B64Url(payload)}.{B64Url("not-the-real-signature-0123456789")}";

        var res = await client.PostAsJsonAsync("/api/connections/oauth/callback", new { code = "abc", state = forged });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("attacker.example", body);
    }

    [Fact]
    public async Task Start_WithoutADatabase_IsRefused()
    {
        var client = factory.CreateBrowserClient();
        var res = await client.PostAsync($"/api/connections/{Guid.NewGuid()}/oauth/start", null);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task AuthorizationCodeMode_IsOffered()
    {
        var client = factory.CreateBrowserClient();
        var json = await client.GetStringAsync("/api/connections");
        Assert.Contains("OAuthAuthorizationCode", json);
    }
}
