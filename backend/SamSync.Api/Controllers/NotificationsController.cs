using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController(
    ISamSyncRepository repo,
    NotifyEngineClient notifyClient,
    IServiceProvider serviceProvider) : ControllerBase
{
    private Guid? TryGetCurrentUserId()
    {
        if (User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient))
        {
            return null;
        }
        return Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed)
            ? parsed
            : null;
    }

    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<ActionResult<IEnumerable<NotificationDto>>> GetAll(
        [FromQuery] bool unreadOnly = false,
        CancellationToken ct = default)
        => Ok(await repo.GetNotificationsAsync(TryGetCurrentUserId(), unreadOnly, ct));

    [HttpGet("summary")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<ActionResult<NotificationSummaryDto>> GetSummary(CancellationToken ct)
        => Ok(await repo.GetNotificationSummaryAsync(TryGetCurrentUserId(), ct));

    [HttpPost("{id}/read")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<IActionResult> MarkRead(string id, CancellationToken ct)
        => await repo.MarkNotificationReadAsync(id, TryGetCurrentUserId(), ct) ? NoContent() : NotFound();

    [HttpPost("read-all")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var updatedCount = await repo.MarkAllNotificationsReadAsync(TryGetCurrentUserId(), ct);
        return Ok(new { updatedCount });
    }

    [HttpGet("preferences")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<ActionResult<NotificationPreferencesDto>> GetPreferences(CancellationToken ct)
        => Ok(await repo.GetNotificationPreferencesAsync(TryGetCurrentUserId(), ct));

    [HttpPut("preferences")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<ActionResult<NotificationPreferencesDto>> UpdatePreferences(
        [FromBody] NotificationPreferencesDto preferences,
        CancellationToken ct)
        => Ok(await repo.UpdateNotificationPreferencesAsync(TryGetCurrentUserId(), preferences, ct));

    [HttpGet("stream")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task Stream(CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        var userId = TryGetCurrentUserId();

        try
        {
            if (notifyClient.IsConfigured && await notifyClient.TryProxySseAsync(userId, Response, ct))
            {
                return;
            }

            // Local fallback SSE loop when NOTIFY_ENGINE_URL is not configured or temporarily unavailable
            int? lastUnread = null;
            string? lastLatestId = null;
            var lastHeartbeatAt = DateTimeOffset.UtcNow;
            var firstTick = true;

            while (!ct.IsCancellationRequested)
            {
                var summary = await repo.GetNotificationSummaryAsync(userId, ct);
                var items = await repo.GetNotificationsAsync(userId, false, ct);
                var latestId = items.FirstOrDefault()?.Id;

                if (firstTick)
                {
                    var syncJson = JsonSerializer.Serialize(new
                    {
                        unreadCount = summary.UnreadCount,
                        latestNotificationId = latestId,
                        timestamp = DateTimeOffset.UtcNow
                    });
                    await Response.WriteAsync($"event: notification-sync\ndata: {syncJson}\n\n", ct);
                    await Response.Body.FlushAsync(ct);
                    firstTick = false;
                    lastHeartbeatAt = DateTimeOffset.UtcNow;
                }
                else if (summary.UnreadCount != lastUnread || latestId != lastLatestId)
                {
                    var createdJson = JsonSerializer.Serialize(new
                    {
                        unreadCount = summary.UnreadCount,
                        latestNotificationId = latestId,
                        timestamp = DateTimeOffset.UtcNow
                    });
                    await Response.WriteAsync($"event: notification-created\ndata: {createdJson}\n\n", ct);
                    await Response.Body.FlushAsync(ct);
                    lastHeartbeatAt = DateTimeOffset.UtcNow;
                }
                else if (DateTimeOffset.UtcNow - lastHeartbeatAt >= TimeSpan.FromSeconds(15))
                {
                    var hbJson = JsonSerializer.Serialize(new
                    {
                        unreadCount = summary.UnreadCount,
                        timestamp = DateTimeOffset.UtcNow
                    });
                    await Response.WriteAsync($"event: notification-heartbeat\ndata: {hbJson}\n\n", ct);
                    await Response.Body.FlushAsync(ct);
                    lastHeartbeatAt = DateTimeOffset.UtcNow;
                }

                lastUnread = summary.UnreadCount;
                lastLatestId = latestId;
                await Task.Delay(TimeSpan.FromSeconds(4), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Client disconnected cleanly
        }
    }

    [HttpGet("engine/status")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> GetEngineStatus(CancellationToken ct)
    {
        // Issue #29: when the engine is down, read the same figures from the database instead of answering 502
        string? engineError = null;
        if (notifyClient.IsConfigured)
        {
            try
            {
                var json = await notifyClient.GetEngineStatusJsonAsync(ct);
                if (json is not null)
                {
                    return Content(json, "application/json");
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                engineError = ex.Message;
            }
        }

        var db = serviceProvider.GetService<PlatformDbContext>();
        if (db is null)
        {
            var summary = await repo.GetNotificationSummaryAsync(null, ct);
            return Ok(new
            {
                service = "SamSync.Notifications (InMemory Fallback)",
                dbConfigured = false,
                dbConnected = false,
                outbox = new { pending = 0, processed = 0, deadLetter = 0 },
                notifications = new { total = summary.TotalCount, unread = summary.UnreadCount },
                channels = Array.Empty<object>(),
                recentOutbox = Array.Empty<object>()
            });
        }

        var pending = await db.OutboxEvents.CountAsync(e => e.Status == "Pending", ct);
        var processed = await db.OutboxEvents.CountAsync(e => e.Status == "Processed", ct);
        var deadLetter = await db.OutboxEvents.CountAsync(e => e.Status == "DeadLetter", ct);
        var totalN = await db.Notifications.CountAsync(ct);
        var unreadN = await db.Notifications.CountAsync(n => !n.IsRead, ct);
        var recent = await db.OutboxEvents.AsNoTracking()
            .OrderByDescending(e => e.CreatedAt)
            .Take(20)
            .Select(e => new { e.Id, e.SourceApp, e.EventType, e.Status, e.RetryCount, e.LastError, e.CreatedAt, e.ProcessedAt })
            .ToListAsync(ct);

        return Ok(new
        {
            service = "SamSync.Notifications (Direct DB Fallback)",
            engineReachable = notifyClient.IsConfigured ? engineError is null : (bool?)null,
            engineError,
            dbConfigured = true,
            dbConnected = await db.Database.CanConnectAsync(ct),
            outbox = new { pending, processed, deadLetter },
            notifications = new { total = totalN, unread = unreadN },
            channels = Array.Empty<object>(),
            recentOutbox = recent
        });
    }

    [HttpPost("engine/process")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> ProcessOutbox(CancellationToken ct)
    {
        if (!notifyClient.IsConfigured)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                error = "NOTIFY_ENGINE_URL is not configured in this environment."
            });
        }

        try
        {
            var json = await notifyClient.TriggerProcessJsonAsync(ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("engine/test")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> SendTestNotification(
        [FromBody] AdminTestNotificationPayload? payload,
        CancellationToken ct)
    {
        var targetUserId = payload?.RecipientUserId ?? TryGetCurrentUserId();
        var reqBody = new
        {
            recipientUserId = targetUserId,
            title = string.IsNullOrWhiteSpace(payload?.Title) ? "SAMSync Test Notification" : payload!.Title!.Trim(),
            message = string.IsNullOrWhiteSpace(payload?.Message)
                ? "Notification engine test triggered by administrator."
                : payload!.Message!.Trim(),
            deepLinkUrl = string.IsNullOrWhiteSpace(payload?.DeepLinkUrl) ? "/" : payload!.DeepLinkUrl!.Trim(),
            channels = payload?.Channels
        };

        string? engineError = null;
        if (notifyClient.IsConfigured)
        {
            try
            {
                var json = await notifyClient.SendTestNotificationJsonAsync(reqBody, ct);
                return Content(json ?? "{}", "application/json");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Issue #29: queue it instead; the engine picks it up from the outbox when it's back
                engineError = ex.Message;
            }
        }

        var bus = serviceProvider.GetService<IMessageBus>();
        if (bus is not null)
        {
            await bus.PublishAsync("samsync", "samsync.notification.test", reqBody, ct: ct);
            return Ok(new
            {
                queued = true,
                engineError,
                message = engineError is null
                    ? "Queued to platform.outbox_events (NOTIFY_ENGINE_URL not configured)."
                    : "The notification engine didn't answer, so this was queued to platform.outbox_events and goes out when it's back.",
            });
        }

        if (engineError is not null)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = engineError });
        }

        return StatusCode(StatusCodes.Status503ServiceUnavailable, new
        {
            error = "Neither NOTIFY_ENGINE_URL nor database outbox is configured in Local Demo Mode."
        });
    }

    [HttpPost("engine/outbox/{id:guid}/retry")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> RetryOutboxEvent(Guid id, CancellationToken ct)
    {
        string? engineError = null;
        if (notifyClient.IsConfigured)
        {
            try
            {
                var json = await notifyClient.RetryOutboxJsonAsync(id, ct);
                return Content(json ?? "{}", "application/json");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Issue #29: requeue it in the database instead; the engine retries it when it's back
                engineError = ex.Message;
            }
        }

        var db = serviceProvider.GetService<PlatformDbContext>();
        if (db is null)
        {
            return engineError is not null
                ? StatusCode(StatusCodes.Status502BadGateway, new { error = engineError })
                : StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "NOTIFY_ENGINE_URL is not configured." });
        }

        var evt = await db.OutboxEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (evt is null) return NotFound(new { error = "Outbox event not found." });

        evt.Status = "Pending";
        evt.RetryCount = 0;
        evt.LastError = null;
        evt.ProcessedAt = null;
        await db.SaveChangesAsync(ct);

        return Ok(new { retried = true, eventId = id, processedCount = 0 });
    }

    [HttpPost("admin/send")]
    [Authorize(Policy = AuthorizationPolicies.NotificationsSend)]
    public async Task<IActionResult> SendAdminNotification(
        [FromBody] AdminSendNotificationPayload payload,
        CancellationToken ct)
    {
        var title = payload.Title?.Trim() ?? string.Empty;
        var message = payload.Message?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(title) || title.Length > 160)
        {
            return BadRequest(new { error = "Title is required and must be 160 characters or fewer." });
        }
        if (string.IsNullOrWhiteSpace(message) || message.Length > 2000)
        {
            return BadRequest(new { error = "Message is required and must be 2000 characters or fewer." });
        }

        var audience = payload.Audience?.Trim().ToLowerInvariant() ?? string.Empty;
        if (audience is not ("all" or "users" or "roles"))
        {
            return BadRequest(new { error = "Audience must be 'all', 'users', or 'roles'." });
        }

        var recipientUserIds = payload.RecipientUserIds?.Distinct().ToArray() ?? [];
        var recipientRoles = payload.RecipientRoles?
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];

        if (audience == "users" && recipientUserIds.Length == 0)
        {
            return BadRequest(new { error = "Select at least one user recipient." });
        }
        if (audience == "roles" && recipientRoles.Length == 0)
        {
            return BadRequest(new { error = "Select at least one target role." });
        }

        var deepLinkUrl = string.IsNullOrWhiteSpace(payload.DeepLinkUrl) ? null : payload.DeepLinkUrl.Trim();
        if (deepLinkUrl is not null && (!deepLinkUrl.StartsWith('/') || deepLinkUrl.StartsWith("//", StringComparison.Ordinal)))
        {
            return BadRequest(new { error = "DeepLinkUrl must be a relative in-app path starting with '/'." });
        }

        var sentByEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

        // The audit entry is written only once we know what happened (issue #17): "Sent" after the engine or the
        // direct dispatch succeeded, "DispatchFailed" when the engine call failed, so the log never claims a send
        // that didn't happen.
        async Task WriteAuditAsync(string action, string? error)
        {
            var db = serviceProvider.GetService<PlatformDbContext>();
            if (db is null) return;
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = TryGetCurrentUserId(),
                SourceApp = "samsync",
                Action = action,
                EntitySchema = "platform",
                EntityTable = "notifications",
                DiffJson = JsonSerializer.Serialize(new
                {
                    audience,
                    title,
                    recipientUserIds = audience == "users" ? recipientUserIds : null,
                    recipientRoles = audience == "roles" ? recipientRoles : null,
                    channels = payload.Channels,
                    error
                }),
                OccurredAt = DateTimeOffset.UtcNow
            });
            // CancellationToken.None: a client that disconnects mid-send must not lose the audit row.
            await db.SaveChangesAsync(CancellationToken.None);
        }

        if (notifyClient.IsConfigured)
        {
            var forwardPayload = new
            {
                audience,
                recipientUserIds = audience == "users" ? recipientUserIds : null,
                recipientRoles = audience == "roles" ? recipientRoles : null,
                title,
                message,
                deepLinkUrl,
                channels = payload.Channels,
                sentByEmail
            };
            string? json;
            try
            {
                json = await notifyClient.SendAdminNotificationJsonAsync(forwardPayload, ct);
            }
            catch (Exception ex)
            {
                await WriteAuditAsync("AdminNotificationDispatchFailed", ex.Message);
                return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
            }
            await WriteAuditAsync("AdminNotificationSent", null);
            return Content(json ?? "{}", "application/json");
        }

        var deliveredCount = await repo.DispatchDirectNotificationsAsync(
            new AdminNotificationDispatch(
                audience,
                recipientUserIds,
                recipientRoles,
                title,
                message,
                deepLinkUrl,
                sentByEmail),
            ct);
        await WriteAuditAsync("AdminNotificationSent", null);

        return Ok(new
        {
            eventId = Guid.NewGuid(),
            audience,
            deliveredCount,
            processedCount = 1
        });
    }
}

public sealed record AdminTestNotificationPayload(
    Guid? RecipientUserId,
    string? Title,
    string? Message,
    string? DeepLinkUrl,
    string[]? Channels);

public sealed record AdminSendNotificationPayload(
    string Audience,
    Guid[]? RecipientUserIds,
    string[]? RecipientRoles,
    string Title,
    string Message,
    string? DeepLinkUrl,
    string[]? Channels);
