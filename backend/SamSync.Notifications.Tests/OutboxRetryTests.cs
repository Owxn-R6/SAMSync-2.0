using System.Net;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Notifications;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Notifications.Tests;

/// <summary>Issue #28: a delivery that fails for a while is retried with back-off, then dead-lettered; never sent twice.</summary>
public sealed class OutboxRetryTests
{
    private static readonly Guid AliceId = Guid.NewGuid();
    private static readonly Guid BobId = Guid.NewGuid();

    /// <summary>A channel that answers whatever the test says, and counts what it sent to whom.</summary>
    private sealed class FakeChannel(string name) : INotificationChannel
    {
        public Func<SharedUser, ChannelDeliveryLog>? Answer { get; set; }
        public List<Guid> SentTo { get; } = [];
        public Task Gate { get; set; } = Task.CompletedTask;
        public string ChannelName => name;
        public Task<bool> IsConfiguredAsync(CancellationToken ct = default) => Task.FromResult(true);

        public async Task<ChannelDeliveryLog> SendAsync(NotificationDispatchContext ctx, CancellationToken ct)
        {
            SentTo.Add(ctx.Recipient.Id);
            await Gate;
            return (Answer?.Invoke(ctx.Recipient) ?? new ChannelDeliveryLog(name, "Delivered", DateTimeOffset.UtcNow));
        }
    }

    private static (ServiceProvider Provider, OutboxNotificationWorker Worker, FakeChannel Channel, Guid EventId) Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var dbName = $"outbox-{Guid.NewGuid():N}";
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        var provider = services.BuildServiceProvider();

        var eventId = Guid.NewGuid();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.Users.AddRange(
                new SharedUser { Id = AliceId, FullName = "Alice", Email = "alice@example.test", AppRole = "Admin" },
                new SharedUser { Id = BobId, FullName = "Bob", Email = "bob@example.test", AppRole = "Admin" });
            db.OutboxEvents.Add(new PlatformOutboxEvent
            {
                Id = eventId,
                EventType = "CaseUpdated",
                CorrelationId = "c1",
                PayloadJson = """{"title":"Case updated","message":"Case 42 changed","recipientUserIds":["__A__","__B__"]}"""
                    .Replace("__A__", AliceId.ToString()).Replace("__B__", BobId.ToString()),
            });
            db.SaveChanges();
        }

        var channel = new FakeChannel("webhook");
        var worker = new OutboxNotificationWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            [channel],
            new NotificationBroadcaster(),
            NullLogger<OutboxNotificationWorker>.Instance,
            new LocalJobLock());
        return (provider, worker, channel, eventId);
    }

    /// <summary>Issue #353: a queued event is handled when the worker is woken, not on the next 10 s poll.</summary>
    [Fact]
    public async Task A_wake_up_dispatches_a_new_event_without_waiting_for_the_poll()
    {
        var (provider, worker, _, firstId) = Build();
        await worker.StartAsync(CancellationToken.None);
        try
        {
            await WaitUntilProcessed(provider, firstId, TimeSpan.FromSeconds(5)); // the start-up pass

            var secondId = Guid.NewGuid();
            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
                db.OutboxEvents.Add(new PlatformOutboxEvent
                {
                    Id = secondId,
                    EventType = "CaseUpdated",
                    CorrelationId = "c2",
                    PayloadJson = $$"""{"title":"t","message":"m","recipientUserIds":["{{AliceId}}"]}""",
                });
                await db.SaveChangesAsync();
            }

            worker.TriggerImmediatePoll();
            await WaitUntilProcessed(provider, secondId, TimeSpan.FromSeconds(3));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private static async Task WaitUntilProcessed(ServiceProvider provider, Guid id, TimeSpan within)
    {
        var deadline = DateTime.UtcNow + within;
        while (Event(provider, id).Status != "Processed")
        {
            Assert.True(DateTime.UtcNow < deadline, $"Event {id} was not processed within {within.TotalSeconds} s.");
            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task TwoReplicas_DispatchingAtOnce_SendEachMessageOnce()
    {
        var (provider, _, channel, _) = Build();
        var sendGate = new TaskCompletionSource();
        channel.Gate = sendGate.Task;
        var jobLock = new LocalJobLock();
        OutboxNotificationWorker Replica() => new(provider.GetRequiredService<IServiceScopeFactory>(), [channel],
            new NotificationBroadcaster(), NullLogger<OutboxNotificationWorker>.Instance, jobLock);

        var first = Replica().ProcessPendingBatchAsync(default); // stops mid-send
        Assert.Equal(0, await Replica().ProcessPendingBatchAsync(default, waitForTurn: false));
        var waiting = Replica().ProcessPendingBatchAsync(default);
        sendGate.SetResult();

        var processed = await Task.WhenAll(first, waiting);
        Assert.Equal(new[] { 1, 0 }, processed);
        Assert.Equal(2, channel.SentTo.Count);
    }

    private static PlatformOutboxEvent Event(ServiceProvider provider, Guid id)
    {
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<PlatformDbContext>().OutboxEvents.AsNoTracking().Single(e => e.Id == id);
    }

    /// <summary>Pretends the back-off has passed.</summary>
    private static void SkipBackoff(ServiceProvider provider, Guid id)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var evt = db.OutboxEvents.Single(e => e.Id == id);
        evt.NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        db.SaveChanges();
    }

    [Fact]
    public async Task Many_backing_off_events_do_not_hold_up_a_newer_due_one()
    {
        var (provider, worker, _, id) = Build();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.OutboxEvents.AddRange(Enumerable.Range(0, 150).Select(i => new PlatformOutboxEvent
            {
                EventType = "CaseUpdated",
                CorrelationId = $"waiting-{i}",
                RetryCount = 1,
                NextAttemptAt = DateTimeOffset.UtcNow.AddHours(1),
                CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
            }));
            await db.SaveChangesAsync();
        }

        Assert.Equal(1, await worker.ProcessPendingBatchAsync(CancellationToken.None));
        Assert.Equal("Processed", Event(provider, id).Status);
    }

    private static ChannelDeliveryLog Busy() => new("webhook", "Failed", DateTimeOffset.UtcNow, "HTTP 503", Retryable: true);

    [Fact]
    public async Task A_temporary_failure_keeps_the_event_pending_with_a_back_off()
    {
        var (provider, worker, channel, id) = Build();
        channel.Answer = u => u.Id == BobId ? Busy() : new ChannelDeliveryLog("webhook", "Delivered", DateTimeOffset.UtcNow);

        Assert.Equal(0, await worker.ProcessPendingBatchAsync(CancellationToken.None));

        var evt = Event(provider, id);
        Assert.Equal("Pending", evt.Status);
        Assert.Equal(1, evt.RetryCount);
        Assert.Contains($"webhook to user {BobId:N}", evt.LastError);
        Assert.DoesNotContain("@", evt.LastError); // shown to Admins: the user's id, never their address
        Assert.True(evt.NextAttemptAt > DateTimeOffset.UtcNow);

        // In-app notifications are stored once, straight away, with the webhook marked as being retried
        using var scope = provider.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Notifications.ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Contains("Retrying", rows.Single(r => r.RecipientUserId == BobId).DeliveryLogsJson);

        // Nothing happens again until the back-off has passed
        await worker.ProcessPendingBatchAsync(CancellationToken.None);
        Assert.Equal(2, channel.SentTo.Count);
    }

    [Fact]
    public async Task A_retry_only_sends_to_whoever_it_failed_for_and_never_duplicates()
    {
        var (provider, worker, channel, id) = Build();
        channel.Answer = u => u.Id == BobId ? Busy() : new ChannelDeliveryLog("webhook", "Delivered", DateTimeOffset.UtcNow);
        await worker.ProcessPendingBatchAsync(CancellationToken.None);

        channel.Answer = null; // the webhook is back
        SkipBackoff(provider, id);
        Assert.Equal(1, await worker.ProcessPendingBatchAsync(CancellationToken.None));

        Assert.Equal([AliceId, BobId, BobId], channel.SentTo);
        var evt = Event(provider, id);
        Assert.Equal("Processed", evt.Status);
        Assert.Null(evt.LastError);

        using var scope = provider.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().Notifications.ToListAsync();
        Assert.Equal(2, rows.Count);
        var bobLogs = JsonNode.Parse(rows.Single(r => r.RecipientUserId == BobId).DeliveryLogsJson)!.AsArray();
        Assert.Equal("Delivered", (string?)bobLogs.Single(l => (string?)l!["channel"] == "webhook")!["status"]);
    }

    [Fact]
    public async Task A_permanent_failure_is_dead_lettered_and_a_manual_retry_resends_only_that()
    {
        var (provider, worker, channel, id) = Build();
        channel.Answer = u => u.Id == BobId
            ? new ChannelDeliveryLog("webhook", "Failed", DateTimeOffset.UtcNow, "HTTP 400")
            : new ChannelDeliveryLog("webhook", "Delivered", DateTimeOffset.UtcNow);

        Assert.Equal(0, await worker.ProcessPendingBatchAsync(CancellationToken.None));
        var evt = Event(provider, id);
        Assert.Equal("DeadLetter", evt.Status);
        Assert.Contains($"user {BobId:N}: HTTP 400", evt.LastError);

        Requeue(provider, id);
        channel.Answer = null;
        Assert.Equal(1, await worker.ProcessPendingBatchAsync(CancellationToken.None));
        Assert.Equal([AliceId, BobId, BobId], channel.SentTo);
    }

    [Fact]
    public async Task A_permanent_failure_is_not_forgotten_while_another_channel_is_retried()
    {
        var (provider, worker, channel, id) = Build();
        channel.Answer = u => u.Id == BobId ? new ChannelDeliveryLog("webhook", "Failed", DateTimeOffset.UtcNow, "HTTP 400") : Busy();
        await worker.ProcessPendingBatchAsync(CancellationToken.None);
        Assert.Equal("Pending", Event(provider, id).Status);

        channel.Answer = null;
        SkipBackoff(provider, id);
        await worker.ProcessPendingBatchAsync(CancellationToken.None);

        var evt = Event(provider, id);
        Assert.Equal("DeadLetter", evt.Status);
        Assert.Contains("HTTP 400", evt.LastError);
        Assert.Equal([AliceId, BobId, AliceId], channel.SentTo);
    }

    [Fact]
    public async Task An_error_part_way_through_keeps_what_was_sent_and_backs_off()
    {
        var (provider, worker, channel, id) = Build();
        channel.Answer = u => u.Id == BobId ? throw new InvalidOperationException("boom") : new ChannelDeliveryLog("webhook", "Delivered", DateTimeOffset.UtcNow);
        await worker.ProcessPendingBatchAsync(CancellationToken.None);
        Assert.True(Event(provider, id).NextAttemptAt > DateTimeOffset.UtcNow);

        channel.Answer = null;
        SkipBackoff(provider, id);
        Assert.Equal(1, await worker.ProcessPendingBatchAsync(CancellationToken.None));
        Assert.Equal([AliceId, BobId, BobId], channel.SentTo); // Bob still gets it; Alice not twice
    }

    /// <summary>What the console's Retry button does.</summary>
    private static void Requeue(ServiceProvider provider, Guid id)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var evt = db.OutboxEvents.Single(e => e.Id == id);
        (evt.Status, evt.RetryCount, evt.LastError, evt.ProcessedAt) = ("Pending", 0, null, null);
        db.SaveChanges();
    }

    [Fact]
    public async Task It_is_dead_lettered_after_the_last_attempt()
    {
        var (provider, worker, channel, id) = Build();
        channel.Answer = _ => Busy();

        for (var i = 0; i < OutboxNotificationWorker.MaxAttempts; i++)
        {
            await worker.ProcessPendingBatchAsync(CancellationToken.None);
            if (i < OutboxNotificationWorker.MaxAttempts - 1)
            {
                Assert.Equal("Pending", Event(provider, id).Status);
                SkipBackoff(provider, id);
            }
        }

        var evt = Event(provider, id);
        Assert.Equal("DeadLetter", evt.Status);
        Assert.Equal(OutboxNotificationWorker.MaxAttempts, evt.RetryCount);
        Assert.Contains("gave up after", evt.LastError);
        Assert.Equal(2 * OutboxNotificationWorker.MaxAttempts, channel.SentTo.Count);

        // Dead-lettered events are left alone
        SkipBackoff(provider, id);
        await worker.ProcessPendingBatchAsync(CancellationToken.None);
        Assert.Equal(2 * OutboxNotificationWorker.MaxAttempts, channel.SentTo.Count);
    }

    [Theory]
    [InlineData("samsync", "samsync")]
    [InlineData("orbit", "orbit")]
    [InlineData("automation", "platform")]
    [InlineData("admin", "platform")]
    [InlineData(null, "platform")]
    public void A_notification_only_names_an_app_its_table_allows(string? source, string stored) =>
        Assert.Equal(stored, OutboxNotificationWorker.NotificationSourceApp(source));

    [Fact]
    public void The_back_off_grows_and_is_capped()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), OutboxNotificationWorker.BackoffAfter(1));
        Assert.Equal(TimeSpan.FromMinutes(2), OutboxNotificationWorker.BackoffAfter(2));
        Assert.Equal(TimeSpan.FromMinutes(8), OutboxNotificationWorker.BackoffAfter(3));
        Assert.Equal(TimeSpan.FromHours(1), OutboxNotificationWorker.BackoffAfter(20));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    public void Http_answers_worth_retrying(HttpStatusCode status, bool transient)
        => Assert.Equal(transient, DeliveryFailures.IsTransient(status));

    [Fact]
    public void Smtp_and_network_failures_worth_retrying()
    {
        Assert.True(DeliveryFailures.IsTransient(new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.MailboxBusy, "busy")));
        Assert.True(DeliveryFailures.IsTransient(new SmtpCommandException(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.ServiceNotAvailable, "later")));
        Assert.True(DeliveryFailures.IsTransient(new SmtpProtocolException("dropped")));
        Assert.True(DeliveryFailures.IsTransient(new ServiceNotConnectedException()));
        Assert.True(DeliveryFailures.IsTransient(new IOException("reset")));
        Assert.True(DeliveryFailures.IsTransient(new HttpRequestException("connection refused")));
        Assert.True(DeliveryFailures.IsTransient(new TaskCanceledException("timeout")));
        Assert.False(DeliveryFailures.IsTransient(new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "nobody@example.test unknown")));
        Assert.False(DeliveryFailures.IsTransient(new AuthenticationException("bad password")));
        Assert.False(DeliveryFailures.IsTransient(new InvalidOperationException("bad config")));
    }

    /// <summary>Issue #28: an event marked in-app only (an access request anyone can submit) never reaches email or chat.</summary>
    [Fact]
    public async Task An_in_app_only_event_skips_every_other_channel()
    {
        var (provider, worker, channel, id) = Build();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var evt = db.OutboxEvents.Single(e => e.Id == id);
            evt.PayloadJson = evt.PayloadJson.Replace("{", "{\"inAppOnly\":true,");
            db.SaveChanges();
        }

        Assert.Equal(1, await worker.ProcessPendingBatchAsync(CancellationToken.None));
        Assert.Empty(channel.SentTo);
        using var check = provider.CreateScope();
        Assert.Equal(2, await check.ServiceProvider.GetRequiredService<PlatformDbContext>().Notifications.CountAsync());
    }

    private sealed class StubHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(status));
    }

    private sealed class OneClient(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    public async Task The_webhook_channel_marks_which_failures_can_be_retried(HttpStatusCode status, bool retryable)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["NOTIFICATION_WEBHOOK_URL"] = "https://hooks.example.test/x" })
            .Build();
        var channel = new WebhookNotificationChannel(new OneClient(new StubHandler(status)), config, NullLogger<WebhookNotificationChannel>.Instance);
        var user = new SharedUser { Id = AliceId, Email = "alice@example.test", FullName = "Alice" };
        var log = await channel.SendAsync(
            new NotificationDispatchContext(new PlatformNotification { Title = "t", Message = "m" }, user, new NotificationChannelPreferences(Teams: true), null),
            CancellationToken.None);

        Assert.Equal("Failed", log.Status);
        Assert.Equal(retryable, log.Retryable);
    }
}
