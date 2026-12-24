using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Notifications;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Notifications.Tests;

/// <summary>Issue #492: an event whose recipient can't be resolved sends nothing, instead of going to every Admin and Lead.</summary>
public sealed class OutboxRecipientTests
{
    private static readonly Guid AdminId = Guid.NewGuid();
    private static readonly Guid LeadId = Guid.NewGuid();
    private static readonly Guid GoneId = Guid.NewGuid();

    private sealed class CountingChannel : INotificationChannel
    {
        public List<Guid> SentTo { get; } = [];
        public string ChannelName => "email";
        public Task<bool> IsConfiguredAsync(CancellationToken ct = default) => Task.FromResult(true);

        public Task<ChannelDeliveryLog> SendAsync(NotificationDispatchContext ctx, CancellationToken ct)
        {
            SentTo.Add(ctx.Recipient.Id);
            return Task.FromResult(new ChannelDeliveryLog(ChannelName, "Delivered", DateTimeOffset.UtcNow));
        }
    }

    private static async Task<(PlatformOutboxEvent Event, List<Guid> SentTo, PlatformDbContext Db)> RunAsync(string payloadJson, bool withLead = true)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var dbName = $"outbox-recipients-{Guid.NewGuid():N}";
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        var provider = services.BuildServiceProvider();
        var eventId = Guid.NewGuid();

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.Users.Add(new SharedUser { Id = AdminId, FullName = "Ada", Email = "ada@example.test", AppRole = "Admin" });
            if (withLead) db.Users.Add(new SharedUser { Id = LeadId, FullName = "Lee", Email = "lee@example.test", AppRole = "Lead" });
            db.Users.Add(new SharedUser { Id = GoneId, FullName = "Gone", Email = "gone@example.test", AppRole = "Consultant", IsActive = false });
            db.OutboxEvents.Add(new PlatformOutboxEvent { Id = eventId, SourceApp = "samsync", EventType = "samsync.automation.email", CorrelationId = "c", PayloadJson = payloadJson });
            await db.SaveChangesAsync();
        }

        var channel = new CountingChannel();
        var worker = new OutboxNotificationWorker(provider.GetRequiredService<IServiceScopeFactory>(), [channel],
            new NotificationBroadcaster(), NullLogger<OutboxNotificationWorker>.Instance, new LocalJobLock());
        await worker.ProcessPendingBatchAsync(default);

        var read = provider.CreateScope().ServiceProvider.GetRequiredService<PlatformDbContext>();
        return (await read.OutboxEvents.SingleAsync(e => e.Id == eventId), channel.SentTo, read);
    }

    [Fact]
    public async Task A_deactivated_recipient_gets_nothing_and_nobody_else_does_either()
    {
        var (evt, sentTo, db) = await RunAsync($$"""{"title":"Rule email","message":"m","recipientUserId":"{{GoneId}}","channels":["email"]}""");

        Assert.Empty(sentTo);
        Assert.Empty(await db.Notifications.ToListAsync());
        Assert.Equal("Processed", evt.Status);
        Assert.Equal(OutboxNotificationWorker.NoRecipientReason, evt.LastError);
        var audit = await db.AuditLogs.SingleAsync();
        Assert.Equal(("NotificationSkipped", "notification", (Guid?)evt.Id), (audit.Action, audit.SourceApp, audit.EntityId));
    }

    [Fact]
    public async Task An_event_naming_nobody_sends_nothing()
    {
        var (evt, sentTo, _) = await RunAsync("""{"title":"t","message":"m"}""");

        Assert.Empty(sentTo);
        Assert.Equal(OutboxNotificationWorker.NoRecipientReason, evt.LastError);
    }

    [Fact]
    public async Task Admins_and_Leads_asked_for_by_role_still_get_it()
    {
        var (evt, sentTo, _) = await RunAsync("""{"title":"t","message":"m","recipientRoles":["Admin","Lead"]}""");

        Assert.Equal(new[] { AdminId, LeadId }.Order(), sentTo.Order());
        Assert.Null(evt.LastError);
    }

    [Fact]
    public async Task An_escalation_with_no_Leads_goes_to_the_Admins()
    {
        // ScheduledAutomationWorker's escalation payload when there are no Leads at all
        var (_, sentTo, _) = await RunAsync("""{"title":"Case escalated","message":"m","recipientRoles":["Lead","Admin"]}""", withLead: false);

        Assert.Equal(new[] { AdminId }, sentTo);
    }
}
