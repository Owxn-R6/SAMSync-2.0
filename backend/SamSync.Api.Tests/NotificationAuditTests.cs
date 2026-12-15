using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #17: an admin notification is only audited as "Sent" once it has really been sent.</summary>
public sealed class NotificationAuditTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class FixedStatusHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("""{"ok":true}""") });
    }

    private (WebApplicationFactory<Program> App, string DbName) CreateApp(HttpStatusCode engineStatus)
    {
        var dbName = $"notify-audit-{Guid.NewGuid():N}";
        var app = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("NOTIFY_ENGINE_URL", "http://notify-engine.test");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<PlatformDbContext>>();
                services.RemoveAll<PlatformDbContext>();
                services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
                services.AddHttpClient(NotifyEngineClient.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => new FixedStatusHandler(engineStatus));
            });
        });
        return (app, dbName);
    }

    private static async Task<HttpResponseMessage> SendAsAdmin(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        return await client.PostAsJsonAsync("/api/notifications/admin/send", new
        {
            audience = "all",
            title = "Maintenance tonight",
            message = "SAMSync will be down from 22:00.",
            channels = new[] { "inapp" }
        });
    }

    private static List<string> AuditActions(WebApplicationFactory<Program> app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        return db.AuditLogs.Select(a => a.Action).ToList();
    }

    [Fact]
    public async Task Failed_engine_dispatch_is_not_audited_as_sent()
    {
        var (app, _) = CreateApp(HttpStatusCode.BadGateway);
        using (app)
        {
            var res = await SendAsAdmin(app);
            Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);

            var actions = AuditActions(app);
            Assert.DoesNotContain("AdminNotificationSent", actions);
            Assert.Contains("AdminNotificationDispatchFailed", actions);
        }
    }

    [Fact]
    public async Task Successful_engine_dispatch_is_audited_as_sent()
    {
        var (app, _) = CreateApp(HttpStatusCode.OK);
        using (app)
        {
            var res = await SendAsAdmin(app);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);

            var actions = AuditActions(app);
            Assert.Equal(["AdminNotificationSent"], actions);
        }
    }
}
