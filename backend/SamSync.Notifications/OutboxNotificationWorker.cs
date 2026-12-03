using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Notifications;

public sealed class OutboxNotificationWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<OutboxNotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingEventsAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Error processing notification outbox events.");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }

    private async Task ProcessPendingEventsAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

        var pending = await db.OutboxEvents
            .Where(e => e.Status == "Pending")
            .OrderBy(e => e.CreatedAt)
            .Take(20)
            .ToListAsync(ct);

        if (pending.Count == 0) return;

        var defaultRecipients = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null && (u.AppRole == "Admin" || u.AppRole == "Lead"))
            .Select(u => u.Id)
            .ToListAsync(ct);

        foreach (var evt in pending)
        {
            try
            {
                using var doc = JsonDocument.Parse(evt.PayloadJson);
                var root = doc.RootElement;

                var title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString() ?? evt.EventType
                    : evt.EventType;
                var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString() ?? evt.PayloadJson
                    : evt.PayloadJson;
                var deepLinkUrl = root.TryGetProperty("deepLinkUrl", out var d) && d.ValueKind == JsonValueKind.String
                    ? d.GetString()
                    : null;

                var recipients = new List<Guid>();
                if (root.TryGetProperty("recipientUserId", out var r)
                    && r.ValueKind == JsonValueKind.String
                    && Guid.TryParse(r.GetString(), out var explicitRecipient))
                {
                    recipients.Add(explicitRecipient);
                }
                else
                {
                    recipients.AddRange(defaultRecipients);
                }

                foreach (var recipientId in recipients.Distinct())
                {
                    var dedupeKey = $"outbox-{evt.Id:N}-{recipientId:N}";
                    var exists = await db.Notifications.AnyAsync(n => n.DedupeKey == dedupeKey, ct);
                    if (exists) continue;

                    db.Notifications.Add(new PlatformNotification
                    {
                        Id = Guid.NewGuid(),
                        RecipientUserId = recipientId,
                        SourceApp = evt.SourceApp,
                        EventType = evt.EventType,
                        DedupeKey = dedupeKey,
                        Title = title,
                        Message = message,
                        DeepLinkUrl = deepLinkUrl,
                        IsRead = false,
                        DeliveryLogsJson = JsonSerializer.Serialize(new[]
                        {
                            new { channel = "in_app", status = "Delivered", at = DateTimeOffset.UtcNow }
                        }),
                        CreatedAt = DateTimeOffset.UtcNow
                    });
                }

                evt.Status = "Processed";
                evt.ProcessedAt = DateTimeOffset.UtcNow;
            }
            catch (Exception ex)
            {
                evt.RetryCount++;
                evt.LastError = ex.Message;
                evt.Status = evt.RetryCount >= 5 ? "DeadLetter" : "Pending";
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
