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
        var evt = new PlatformOutboxEvent
        {
            Id = Guid.NewGuid(),
            SourceApp = sourceApp,
            EventType = eventType,
            CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("N") : correlationId,
            PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
            Status = "Pending",
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.OutboxEvents.Add(evt);
        await db.SaveChangesAsync(ct);
    }
}
