using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Notifications;

public sealed class OutboxNotificationWorker(
    IServiceScopeFactory scopeFactory,
    IEnumerable<INotificationChannel> channels,
    NotificationBroadcaster broadcaster,
    ILogger<OutboxNotificationWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IReadOnlyList<INotificationChannel> _channels = channels.ToList();
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private readonly SemaphoreSlim _processingLock = new(1, 1);

    public void TriggerImmediatePoll()
    {
        if (_wakeSignal.CurrentCount == 0)
        {
            _wakeSignal.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Error processing notification outbox events.");
            }

            try
            {
                await _wakeSignal.WaitAsync(TimeSpan.FromSeconds(10), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<int> ProcessPendingBatchAsync(CancellationToken ct)
    {
        await _processingLock.WaitAsync(ct);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

            var pending = await db.OutboxEvents
                .Where(e => e.Status == "Pending")
                .OrderBy(e => e.CreatedAt)
                .Take(25)
                .ToListAsync(ct);

            if (pending.Count == 0)
            {
                return 0;
            }

            var activeUsers = await db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.ArchivedAt == null)
                .ToListAsync(ct);

            var usersById = activeUsers.ToDictionary(u => u.Id);
            var userPrefsById = await db.UserPreferences.AsNoTracking()
                .ToDictionaryAsync(p => p.UserId, ct);

            var processedCount = 0;

            foreach (var evt in pending)
            {
                try
                {
                    using var doc = JsonDocument.Parse(evt.PayloadJson);
                    var root = doc.RootElement;

                    var title = ReadString(root, "title") ?? evt.EventType;
                    var message = ReadString(root, "message") ?? evt.PayloadJson;
                    var deepLinkUrl = ReadString(root, "deepLinkUrl");
                    var explicitChannels = ReadStringSet(root, "channels");

                    var recipients = ResolveRecipients(root, activeUsers, usersById);

                    foreach (var recipient in recipients)
                    {
                        var dedupeKey = $"outbox-{evt.Id:N}-{recipient.Id:N}";
                        var exists = await db.Notifications.AnyAsync(n => n.DedupeKey == dedupeKey, ct);
                        if (exists) continue;

                        userPrefsById.TryGetValue(recipient.Id, out var prefRow);
                        var prefs = NotificationChannelPreferences.Parse(prefRow?.ChannelsJson);

                        var inAppExplicit = explicitChannels is not null && explicitChannels.Contains("in_app");
                        var storeInApp = prefs.InApp || inAppExplicit;

                        var now = DateTimeOffset.UtcNow;
                        var notification = new PlatformNotification
                        {
                            Id = Guid.NewGuid(),
                            RecipientUserId = recipient.Id,
                            SourceApp = evt.SourceApp,
                            EventType = evt.EventType,
                            DedupeKey = dedupeKey,
                            Title = title,
                            Message = message,
                            DeepLinkUrl = deepLinkUrl,
                            IsRead = false,
                            CreatedAt = now
                        };

                        var logs = new List<ChannelDeliveryLog>
                        {
                            new("in_app", storeInApp ? "Delivered" : "Muted", now, storeInApp ? null : "Disabled in user preferences")
                        };

                        var dispatchCtx = new NotificationDispatchContext(notification, recipient, prefs, explicitChannels);
                        foreach (var channel in _channels)
                        {
                            if (channel.IsConfigured || (explicitChannels is not null && explicitChannels.Contains(channel.ChannelName)))
                            {
                                var log = await channel.SendAsync(dispatchCtx, ct);
                                logs.Add(log);
                            }
                        }

                        if (storeInApp)
                        {
                            notification.DeliveryLogsJson = JsonSerializer.Serialize(logs, JsonOptions);
                            db.Notifications.Add(notification);
                            broadcaster.NotifyUser(recipient.Id);
                        }
                    }

                    evt.Status = "Processed";
                    evt.LastError = null;
                    evt.ProcessedAt = DateTimeOffset.UtcNow;
                    processedCount++;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    evt.RetryCount++;
                    evt.LastError = ex.Message;
                    evt.Status = evt.RetryCount >= 5 ? "DeadLetter" : "Pending";
                    logger.LogWarning(ex, "Failed to process outbox event {EventId} (attempt {RetryCount})", evt.Id, evt.RetryCount);
                }
            }

            await db.SaveChangesAsync(ct);
            return processedCount;
        }
        finally
        {
            _processingLock.Release();
        }
    }

    private static List<SharedUser> ResolveRecipients(
        JsonElement root,
        IReadOnlyList<SharedUser> activeUsers,
        IReadOnlyDictionary<Guid, SharedUser> usersById)
    {
        var resolved = new List<SharedUser>();
        var seen = new HashSet<Guid>();

        if (TryGetPropertyCaseInsensitive(root, "broadcastAll", out var broadcastEl) &&
            broadcastEl.ValueKind == JsonValueKind.True)
        {
            foreach (var user in activeUsers)
            {
                if (seen.Add(user.Id))
                {
                    resolved.Add(user);
                }
            }

            return resolved;
        }

        if (TryGetPropertyCaseInsensitive(root, "recipientUserId", out var singleEl) &&
            singleEl.ValueKind == JsonValueKind.String &&
            Guid.TryParse(singleEl.GetString(), out var singleId) &&
            usersById.TryGetValue(singleId, out var singleUser) &&
            seen.Add(singleUser.Id))
        {
            resolved.Add(singleUser);
        }

        if (TryGetPropertyCaseInsensitive(root, "recipientUserIds", out var multiEl) &&
            multiEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in multiEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String &&
                    Guid.TryParse(item.GetString(), out var id) &&
                    usersById.TryGetValue(id, out var user) &&
                    seen.Add(user.Id))
                {
                    resolved.Add(user);
                }
            }
        }

        if (resolved.Count == 0 &&
            TryGetPropertyCaseInsensitive(root, "recipientRoles", out var rolesEl) &&
            rolesEl.ValueKind == JsonValueKind.Array)
        {
            var targetRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in rolesEl.EnumerateArray())
            {
                var role = item.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(role))
                {
                    targetRoles.Add(role);
                }
            }

            if (targetRoles.Count > 0)
            {
                foreach (var user in activeUsers)
                {
                    if (targetRoles.Contains(user.AppRole) && seen.Add(user.Id))
                    {
                        resolved.Add(user);
                    }
                }
            }
        }

        if (resolved.Count == 0)
        {
            foreach (var user in activeUsers)
            {
                if ((string.Equals(user.AppRole, "Admin", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(user.AppRole, "Lead", StringComparison.OrdinalIgnoreCase)) &&
                    seen.Add(user.Id))
                {
                    resolved.Add(user);
                }
            }
        }

        return resolved;
    }

    private static string? ReadString(JsonElement root, string name)
    {
        if (TryGetPropertyCaseInsensitive(root, name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    private static HashSet<string>? ReadStringSet(JsonElement root, string name)
    {
        if (!TryGetPropertyCaseInsensitive(root, name, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in prop.EnumerateArray())
        {
            var val = item.GetString()?.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(val))
            {
                set.Add(val);
            }
        }

        return set.Count > 0 ? set : null;
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement root, string name, out JsonElement value)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in root.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
