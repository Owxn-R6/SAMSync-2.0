using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Connectors.Secrets;

public sealed class EncryptedPostgresConnectorSecretStore(
    PlatformDbContext db,
    IConfiguration configuration) : IConnectorSecretStore
{
    public const int NonceSizeBytes = 12;
    public const int TagSizeBytes = 16;
    public const int KeySizeBytes = 32;
    public const string EncryptionAlgorithm = "AES-256-GCM";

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

        var keyBytes = ParseEncryptionKey(configuration["CONNECTOR_ENCRYPTION_KEY"]);
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var aad = BuildAad(connectionId);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(credentials, JsonOptions);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSizeBytes];

        try
        {
            using var aes = new AesGcm(keyBytes, TagSizeBytes);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
            CryptographicOperations.ZeroMemory(plaintext);
        }

        var now = DateTimeOffset.UtcNow;
        var existing = await db.ConnectionSecrets
            .FirstOrDefaultAsync(s => s.ConnectionId == connectionId, ct);

        if (existing is null)
        {
            db.ConnectionSecrets.Add(new PlatformConnectionSecret
            {
                ConnectionId = connectionId,
                Ciphertext = ciphertext,
                Nonce = nonce,
                AuthTag = tag,
                EncryptionAlg = EncryptionAlgorithm,
                KeyVersion = 1,
                UpdatedByUserId = actorUserId,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        else
        {
            existing.Ciphertext = ciphertext;
            existing.Nonce = nonce;
            existing.AuthTag = tag;
            existing.EncryptionAlg = EncryptionAlgorithm;
            existing.KeyVersion += 1;
            existing.UpdatedByUserId = actorUserId;
            existing.UpdatedAt = now;
        }

        var metadata = ConnectorSecretMetadataBuilder.Build(credentials, now);
        var connection = await db.PlatformConnections
            .FirstOrDefaultAsync(c => c.Id == connectionId, ct);

        if (connection is not null)
        {
            connection.HasCredentials = metadata.HasCredentials;
            connection.ClientIdDisplay = metadata.ClientIdDisplay;
            connection.SecretHint = metadata.SecretHint;
            connection.UpdatedAt = now;
            if (actorUserId.HasValue)
            {
                connection.UpdatedByUserId = actorUserId;
            }
        }

        await db.SaveChangesAsync(ct);
        return metadata;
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

        var secretRow = await db.ConnectionSecrets
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.ConnectionId == connectionId, ct);

        if (secretRow is null)
        {
            return null;
        }

        if (secretRow.Nonce.Length != NonceSizeBytes)
        {
            throw new CryptographicException($"Invalid nonce length {secretRow.Nonce.Length}; expected {NonceSizeBytes} bytes.");
        }

        if (secretRow.AuthTag.Length != TagSizeBytes)
        {
            throw new CryptographicException($"Invalid auth tag length {secretRow.AuthTag.Length}; expected {TagSizeBytes} bytes.");
        }

        var keyBytes = ParseEncryptionKey(configuration["CONNECTOR_ENCRYPTION_KEY"]);
        var aad = BuildAad(connectionId);
        var plaintext = new byte[secretRow.Ciphertext.Length];

        try
        {
            using var aes = new AesGcm(keyBytes, TagSizeBytes);
            aes.Decrypt(secretRow.Nonce, secretRow.Ciphertext, secretRow.AuthTag, plaintext, aad);
            return JsonSerializer.Deserialize<ConnectorCredentials>(plaintext, JsonOptions);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
            CryptographicOperations.ZeroMemory(plaintext);
        }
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

        var conn = await db.PlatformConnections
            .AsNoTracking()
            .Where(c => c.Id == connectionId)
            .Select(c => new { c.HasCredentials, c.ClientIdDisplay, c.SecretHint, c.UpdatedAt })
            .FirstOrDefaultAsync(ct);

        var secretUpdatedAt = await db.ConnectionSecrets
            .AsNoTracking()
            .Where(s => s.ConnectionId == connectionId)
            .Select(s => (DateTimeOffset?)s.UpdatedAt)
            .FirstOrDefaultAsync(ct);

        if (conn is not null)
        {
            return new ConnectorSecretMetadata(
                HasCredentials: conn.HasCredentials || secretUpdatedAt.HasValue,
                ClientIdDisplay: conn.ClientIdDisplay,
                SecretHint: conn.SecretHint,
                UpdatedAt: secretUpdatedAt ?? (conn.HasCredentials ? conn.UpdatedAt : null));
        }

        return secretUpdatedAt.HasValue
            ? new ConnectorSecretMetadata(true, null, "••••••", secretUpdatedAt)
            : new ConnectorSecretMetadata(false, null, null, null);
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

        var secretRow = await db.ConnectionSecrets
            .FirstOrDefaultAsync(s => s.ConnectionId == connectionId, ct);

        if (secretRow is not null)
        {
            db.ConnectionSecrets.Remove(secretRow);
        }

        var connection = await db.PlatformConnections
            .FirstOrDefaultAsync(c => c.Id == connectionId, ct);

        if (connection is not null)
        {
            connection.HasCredentials = false;
            connection.ClientIdDisplay = null;
            connection.SecretHint = null;
            connection.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
    }

    public static byte[] BuildAad(Guid connectionId)
        => Encoding.UTF8.GetBytes($"platform_connection:{connectionId:D}");

    public static byte[] ParseEncryptionKey(string? rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            throw new InvalidOperationException(
                "CONNECTOR_ENCRYPTION_KEY is not configured. Expected a 32-byte Base64 or 64-character hex string.");
        }

        var trimmed = rawKey.Trim();
        byte[] keyBytes;

        if (trimmed.Length == 64 && IsHexString(trimmed))
        {
            keyBytes = Convert.FromHexString(trimmed);
        }
        else
        {
            try
            {
                keyBytes = Convert.FromBase64String(trimmed);
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException(
                    "CONNECTOR_ENCRYPTION_KEY is not valid Base64 or 64-character hex.", ex);
            }
        }

        if (keyBytes.Length != KeySizeBytes)
        {
            CryptographicOperations.ZeroMemory(keyBytes);
            throw new InvalidOperationException(
                $"CONNECTOR_ENCRYPTION_KEY must decode to {KeySizeBytes} bytes (256 bits), but decoded to {keyBytes.Length} bytes.");
        }

        return keyBytes;
    }

    private static bool IsHexString(string value)
    {
        foreach (var ch in value)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }
}
