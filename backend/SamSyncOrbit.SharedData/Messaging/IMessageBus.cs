using System.Text.Json;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData.Messaging;

public interface IMessageBus
{
    Task PublishAsync(
        string sourceApp,
        string eventType,
        object payload,
        string? correlationId = null,
        CancellationToken ct = default);
}

/// <summary>
/// $0 Dev message bus writing events to platform.outbox_events.
/// Can be swapped to Azure.Messaging.ServiceBus in Enterprise with zero caller changes.
/// </summary>
public sealed class PostgresOutboxMessageBus(PlatformDbContext db) : IMessageBus
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task PublishAsync(
        string sourceApp,
        string eventType,
        object payload,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        db.OutboxEvents.Add(NewEvent(sourceApp, eventType, payload, correlationId));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// An event for the caller to add to its own unit of work, so it is saved in the same transaction as the change it is
    /// about (issue #28). Nothing reaches anyone until that transaction commits and the notification engine picks it up.
    /// </summary>
    public static PlatformOutboxEvent NewEvent(string sourceApp, string eventType, object payload, string? correlationId = null) => new()
    {
        Id = Guid.NewGuid(),
        SourceApp = sourceApp,
        EventType = eventType,
        CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("N") : correlationId,
        PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
        Status = "Pending",
        CreatedAt = DateTimeOffset.UtcNow
    };
}
