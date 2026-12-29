using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Notifications;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Notifications.Tests;

/// <summary>Issues #660 and #665: switched-off types, urgent types that can't be, and what waits for the daily digest.</summary>
public sealed class NotificationTypeTests
{
    private sealed class Channel(string name) : INotificationChannel
    {
        public int Sent { get; private set; }
        public string ChannelName => name;
        public Task<bool> IsConfiguredAsync(CancellationToken ct = default) => Task.FromResult(true);

        public Task<ChannelDeliveryLog> SendAsync(NotificationDispatchContext ctx, CancellationToken ct)
        {
            Sent++;
            return Task.FromResult(new ChannelDeliveryLog(ChannelName, "Delivered", DateTimeOffset.UtcNow));
        }
    }

    private int _held;

    private async Task<(int Bell, int Emails, int Webhooks)> RunAsync(
        string eventType, string payloadExtra = "", string muted = "[]", bool inApp = true, bool morning = true, bool digestRule = true)
    {
        var services = new ServiceCollection();
        var dbName = $"types-{Guid.NewGuid():N}";
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        var provider = services.BuildServiceProvider();
        var user = Guid.NewGuid();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.Users.Add(new SharedUser { Id = user, FullName = "Ada", Email = "ada@example.test", AppRole = "Lead" });
            db.UserPreferences.Add(new SharedUserPreference
            {
                UserId = user, MutedNotificationTypes = muted, IsMorningSummaryEnabled = morning,
                ChannelsJson = $$"""{"inApp":{{(inApp ? "true" : "false")}},"email":true,"teams":true}"""
            });
            db.AutomationRules.Add(new PlatformAutomationRule
            {
                Id = Guid.NewGuid(), Name = "Daily Digest", JobKey = NotificationTypes.DailyDigestJob, TargetApp = "samsync", IsEnabled = digestRule
            });
            db.OutboxEvents.Add(new PlatformOutboxEvent
            {
                Id = Guid.NewGuid(), SourceApp = "samsync", EventType = eventType, CorrelationId = "c",
                PayloadJson = $$"""{"recipientUserId":"{{user}}","title":"t"{{payloadExtra}}}"""
            });
            await db.SaveChangesAsync();
        }

        var email = new Channel("smtp");
        var webhook = new Channel("webhook");
        await new OutboxNotificationWorker(provider.GetRequiredService<IServiceScopeFactory>(), [email, webhook],
            new NotificationBroadcaster(), NullLogger<OutboxNotificationWorker>.Instance, new LocalJobLock()).ProcessPendingBatchAsync(default);

        using var read = provider.CreateScope();
        var bell = await read.ServiceProvider.GetRequiredService<PlatformDbContext>().Notifications.CountAsync();
        _held = await read.ServiceProvider.GetRequiredService<PlatformDbContext>().Notifications.CountAsync(n => n.DigestPending);
        return (bell, email.Sent, webhook.Sent);
    }

    [Fact]
    public async Task A_switched_off_type_reaches_the_person_on_no_channel()
        => Assert.Equal((0, 0, 0), await RunAsync("samsync.renewal.expired", muted: """["samsync.renewal.expired"]"""));

    [Fact]
    public async Task An_urgent_type_goes_at_once_even_if_saved_as_off_or_the_bell_is_off()
    {
        Assert.Equal((1, 1, 1), await RunAsync("samsync.escalation.lead", muted: """["samsync.escalation.lead"]"""));
        Assert.Equal((1, 1, 1), await RunAsync("samsync.server.health_alert", inApp: false));
    }

    [Fact]
    public async Task A_non_urgent_email_waits_for_the_digest_unless_there_is_no_digest_or_it_was_asked_for()
    {
        Assert.Equal((1, 0, 1), await RunAsync("samsync.renewal.expired"));
        Assert.Equal((1, 1, 1), await RunAsync("samsync.renewal.expired", morning: false));
        Assert.Equal((1, 1, 1), await RunAsync("samsync.renewal.expired", digestRule: false));
        Assert.Equal((1, 1, 1), await RunAsync("samsync.admin.direct", ",\"channels\":[\"email\"]"));
        // Not an optional type: a password reset or the like is never held
        Assert.Equal((1, 1, 1), await RunAsync("PasswordResetRequested"));
        // No bell entry means the digest couldn't list it, so it goes now
        Assert.Equal((0, 1, 1), await RunAsync("samsync.renewal.expired", inApp: false));
    }

    [Fact]
    public async Task Only_a_held_email_is_marked_for_the_digest()
    {
        await RunAsync("samsync.renewal.expired");
        Assert.Equal(1, _held);
        await RunAsync("samsync.renewal.expired", digestRule: false);
        Assert.Equal(0, _held);
    }

    [Theory]
    [InlineData("AccessRequestSubmitted")]
    [InlineData("automation.connector.circuit_opened")]
    public async Task Access_requests_and_stopped_connections_are_urgent(string type)
    {
        Assert.Equal((1, 1, 1), await RunAsync(type, muted: $"[\"{type}\"]"));
        Assert.Equal(0, _held);
    }

    [Fact]
    public async Task The_digest_itself_is_only_an_email()
        => Assert.Equal((0, 1, 0), await RunAsync("samsync.digest.daily", ",\"emailOnly\":true"));
}
