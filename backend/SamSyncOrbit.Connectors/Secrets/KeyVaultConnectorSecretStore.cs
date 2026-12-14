using System.Text.Json;
using System.Text.RegularExpressions;
using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;

namespace SamSyncOrbit.Connectors.Secrets;

public sealed record KeyVaultSecretValue(string Value, DateTimeOffset? UpdatedOn);

public interface IKeyVaultSecretClient
{
    Task SetSecretAsync(string secretName, string value, CancellationToken ct = default);
    Task<KeyVaultSecretValue?> GetSecretAsync(string secretName, CancellationToken ct = default);
    Task DeleteSecretAsync(string secretName, CancellationToken ct = default);
}

public sealed class AzureKeyVaultSecretClient : IKeyVaultSecretClient
{
    private readonly SecretClient _secretClient;

    public AzureKeyVaultSecretClient(string keyVaultUrl)
    {
        if (string.IsNullOrWhiteSpace(keyVaultUrl))
        {
            throw new ArgumentException("KEY_VAULT_URL must not be empty.", nameof(keyVaultUrl));
        }

        _secretClient = new SecretClient(new Uri(keyVaultUrl.Trim(), UriKind.Absolute), new DefaultAzureCredential());
    }

    public AzureKeyVaultSecretClient(SecretClient secretClient)
    {
        _secretClient = secretClient ?? throw new ArgumentNullException(nameof(secretClient));
    }

    public async Task SetSecretAsync(string secretName, string value, CancellationToken ct = default)
    {
        await _secretClient.SetSecretAsync(new KeyVaultSecret(secretName, value), ct);
    }

    public async Task<KeyVaultSecretValue?> GetSecretAsync(string secretName, CancellationToken ct = default)
    {
        try
        {
            var response = await _secretClient.GetSecretAsync(secretName, cancellationToken: ct);
            return new KeyVaultSecretValue(response.Value.Value, response.Value.Properties.UpdatedOn);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteSecretAsync(string secretName, CancellationToken ct = default)
    {
        try
        {
            await _secretClient.StartDeleteSecretAsync(secretName, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Already deleted or absent.
        }
    }
}

public sealed partial class KeyVaultConnectorSecretStore(IKeyVaultSecretClient client) : IConnectorSecretStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ConnectorSecretMetadata> SaveAsync(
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

        var secretName = ResolveSecretName(connectionId, keyVaultSecretRef);
        var json = JsonSerializer.Serialize(credentials, JsonOptions);
        await client.SetSecretAsync(secretName, json, ct);

        return ConnectorSecretMetadataBuilder.Build(credentials, DateTimeOffset.UtcNow);
    }

    public async Task<ConnectorCredentials?> GetAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default)
    {
        if (connectionId == Guid.Empty)
        {
            return null;
        }

        var secretName = ResolveSecretName(connectionId, keyVaultSecretRef);
        var secret = await client.GetSecretAsync(secretName, ct);
        if (secret is null || string.IsNullOrWhiteSpace(secret.Value))
        {
            return null;
        }

        return JsonSerializer.Deserialize<ConnectorCredentials>(secret.Value, JsonOptions);
    }

    public async Task<ConnectorSecretMetadata> GetMetadataAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default)
    {
        if (connectionId == Guid.Empty)
        {
            return new ConnectorSecretMetadata(false, null, null, null);
        }

        var secretName = ResolveSecretName(connectionId, keyVaultSecretRef);
        var secret = await client.GetSecretAsync(secretName, ct);
        if (secret is null || string.IsNullOrWhiteSpace(secret.Value))
        {
            return new ConnectorSecretMetadata(false, null, null, null);
        }

        var credentials = JsonSerializer.Deserialize<ConnectorCredentials>(secret.Value, JsonOptions);
        return credentials is null
            ? new ConnectorSecretMetadata(false, null, null, null)
            : ConnectorSecretMetadataBuilder.Build(credentials, secret.UpdatedOn);
    }

    public async Task DeleteAsync(
        Guid connectionId,
        string? keyVaultSecretRef,
        CancellationToken ct = default)
    {
        if (connectionId == Guid.Empty)
        {
            return;
        }

        var secretName = ResolveSecretName(connectionId, keyVaultSecretRef);
        await client.DeleteSecretAsync(secretName, ct);
    }

    public static string ResolveSecretName(Guid connectionId, string? keyVaultSecretRef)
    {
        if (!string.IsNullOrWhiteSpace(keyVaultSecretRef))
        {
            var trimmed = keyVaultSecretRef.Trim();
            if (ValidKeyVaultSecretNameRegex().IsMatch(trimmed))
            {
                return trimmed;
            }
        }

        return $"conn-{connectionId:N}";
    }

    public static bool IsValidSecretName(string? secretName)
        => !string.IsNullOrWhiteSpace(secretName) && ValidKeyVaultSecretNameRegex().IsMatch(secretName.Trim());

    [GeneratedRegex(@"^[0-9a-zA-Z-]{1,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidKeyVaultSecretNameRegex();
}
