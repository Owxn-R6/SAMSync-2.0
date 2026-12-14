namespace SamSyncOrbit.Connectors.Secrets;

public interface IConnectorSecretStore
{
    Task<ConnectorSecretMetadata> SaveAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        ConnectorCredentials credentials,
        Guid? actorUserId,
        CancellationToken ct = default);

    Task<ConnectorCredentials?> GetAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default);

    Task<ConnectorSecretMetadata> GetMetadataAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default);

    Task DeleteAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default);
}
