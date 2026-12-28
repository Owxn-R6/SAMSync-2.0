using SamSyncOrbit.Connectors;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Notifications;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();

builder.Services.AddHttpClient("notification-webhook", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton<NotificationBroadcaster>();
// Email and webhook settings come from the Admin console's connections, through the shared connector library
builder.Services.AddConnectorPlatform(builder.Configuration);
builder.Services.AddSingleton<INotificationChannel, WebhookNotificationChannel>();
builder.Services.AddSingleton<INotificationChannel, SmtpNotificationChannel>();

var pgConnection = builder.Configuration.GetConnectionString("Default");
var dbConfigured = !string.IsNullOrWhiteSpace(pgConnection);
// Issue #27: one replica at a time dispatches the outbox
builder.Services.AddSingleton<IJobLock>(dbConfigured ? new PostgresJobLock(pgConnection!) : new LocalJobLock());

if (dbConfigured)
{
    builder.Services.AddPlatformPostgres(pgConnection!);
    builder.Services.AddSingleton<OutboxNotificationWorker>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<OutboxNotificationWorker>());
}

var app = builder.Build();

// Issue #29: an unhandled error answers with RFC 7807 ProblemDetails, never the exception text
app.UseExceptionHandler();
// Issue #38: the Container Apps probes answer before anything that could need the database or a sign-in
app.UseHealthProbes();

app.UseInternalKey(builder.Configuration);

static async Task<List<object>> ChannelsAsync(IEnumerable<INotificationChannel> channels, CancellationToken ct)
{
    var list = new List<object>();
    foreach (var c in channels) list.Add(new { name = c.ChannelName, configured = await c.IsConfiguredAsync(ct) });
    return list;
}

app.MapGet("/health", async (IServiceProvider sp, IEnumerable<INotificationChannel> channels, CancellationToken ct) =>
{
    var dbConnected = false;
    if (dbConfigured)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        dbConnected = await db.Database.CanConnectAsync(ct);
    }

    return Results.Ok(new
    {
        status = "healthy",
        service = "SamSync.Notifications",
        version = "2.1.0",
        dbConfigured,
        dbConnected,
        channels = await ChannelsAsync(channels, ct)
    });
});

app.MapGet("/api/engine/status", async (IServiceProvider sp, IEnumerable<INotificationChannel> channels, CancellationToken ct) =>
{
    var channelSummary = await ChannelsAsync(channels, ct);
    if (!dbConfigured)
    {
        return Results.Ok(new
        {
            service = "SamSync.Notifications",
            version = "2.1.0",
            dbConfigured = false,
            dbConnected = false,
            outbox = new { pending = 0, processed = 0, deadLetter = 0 },
            notifications = new { total = 0, unread = 0 },
            channels = channelSummary,
            recentOutbox = Array.Empty<object>()
        });
    }

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
    var dbConnected = await db.Database.CanConnectAsync(ct);

    var pendingCount = await db.OutboxEvents.CountAsync(e => e.Status == "Pending", ct);
    var processedCount = await db.OutboxEvents.CountAsync(e => e.Status == "Processed", ct);
    var deadLetterCount = await db.OutboxEvents.CountAsync(e => e.Status == "DeadLetter", ct);
    var totalNotifications = await db.Notifications.CountAsync(ct);
    var unreadNotifications = await db.Notifications.CountAsync(n => !n.IsRead, ct);

    var recentOutbox = await db.OutboxEvents.AsNoTracking()
        .OrderByDescending(e => e.CreatedAt)
        .Take(20)
        .Select(e => new
        {
            e.Id,
            e.SourceApp,
            e.EventType,
            e.Status,
            e.RetryCount,
            e.LastError,
            e.CreatedAt,
            e.ProcessedAt
        })
        .ToListAsync(ct);

    return Results.Ok(new
    {
        service = "SamSync.Notifications",
        version = "2.1.0",
        dbConfigured,
        dbConnected,
        outbox = new { pending = pendingCount, processed = processedCount, deadLetter = deadLetterCount },
        notifications = new { total = totalNotifications, unread = unreadNotifications },
        channels = channelSummary,
        recentOutbox
    });
});

app.MapPost("/api/outbox/process", async (IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    // Wake the background loop instead of dispatching inside the request: callers fire and forget with a 5 s
    // timeout, and a batch cut off by that abort could stop between sending and saving (issue #353).
    sp.GetRequiredService<OutboxNotificationWorker>().TriggerImmediatePoll();
    return Results.Accepted(value: new { queued = true });
});

app.MapPost("/api/outbox/{id:guid}/retry", async (Guid id, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
    var evt = await db.OutboxEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
    if (evt is null)
    {
        return Results.NotFound(new { error = "Outbox event not found." });
    }

    evt.Status = "Pending";
    evt.RetryCount = 0;
    evt.LastError = null;
    evt.ProcessedAt = null;
    await db.SaveChangesAsync(ct);

    var worker = sp.GetRequiredService<OutboxNotificationWorker>();
    var processedCount = await worker.ProcessPendingBatchAsync(ct);
    return Results.Ok(new { retried = true, eventId = id, processedCount });
});

// Issue #148: one account email (a set-your-password or reset link, or an access decision), sent now through the email
// connection and never saved, because the link in it must exist only in the email. A busy server gets three tries.
app.MapGet("/api/account-email", async (IEnumerable<INotificationChannel> channels, CancellationToken ct) =>
    Results.Ok(new { configured = await channels.OfType<SmtpNotificationChannel>().Single().SettingsAsync(ct) is not null }));

app.MapPost("/api/account-email", async (AccountEmailRequest req, IEnumerable<INotificationChannel> channels, CancellationToken ct) =>
{
    if (!System.Net.Mail.MailAddress.TryCreate(req.To?.Trim(), out var to) || string.IsNullOrWhiteSpace(req.Subject) ||
        req.Subject.Length > 160 || string.IsNullOrWhiteSpace(req.Text) || req.Text.Length > 4000)
    {
        return Results.BadRequest(new { error = "A valid address, a subject and a text are required." });
    }

    var smtp = channels.OfType<SmtpNotificationChannel>().Single();
    if (await smtp.SettingsAsync(ct) is null)
    {
        return Results.Ok(new { status = "Skipped", configured = false, detail = "No email connection in the Admin console" });
    }

    var ctx = new NotificationDispatchContext(
        new PlatformNotification { Title = req.Subject.Trim(), Message = req.Text },
        new SharedUser { Email = to.Address },
        new NotificationChannelPreferences(),
        new HashSet<string> { "email" },
        EmailText: req.Text);
    ChannelDeliveryLog log = null!;
    for (var attempt = 1; attempt <= 3; attempt++)
    {
        log = await smtp.SendAsync(ctx, ct);
        if (log.Status != "Failed" || !log.Retryable || attempt == 3) break;
        await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
    }
    return Results.Ok(new { status = log.Status, configured = true, detail = log.Detail });
});

app.MapGet("/api/customer-email", async (IEnumerable<INotificationChannel> channels, CancellationToken ct) =>
    Results.Ok(new { configured = await channels.OfType<SmtpNotificationChannel>().Single().SettingsAsync(ct) is not null }));

app.MapPost("/api/customer-email", async (CustomerEmailDispatchRequest req, IEnumerable<INotificationChannel> channels, CancellationToken ct) =>
{
    if (!TryNormalizeAddresses(req.To, minCount: 1, maxCount: 50, out var to) ||
        !TryNormalizeAddresses(req.Cc ?? [], minCount: 0, maxCount: 20, out var cc))
    {
        return Results.BadRequest(new { error = "Between 1 and 50 valid To addresses and up to 20 valid Cc addresses are required." });
    }

    string? replyTo = null;
    if (!string.IsNullOrWhiteSpace(req.ReplyTo))
    {
        if (!TryNormalizeAddress(req.ReplyTo, out replyTo))
        {
            return Results.BadRequest(new { error = "ReplyTo must be a valid email address." });
        }
    }

    var subject = req.Subject?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(subject) || subject.Length > 200 || subject.Contains('\r') || subject.Contains('\n'))
    {
        return Results.BadRequest(new { error = "Subject is required and must be 200 characters or fewer." });
    }

    var text = req.Text ?? string.Empty;
    if (string.IsNullOrWhiteSpace(text) || text.Length > 12000)
    {
        return Results.BadRequest(new { error = "Text is required and must be 12000 characters or fewer." });
    }

    var smtp = channels.OfType<SmtpNotificationChannel>().Single();
    if (await smtp.SettingsAsync(ct) is null)
    {
        return Results.Ok(new { status = "Skipped", configured = false, detail = "No email connection in the Admin console" });
    }

    ChannelDeliveryLog log = null!;
    for (var attempt = 1; attempt <= 3; attempt++)
    {
        log = await smtp.SendDirectEmailAsync(to, cc, replyTo, subject, text, ct);
        if (log.Status != "Failed" || !log.Retryable || attempt == 3) break;
        await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
    }
    return Results.Ok(new { status = log.Status, configured = true, detail = log.Detail });
});

static bool TryNormalizeAddress(string? raw, out string normalized)
{
    normalized = string.Empty;
    var trimmed = raw?.Trim();
    if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 320 || trimmed.Any(char.IsControl))
    {
        return false;
    }
    if (!System.Net.Mail.MailAddress.TryCreate(trimmed, out var parsed) ||
        !string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
    {
        return false;
    }
    normalized = parsed.Address;
    return true;
}

static bool TryNormalizeAddresses(IReadOnlyList<string>? rawList, int minCount, int maxCount, out List<string> normalized)
{
    normalized = [];
    if (rawList is null || rawList.Count < minCount || rawList.Count > maxCount)
    {
        return false;
    }
    foreach (var raw in rawList)
    {
        if (!TryNormalizeAddress(raw, out var addr)) return false;
        normalized.Add(addr);
    }
    return true;
}

app.MapPost("/api/notifications/test", async (TestNotificationRequest? req, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    var eventId = Guid.NewGuid();
    var payload = new
    {
        recipientUserId = req?.RecipientUserId,
        // Issue #492: the notifier no longer widens to Admins and Leads by itself
        recipientRoles = req?.RecipientUserId is null ? new[] { "Admin", "Lead" } : null,
        title = string.IsNullOrWhiteSpace(req?.Title) ? "Notification Engine Test" : req!.Title!.Trim(),
        message = string.IsNullOrWhiteSpace(req?.Message)
            ? "Test notification dispatched from SamSync.Notifications."
            : req!.Message!.Trim(),
        deepLinkUrl = string.IsNullOrWhiteSpace(req?.DeepLinkUrl) ? "/" : req!.DeepLinkUrl!.Trim(),
        channels = req?.Channels
    };

    using (var scope = sp.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.OutboxEvents.Add(new PlatformOutboxEvent
        {
            Id = eventId,
            SourceApp = "samsync",
            EventType = "samsync.notification.test",
            CorrelationId = eventId.ToString("N"),
            PayloadJson = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Status = "Pending",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    var worker = sp.GetRequiredService<OutboxNotificationWorker>();
    var processedCount = await worker.ProcessPendingBatchAsync(ct);
    return Results.Ok(new { eventId, processedCount });
});

app.MapPost("/api/notifications/send", async (SendNotificationRequest req, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    var title = req.Title?.Trim() ?? string.Empty;
    var message = req.Message?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(title) || title.Length > 160)
    {
        return Results.BadRequest(new { error = "Title is required and must be 160 characters or fewer." });
    }
    if (string.IsNullOrWhiteSpace(message) || message.Length > 2000)
    {
        return Results.BadRequest(new { error = "Message is required and must be 2000 characters or fewer." });
    }

    var audience = req.Audience?.Trim().ToLowerInvariant() ?? string.Empty;
    if (audience is not ("all" or "users" or "roles"))
    {
        return Results.BadRequest(new { error = "Audience must be 'all', 'users', or 'roles'." });
    }

    var recipientUserIds = req.RecipientUserIds?.Distinct().ToArray() ?? [];
    var recipientRoles = req.RecipientRoles?
        .Where(r => !string.IsNullOrWhiteSpace(r))
        .Select(r => r.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray() ?? [];

    if (audience == "users" && recipientUserIds.Length == 0)
    {
        return Results.BadRequest(new { error = "Select at least one recipient user." });
    }
    if (audience == "roles" && recipientRoles.Length == 0)
    {
        return Results.BadRequest(new { error = "Select at least one target role." });
    }

    var deepLinkUrl = string.IsNullOrWhiteSpace(req.DeepLinkUrl) ? null : req.DeepLinkUrl.Trim();
    if (deepLinkUrl is not null && (!deepLinkUrl.StartsWith('/') || deepLinkUrl.StartsWith("//", StringComparison.Ordinal)))
    {
        return Results.BadRequest(new { error = "DeepLinkUrl must be a relative in-app path starting with '/'." });
    }

    var eventId = Guid.NewGuid();
    var payload = new
    {
        broadcastAll = audience == "all",
        recipientUserIds = audience == "users" ? recipientUserIds : null,
        recipientRoles = audience == "roles" ? recipientRoles : null,
        title,
        message,
        deepLinkUrl,
        channels = req.Channels,
        sentBy = req.SentByEmail
    };

    using (var scope = sp.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.OutboxEvents.Add(new PlatformOutboxEvent
        {
            Id = eventId,
            SourceApp = "samsync",
            EventType = audience == "all" ? "samsync.admin.announcement" : "samsync.admin.direct",
            CorrelationId = eventId.ToString("N"),
            PayloadJson = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            Status = "Pending",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    var worker = sp.GetRequiredService<OutboxNotificationWorker>();
    var processedCount = await worker.ProcessPendingBatchAsync(ct);

    var deliveredCount = 0;
    using (var verifyScope = sp.CreateScope())
    {
        var db = verifyScope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var prefix = $"outbox-{eventId:N}-";
        deliveredCount = await db.Notifications.CountAsync(
            n => n.DedupeKey != null && n.DedupeKey.StartsWith(prefix),
            ct);
    }

    return Results.Ok(new { eventId, audience, deliveredCount, processedCount });
});

app.MapGet("/api/notifications/stream", async (
    Guid? userId,
    HttpContext ctx,
    IServiceProvider sp,
    NotificationBroadcaster broadcaster) =>
{
    // One person's stream only: without a user the counts would be everybody's
    if (!userId.HasValue)
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-cache";
    ctx.Response.Headers["X-Accel-Buffering"] = "no";

    var ct = ctx.RequestAborted;
    long? lastVersion = userId.HasValue ? broadcaster.GetVersion(userId.Value) : null;
    int? lastUnreadCount = null;
    Guid? lastLatestId = null;
    var lastHeartbeatAt = DateTimeOffset.UtcNow;
    var firstTick = true;

    try
    {
        while (!ct.IsCancellationRequested)
        {
            var unreadCount = 0;
            Guid? latestId = null;
            var currentVersion = userId.HasValue ? broadcaster.GetVersion(userId.Value) : 0;

            if (dbConfigured)
            {
                using var scope = sp.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
                var query = db.Notifications.AsNoTracking().AsQueryable();
                if (userId.HasValue)
                {
                    query = query.Where(n => n.RecipientUserId == userId.Value);
                }

                unreadCount = await query.CountAsync(n => !n.IsRead, ct);
                latestId = await query
                    .OrderByDescending(n => n.CreatedAt)
                    .Select(n => (Guid?)n.Id)
                    .FirstOrDefaultAsync(ct);
            }

            var changed = !firstTick && (
                (userId.HasValue && currentVersion != lastVersion) ||
                unreadCount != lastUnreadCount ||
                latestId != lastLatestId);

            if (firstTick)
            {
                var syncPayload = JsonSerializer.Serialize(new
                {
                    unreadCount,
                    latestNotificationId = latestId,
                    timestamp = DateTimeOffset.UtcNow
                });
                await ctx.Response.WriteAsync($"event: notification-sync\ndata: {syncPayload}\n\n", ct);
                await ctx.Response.Body.FlushAsync(ct);
                firstTick = false;
                lastHeartbeatAt = DateTimeOffset.UtcNow;
            }
            else if (changed)
            {
                var createdPayload = JsonSerializer.Serialize(new
                {
                    unreadCount,
                    latestNotificationId = latestId,
                    timestamp = DateTimeOffset.UtcNow
                });
                await ctx.Response.WriteAsync($"event: notification-created\ndata: {createdPayload}\n\n", ct);
                await ctx.Response.Body.FlushAsync(ct);
                lastHeartbeatAt = DateTimeOffset.UtcNow;
            }
            else if (DateTimeOffset.UtcNow - lastHeartbeatAt >= TimeSpan.FromSeconds(15))
            {
                var heartbeatPayload = JsonSerializer.Serialize(new
                {
                    unreadCount,
                    timestamp = DateTimeOffset.UtcNow
                });
                await ctx.Response.WriteAsync($"event: notification-heartbeat\ndata: {heartbeatPayload}\n\n", ct);
                await ctx.Response.Body.FlushAsync(ct);
                lastHeartbeatAt = DateTimeOffset.UtcNow;
            }

            lastVersion = currentVersion;
            lastUnreadCount = unreadCount;
            lastLatestId = latestId;

            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        // Client disconnected cleanly
    }
});

app.Run();

public sealed record TestNotificationRequest(
    Guid? RecipientUserId,
    string? Title,
    string? Message,
    string? DeepLinkUrl,
    string[]? Channels);

public sealed record AccountEmailRequest(string? To, string? Subject, string? Text);

public sealed record CustomerEmailDispatchRequest(
    IReadOnlyList<string>? To,
    IReadOnlyList<string>? Cc,
    string? ReplyTo,
    string? Subject,
    string? Text);

public sealed record SendNotificationRequest(
    string Audience,
    Guid[]? RecipientUserIds,
    string[]? RecipientRoles,
    string Title,
    string Message,
    string? DeepLinkUrl,
    string[]? Channels,
    string? SentByEmail);
