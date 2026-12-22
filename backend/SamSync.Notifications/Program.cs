using SamSyncOrbit.Connectors;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Notifications;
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
    builder.Services.AddSharedPostgres(pgConnection!);
    builder.Services.AddSingleton<OutboxNotificationWorker>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<OutboxNotificationWorker>());
}

var app = builder.Build();

// Issue #29: an unhandled error answers with RFC 7807 ProblemDetails, never the exception text
app.UseExceptionHandler();

var expectedInternalKey = builder.Configuration["INTERNAL_SERVICE_KEY"]?.Trim();
// Azure Container Apps sets CONTAINER_APP_NAME. There, no key would leave every endpoint open to the rest of the environment.
if (string.IsNullOrEmpty(expectedInternalKey) && !string.IsNullOrEmpty(builder.Configuration["CONTAINER_APP_NAME"]))
{
    throw new InvalidOperationException("INTERNAL_SERVICE_KEY must be set when running in Azure.");
}
if (!string.IsNullOrEmpty(expectedInternalKey))
{
    var expectedKeyBytes = Encoding.UTF8.GetBytes(expectedInternalKey);
    app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.Equals("/health", StringComparison.OrdinalIgnoreCase))
        {
            await next();
            return;
        }

        var provided = ctx.Request.Headers["X-Internal-Key"].FirstOrDefault();
        if (string.IsNullOrEmpty(provided))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided);
        if (providedBytes.Length != expectedKeyBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(providedBytes, expectedKeyBytes))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await next();
    });
}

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

app.MapGet("/api/notifications", async (
    Guid? userId,
    bool? unreadOnly,
    int? limit,
    IServiceProvider sp,
    CancellationToken ct) =>
{
    if (!dbConfigured) return Results.Ok(Array.Empty<object>());

    var maxItems = Math.Clamp(limit ?? 50, 1, 100);
    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

    var query = db.Notifications.AsNoTracking().AsQueryable();
    if (userId.HasValue)
    {
        query = query.Where(n => n.RecipientUserId == userId.Value);
    }
    if (unreadOnly == true)
    {
        query = query.Where(n => !n.IsRead);
    }

    var items = await query
        .OrderByDescending(n => n.CreatedAt)
        .Take(maxItems)
        .ToListAsync(ct);
    return Results.Ok(items);
});

app.MapGet("/api/notifications/summary", async (Guid? userId, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured) return Results.Ok(new { unreadCount = 0, totalCount = 0 });

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

    var query = db.Notifications.AsNoTracking().AsQueryable();
    if (userId.HasValue)
    {
        query = query.Where(n => n.RecipientUserId == userId.Value);
    }

    var totalCount = await query.CountAsync(ct);
    var unreadCount = await query.CountAsync(n => !n.IsRead, ct);
    return Results.Ok(new { unreadCount, totalCount });
});

app.MapPost("/api/notifications/{id:guid}/read", async (Guid id, Guid? userId, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured) return Results.NotFound();

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

    var query = db.Notifications.Where(n => n.Id == id);
    if (userId.HasValue)
    {
        query = query.Where(n => n.RecipientUserId == userId.Value);
    }

    var item = await query.FirstOrDefaultAsync(ct);
    if (item is null) return Results.NotFound();

    if (!item.IsRead)
    {
        item.IsRead = true;
        item.ReadAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    return Results.NoContent();
});

app.MapPost("/api/notifications/read-all", async (Guid? userId, IServiceProvider sp, CancellationToken ct) =>
{
    if (!userId.HasValue)
    {
        return Results.BadRequest(new { error = "userId query parameter is required." });
    }
    if (!dbConfigured)
    {
        return Results.Ok(new { updatedCount = 0 });
    }

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
    var unread = await db.Notifications
        .Where(n => n.RecipientUserId == userId.Value && !n.IsRead)
        .ToListAsync(ct);

    if (unread.Count == 0)
    {
        return Results.Ok(new { updatedCount = 0 });
    }

    var now = DateTimeOffset.UtcNow;
    foreach (var item in unread)
    {
        item.IsRead = true;
        item.ReadAt = now;
    }

    await db.SaveChangesAsync(ct);
    return Results.Ok(new { updatedCount = unread.Count });
});

app.MapPost("/api/outbox/process", async (IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    var worker = sp.GetRequiredService<OutboxNotificationWorker>();
    var processedCount = await worker.ProcessPendingBatchAsync(ct);
    return Results.Ok(new { processedCount });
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

public sealed record SendNotificationRequest(
    string Audience,
    Guid[]? RecipientUserIds,
    string[]? RecipientRoles,
    string Title,
    string Message,
    string? DeepLinkUrl,
    string[]? Channels,
    string? SentByEmail);
