using SamSyncOrbit.SharedData.Auth;
using System.Net;
using System.Net.Http.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #14: admin console sign-in is rate limited per address.</summary>
public sealed class AdversarialAdminLoginLimitTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Sign_in_is_limited_per_address()
    {
        var client = factory.CreateBrowserClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.77");
        for (var i = 0; i < AuthRateLimits.LoginPerMinute; i++)
        {
            var ok = await client.PostAsJsonAsync("/api/auth/login", new { email = "a@example.test", password = "x" });
            Assert.NotEqual(HttpStatusCode.TooManyRequests, ok.StatusCode);
        }

        var res = await client.PostAsJsonAsync("/api/auth/login", new { email = "a@example.test", password = "x" });
        Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
    }

    [Fact]
    public void Checking_against_nobody_never_matches() => Assert.False(PasswordHashing.VerifyAgainstNobody("x"));
}
