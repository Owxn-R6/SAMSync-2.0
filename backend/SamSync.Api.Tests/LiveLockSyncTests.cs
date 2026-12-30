using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #784: what stays on live and what is kept off it while Sync shows demo data.</summary>
public sealed class LiveLockSyncTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData(true, ApiClientAuthService.AuthTypeApiClient, "live")]
    [InlineData(true, ApiClientAuthService.AuthTypeUserSession, "demo")]
    [InlineData(false, ApiClientAuthService.AuthTypeApiClient, "demo")]
    public async Task Only_a_monitors_own_sign_in_on_a_monitor_route_stays_on_live(bool marked, string authType, string expected)
    {
        var services = new ServiceCollection()
            .AddSingleton(new DataModeReader(_ => Task.FromResult<string?>("demo")))
            .AddScoped<ActiveDataMode>()
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ApiClientAuthService.AuthTypeClaim, authType)], "test"));
        context.SetEndpoint(new Endpoint(null, marked ? new EndpointMetadataCollection(new AlwaysLiveDataAttribute()) : EndpointMetadataCollection.Empty, "x"));
        string? seen = null;
        await new DataModeMiddleware(c =>
        {
            seen = c.RequestServices.GetRequiredService<ActiveDataMode>().Current;
            return Task.CompletedTask;
        }, NullLogger<DataModeMiddleware>.Instance).InvokeAsync(context);
        Assert.Equal(expected, seen);
    }

    [Fact]
    public void The_monitor_routes_are_marked()
    {
        Assert.NotNull(typeof(MonitorUpdateController).GetCustomAttribute<AlwaysLiveDataAttribute>());
        var heartbeat = typeof(MonitorUpdateController).Assembly.GetTypes()
            .Where(t => t.IsAssignableTo(typeof(ControllerBase)))
            .SelectMany(t => t.GetMethods())
            .Single(m => m.GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpPostAttribute>()?.Template == "heartbeat");
        Assert.NotNull(heartbeat.GetCustomAttribute<AlwaysLiveDataAttribute>());
    }

    private sealed class Engine : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"fromEngine":true}""") });
        }
    }

    private WebApplicationFactory<Program> App(Engine engine, Func<string> mode) => factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("NOTIFY_ENGINE_URL", "http://notify-engine.test");
        var name = $"live-lock-{Guid.NewGuid():N}";
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<SamSyncDbContext>>();
            services.RemoveAll<SamSyncDbContext>();
            services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(name));
            services.AddSingleton(new DataModeReader(_ => Task.FromResult<string?>(mode()), TimeSpan.Zero));
            services.AddScoped<ActiveDataMode>();
            services.AddHttpClient(NotifyEngineClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => engine);
        });
    });

    private static HttpClient AsAdmin(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        return client;
    }

    [Fact]
    public async Task On_demo_the_notification_engine_is_never_asked_to_send_or_stream()
    {
        var engine = new Engine();
        var mode = "demo";
        await using var app = App(engine, () => mode);
        var client = AsAdmin(app);

        var sent = await client.PostAsJsonAsync("/api/notifications/admin/send", new { audience = "all", title = "Test", message = "Test", channels = new[] { "inapp" } });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.DoesNotContain("fromEngine", await sent.Content.ReadAsStringAsync());

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var stream = await client.GetAsync("/api/notifications/stream", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        using var reader = new StreamReader(await stream.Content.ReadAsStreamAsync(timeout.Token));
        Assert.Equal("event: notification-sync", await reader.ReadLineAsync(timeout.Token));
        Assert.Equal(0, engine.Calls);

        // Unlocking ends the stream, so the browser asks again and gets the live one
        mode = "live";
        while (await reader.ReadLineAsync(timeout.Token) is not null)
        {
        }
    }
}
