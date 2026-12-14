using System.Collections.Concurrent;

namespace SamSyncOrbit.Connectors.Secrets;

public sealed class InMemoryConnectorSecretStore : IConnectorSecretStore
{
    private sealed record StoredEntry(ConnectorCredentials Credentials, ConnectorSecretMetadata Metadata);

    private readonly ConcurrentDictionary<Guid, StoredEntry> _entries = new();

    public Task<ConnectorSecretMetadata> SaveAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        ConnectorCredentials credentials,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        if (connectionId == Guid.Empty)
        {
            throw new ArgumentException("ConnectionId must not be empty.", nameof(connectionId));
        }

        ArgumentNullException.ThrowIfNull(credentials);

        var metadata = ConnectorSecretMetadataBuilder.Build(credentials, DateTimeOffset.UtcNow);
        var cloned = CloneCredentials(credentials);
        _entries[connectionId] = new StoredEntry(cloned, metadata);
        return Task.FromResult(metadata);
    }

    public Task<ConnectorCredentials?> GetAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default)
    {
        if (_entries.TryGetValue(connectionId, out var entry))
        {
            return Task.FromResult<ConnectorCredentials?>(CloneCredentials(entry.Credentials));
        }

        return Task.FromResult<ConnectorCredentials?>(null);
    }

    public Task<ConnectorSecretMetadata> GetMetadataAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default)
    {
        if (_entries.TryGetValue(connectionId, out var entry))
        {
            return Task.FromResult(entry.Metadata);
        }

        return Task.FromResult(new ConnectorSecretMetadata(false, null, null, null));
    }

    public Task DeleteAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default)
    {
        _entries.TryRemove(connectionId, out _);
        return Task.CompletedTask;
    }

    private static ConnectorCredentials CloneCredentials(ConnectorCredentials source)
        => source with
        {
            CustomHeaders = source.CustomHeaders is null
                ? null
                : new Dictionary<string, string>(source.CustomHeaders, StringComparer.OrdinalIgnoreCase)
        };
}
