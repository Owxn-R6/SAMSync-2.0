using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Api.Services;

/// <summary>
/// Writes outbox events via PostgresOutboxMessageBus and nudges ca-notify-engine
/// so scale-to-zero Dev containers wake immediately on new events.
/// </summary>
public sealed class NotifyingOutboxMessageBus(
    PlatformDbContext db,
    NotifyEngineClient notifyClient) : IMessageBus
{
    private readonly PostgresOutboxMessageBus _inner = new(db);

    public async Task PublishAsync(
        string sourceApp,
        string eventType,
        object payload,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        await _inner.PublishAsync(sourceApp, eventType, payload, correlationId, ct);
        notifyClient.TriggerOutboxProcessFireAndForget();
    }
}
