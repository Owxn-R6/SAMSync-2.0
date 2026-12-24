using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #38: the Container Apps probes. Live never needs the database, so a database blip doesn't restart the app; ready
/// says whether the live database answers. Neither needs a sign-in, and both say only "up" or "down".
/// </summary>
public sealed class HealthProbeTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    // UseSetting, not app configuration: Program reads the connection string before the app is built.
    private WebApplicationFactory<Program> WithDatabase(string connection) => factory.WithWebHostBuilder(b =>
    {
        b.UseSetting("ConnectionStrings:Default", connection);
        b.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
    });

    private static async Task<(HttpStatusCode Code, string Body, HttpResponseMessage Response)> Get(HttpClient client, string path)
    {
        var res = await client.GetAsync(path);
        return (res.StatusCode, await res.Content.ReadAsStringAsync(), res);
    }

    [Fact]
    public async Task Live_and_ready_answer_up_without_a_sign_in_and_say_nothing_else()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        foreach (var path in new[] { "/health/live", "/health/ready" })
        {
            var (code, body, res) = await Get(client, path);
            Assert.Equal(HttpStatusCode.OK, code);
            Assert.Equal("up", body);
            Assert.False(res.Headers.Contains("Set-Cookie"));
        }
    }

    [Fact]
    public async Task Ready_is_up_when_the_real_database_answers()
    {
        using var app = WithDatabase(TestEnvironment.Postgres);
        // Issue #506: warm up first, with no time limit. The probe's 3 seconds also had to cover building the EF model and the
        // first connection to a freshly started CI server, and sometimes ran out.
        using (var scope = app.Services.CreateScope())
            Assert.True(await scope.ServiceProvider.GetLivePlatformDb()!.Database.CanConnectAsync());

        var (code, body, _) = await Get(app.CreateClient(), "/health/ready");
        Assert.Equal(HttpStatusCode.OK, code);
        Assert.Equal("up", body);
    }

    [Fact]
    public async Task When_the_database_is_down_ready_says_down_quickly_but_live_stays_up()
    {
        // Nothing listens on port 1, so every connection is refused.
        using var app = WithDatabase("Host=127.0.0.1;Port=1;Username=nobody;Timeout=2");
        var client = app.CreateClient();

        var started = DateTime.UtcNow;
        var (readyCode, readyBody, _) = await Get(client, "/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readyCode);
        Assert.Equal("down", readyBody);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(8), "ready must give up well inside the probe's 10 second timeout");

        // Every other request first reads the live/demo switch from the database and gets 503 without it; live must not.
        var (liveCode, liveBody, _) = await Get(client, "/health/live");
        Assert.Equal(HttpStatusCode.OK, liveCode);
        Assert.Equal("up", liveBody);
    }
}
