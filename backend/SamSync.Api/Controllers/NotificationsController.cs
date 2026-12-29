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
        => Ok(await repo.GetNotificationPreferencesAsync(TryGetCurrentUserId(), ct) with { Types = NotificationTypes.All });

    [HttpPut("preferences")]
    [Authorize(Policy = AuthorizationPolicies.AnyAuthenticated)]
    public async Task<ActionResult<NotificationPreferencesDto>> UpdatePreferences(
        [FromBody] NotificationPreferencesDto preferences,
        CancellationToken ct)
        // Urgent and unknown types are dropped: they can't be switched off
        => Ok(await repo.UpdateNotificationPreferencesAsync(TryGetCurrentUserId(),
            preferences with { MutedTypes = preferences.MutedTypes?.Where(NotificationTypes.CanMute).Distinct().ToArray() }, ct)
            with { Types = NotificationTypes.All });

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
            var db = serviceProvider.GetService<SamSyncDbContext>();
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
                // The reason is in the audit log; the page gets a fixed message, so engine internals stay on the server
                return StatusCode(StatusCodes.Status502BadGateway, new { error = "The notification engine couldn't send it. The audit log has the reason." });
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

public sealed record AdminSendNotificationPayload(
    string Audience,
    Guid[]? RecipientUserIds,
    string[]? RecipientRoles,
    string Title,
    string Message,
    string? DeepLinkUrl,
    string[]? Channels);
