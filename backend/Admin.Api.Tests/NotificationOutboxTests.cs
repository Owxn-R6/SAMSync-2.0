using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #28: Admins see the notifications the engine couldn't deliver, and can hand a dead-lettered one back.</summary>
public sealed class NotificationOutboxTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid Dead = Guid.NewGuid(), Retrying = Guid.NewGuid(), Waiting = Guid.NewGuid(), Done = Guid.NewGuid();

    [Fact]
    public async Task Lists_only_failing_events_without_their_payload_and_retries_only_dead_letters()
    {
        var engineCalls = new List<string>();
        var dbName = $"outbox-{Guid.NewGuid():N}";
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("NOTIFY_ENGINE_URL", "http://notify.test");
            b.ConfigureServices(s =>
            {
                s.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
                s.AddHttpClient(NotificationOutboxController.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new Engine(engineCalls));
            });
        });
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.OutboxEvents.AddRange(
                Evt(Dead, "DeadLetter", 5, "smtp to user 1: The email server refused it (SMTP 550)"),
                Evt(Retrying, "Pending", 2, "webhook to user 2: HTTP 503"),
                Evt(Waiting, "Pending", 0, null),
                Evt(Done, "Processed", 0, null));
            await db.SaveChangesAsync();
        }

        var client = app.CreateBrowserClient();
        var body = (await client.GetFromJsonAsync<JsonObject>("/api/notification-outbox"))!;
        Assert.Equal((1, 1, 1), ((int)body["pending"]!, (int)body["retrying"]!, (int)body["deadLetter"]!));
        var events = body["events"]!.AsArray();
        Assert.Equal(new[] { Dead, Retrying }.Order(), events.Select(e => Guid.Parse((string)e!["id"]!)).Order());
        Assert.Equal(5, (int)events.Single(e => (string)e!["id"]! == Dead.ToString())!["attempts"]!);
        Assert.DoesNotContain("secret message", body.ToJsonString());

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/notification-outbox/{Retrying}/retry", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/notification-outbox/{Dead}/retry", null)).StatusCode);
        Assert.Equal([$"http://notify.test/api/outbox/{Dead}/retry"], engineCalls);

        using var check = app.Services.CreateScope();
        Assert.True(await check.ServiceProvider.GetRequiredService<PlatformDbContext>().AuditLogs
            .AnyAsync(a => a.Action == "NotificationRetried" && a.EntityId == Dead));
    }

    private static PlatformOutboxEvent Evt(Guid id, string status, int retries, string? error) => new()
    {
        Id = id, SourceApp = "samsync", EventType = "CaseUpdated", CorrelationId = id.ToString("N"),
        PayloadJson = """{"message":"secret message"}""", Status = status, RetryCount = retries, LastError = error,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private sealed class Engine(List<string> calls) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            calls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
