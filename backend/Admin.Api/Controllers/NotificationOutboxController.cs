using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #28: notifications the engine couldn't deliver, for Admins. Events still retrying with back-off, and those it gave up on
/// (dead letter), with how many attempts and the last error. The error names users by id and channels, never an address.
/// Retry hands a dead-lettered event back to the engine, which sends only the channels that failed.
/// </summary>
[ApiController]
[Route("api/notification-outbox")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class NotificationOutboxController(IServiceProvider services, IConfiguration configuration) : ControllerBase
{
    public const string HttpClientName = "notify-engine";

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db)
        {
            return Ok(new { available = false, pending = 0, retrying = 0, deadLetter = 0, events = Array.Empty<object>() });
        }

        var outbox = db.OutboxEvents.AsNoTracking();
        var failing = outbox.Where(e => e.Status == "DeadLetter" || (e.Status == "Pending" && e.RetryCount > 0));
        return Ok(new
        {
            available = true,
            pending = await outbox.CountAsync(e => e.Status == "Pending" && e.RetryCount == 0, ct),
            retrying = await outbox.CountAsync(e => e.Status == "Pending" && e.RetryCount > 0, ct),
            deadLetter = await outbox.CountAsync(e => e.Status == "DeadLetter", ct),
            // The payload is left out: it holds the message itself
            events = await failing.OrderByDescending(e => e.CreatedAt).Take(50)
                .Select(e => new { e.Id, e.SourceApp, e.EventType, e.Status, attempts = e.RetryCount, e.LastError, e.CreatedAt, e.ProcessedAt })
                .ToListAsync(ct),
        });
    }

    [HttpPost("{id:guid}/retry")]
    public async Task<IActionResult> Retry(Guid id, CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is not { } db) return Conflict(new { error = "Retrying needs the PostgreSQL database." });
        var evt = await db.OutboxEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);
        if (evt is null) return NotFound(new { error = "That notification no longer exists." });
        // Events still retrying are tried again by the engine on their own
        if (evt.Status != "DeadLetter") return Conflict(new { error = "Only a notification the engine gave up on can be retried." });

        var baseUrl = configuration["NOTIFY_ENGINE_URL"]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl)) return Conflict(new { error = "The notification engine isn't set up (NOTIFY_ENGINE_URL)." });

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/outbox/{id}/retry");
        if (configuration["INTERNAL_SERVICE_KEY"]?.Trim() is { Length: > 0 } key) request.Headers.Add("X-Internal-Key", key);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(60));
        int status;
        try
        {
            using var response = await services.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName).SendAsync(request, cts.Token);
            status = (int)response.StatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            status = 0;
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ? actor : null,
            SourceApp = "admin",
            Action = status is >= 200 and < 300 ? "NotificationRetried" : "NotificationRetryFailed",
            EntitySchema = "platform",
            EntityTable = "outbox_events",
            EntityId = id,
            DiffJson = JsonSerializer.Serialize(new { evt.EventType, engineStatus = status }),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(CancellationToken.None);

        return status is >= 200 and < 300
            ? Ok(new { retried = true })
            : StatusCode(StatusCodes.Status502BadGateway, new { error = "The notification engine couldn't retry it. Try again in a minute." });
    }
}
