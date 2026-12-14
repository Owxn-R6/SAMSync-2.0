using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class SecretStoreTests
{
    private static PlatformDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"connectors-secrets-{Guid.NewGuid():N}")
            .Options;
        return new PlatformDbContext(options);
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Fact]
    public async Task EncryptedPostgresStore_EncryptsWithRandom12ByteNonce_AndRoundtripsBase64AndHexKeys()
    {
        var rawKey = RandomNumberGenerator.GetBytes(32);
        var base64Key = Convert.ToBase64String(rawKey);
        var hexKey = Convert.ToHexString(rawKey);

        await using var db = CreateInMemoryDb();
        var connId = Guid.NewGuid();
        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = connId,
            PlatformType = "ServiceNow",
            ConnectionName = "Prod Snow",
            BaseUrl = "https://example.service-now.com",
            AuthMode = "OAuthClientCredentials",
        });
        await db.SaveChangesAsync();

        var storeBase64 = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new()
        {
            ["CONNECTOR_ENCRYPTION_KEY"] = base64Key
        }));

        var creds = new ConnectorCredentials(
            ClientId: "svc-client-01",
            ClientSecret: "super-secret-value-9876",
            TokenUrl: "https://example.service-now.com/oauth_token.do");

        var meta1 = await storeBase64.SaveAsync(connId, null, creds, Guid.NewGuid());
        Assert.True(meta1.HasCredentials);
        Assert.Equal("svc-client-01", meta1.ClientIdDisplay);
        Assert.Equal("••••9876", meta1.SecretHint);

        var row1 = await db.ConnectionSecrets.AsNoTracking().SingleAsync(s => s.ConnectionId == connId);
        Assert.Equal(12, row1.Nonce.Length);
        Assert.Equal(16, row1.AuthTag.Length);
        Assert.Equal("AES-256-GCM", row1.EncryptionAlg);
        var nonce1 = row1.Nonce.ToArray();
        var cipher1 = row1.Ciphertext.ToArray();

        // Update with hex key; nonce and ciphertext must differ
        var storeHex = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new()
        {
            ["CONNECTOR_ENCRYPTION_KEY"] = hexKey
        }));

        await storeHex.SaveAsync(connId, null, creds, null);
        var row2 = await db.ConnectionSecrets.AsNoTracking().SingleAsync(s => s.ConnectionId == connId);
        Assert.Equal(12, row2.Nonce.Length);
        Assert.NotEqual(nonce1, row2.Nonce);
        Assert.NotEqual(cipher1, row2.Ciphertext);

        var decrypted = await storeHex.GetAsync(connId, null);
        Assert.NotNull(decrypted);
        Assert.Equal("svc-client-01", decrypted!.ClientId);
        Assert.Equal("super-secret-value-9876", decrypted.ClientSecret);

        // Write-only metadata check on platform_connections
        var conn = await db.PlatformConnections.AsNoTracking().SingleAsync(c => c.Id == connId);
        Assert.True(conn.HasCredentials);
        Assert.Equal("svc-client-01", conn.ClientIdDisplay);
        Assert.Equal("••••9876", conn.SecretHint);

        var metaRead = await storeHex.GetMetadataAsync(connId, null);
        Assert.True(metaRead.HasCredentials);
        Assert.Equal("••••9876", metaRead.SecretHint);

        await storeHex.DeleteAsync(connId, null);
        Assert.Null(await storeHex.GetAsync(connId, null));
        var connAfterDelete = await db.PlatformConnections.AsNoTracking().SingleAsync(c => c.Id == connId);
        Assert.False(connAfterDelete.HasCredentials);
        Assert.Null(connAfterDelete.ClientIdDisplay);
        Assert.Null(connAfterDelete.SecretHint);
    }

    [Fact]
    public async Task EncryptedPostgresStore_RejectsTransplantedCiphertextAcrossConnectionIds()
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var db = CreateInMemoryDb();
        var store = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new()
        {
            ["CONNECTOR_ENCRYPTION_KEY"] = key
        }));

        var connA = Guid.NewGuid();
        var connB = Guid.NewGuid();
        await store.SaveAsync(connA, null, new ConnectorCredentials(ClientSecret: "secret-A-1234"), null);

        var rowA = await db.ConnectionSecrets.AsNoTracking().SingleAsync(s => s.ConnectionId == connA);
        db.ConnectionSecrets.Add(new PlatformConnectionSecret
        {
            ConnectionId = connB,
            Ciphertext = rowA.Ciphertext.ToArray(),
            Nonce = rowA.Nonce.ToArray(),
            AuthTag = rowA.AuthTag.ToArray(),
            EncryptionAlg = rowA.EncryptionAlg,
            KeyVersion = 1,
        });
        await db.SaveChangesAsync();

        await Assert.ThrowsAnyAsync<CryptographicException>(() => store.GetAsync(connB, null));
    }

    [Fact]
    public async Task EncryptedPostgresStore_DetectsTamperedCiphertextAndMissingKey()
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var db = CreateInMemoryDb();
        var store = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new()
        {
            ["CONNECTOR_ENCRYPTION_KEY"] = key
        }));

        var connId = Guid.NewGuid();
        await store.SaveAsync(connId, null, new ConnectorCredentials(ApiKey: "my-secret-api-key"), null);

        var row = await db.ConnectionSecrets.SingleAsync(s => s.ConnectionId == connId);
        var tampered = row.Ciphertext.ToArray();
        tampered[0] ^= 0xFF;
        row.Ciphertext = tampered;
        await db.SaveChangesAsync();

        await Assert.ThrowsAnyAsync<CryptographicException>(() => store.GetAsync(connId, null));

        var missingKeyStore = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            missingKeyStore.SaveAsync(Guid.NewGuid(), null, new ConnectorCredentials(ApiKey: "abc123"), null));

        var badKeyStore = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new()
        {
            ["CONNECTOR_ENCRYPTION_KEY"] = "not-a-valid-32-byte-key"
        }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            badKeyStore.SaveAsync(Guid.NewGuid(), null, new ConnectorCredentials(ApiKey: "abc123"), null));
    }

    [Fact]
    public async Task KeyVaultStore_ValidatesSecretNameAndFallsBackDeterministically()
    {
        var mockClient = new MockKeyVaultSecretClient();
        var store = new KeyVaultConnectorSecretStore(mockClient);
        var connId = Guid.Parse("11111111-2222-3333-4444-555555555555");

        // Valid secret ref is preserved
        await store.SaveAsync(connId, "servicenow-prod-01", new ConnectorCredentials(ClientId: "cid", ClientSecret: "sec-123456"), null);
        Assert.True(mockClient.Secrets.ContainsKey("servicenow-prod-01"));

        // Invalid secret refs fall back deterministically to conn-{N}
        await store.SaveAsync(connId, "invalid_name with spaces!", new ConnectorCredentials(ClientId: "cid2", ClientSecret: "sec-654321"), null);
        var expectedFallback = $"conn-{connId:N}";
        Assert.True(mockClient.Secrets.ContainsKey(expectedFallback));

        var fetched = await store.GetAsync(connId, "https://bad/ref");
        Assert.NotNull(fetched);
        Assert.Equal("cid2", fetched!.ClientId);
        Assert.Equal("sec-654321", fetched.ClientSecret);

        var meta = await store.GetMetadataAsync(connId, "invalid_ref");
        Assert.True(meta.HasCredentials);
        Assert.Equal("cid2", meta.ClientIdDisplay);
        Assert.Equal("••••4321", meta.SecretHint);

        await store.DeleteAsync(connId, "invalid_ref");
        Assert.Null(await store.GetAsync(connId, "invalid_ref"));
    }

    [Fact]
    public void SecretScrubber_RemovesBearerBasicApiKeyAndQuerySecrets()
    {
        var raw = "GET https://user:myPass99@api.example.com/v1?api_key=abc12345&token=tok999 failed with Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig and Basic dXNlcjpwYXNz and X-API-Key: superkey123";
        var scrubbed = SecretScrubber.Scrub(raw, "superkey123", "myPass99");

        Assert.DoesNotContain("myPass99", scrubbed);
        Assert.DoesNotContain("abc12345", scrubbed);
        Assert.DoesNotContain("tok999", scrubbed);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", scrubbed);
        Assert.DoesNotContain("dXNlcjpwYXNz", scrubbed);
        Assert.DoesNotContain("superkey123", scrubbed);
        Assert.Contains("[REDACTED]", scrubbed);
    }

    [Fact]
    public void SecretScrubber_MasksJsonQuotedAndUnquotedKeyValueSecrets()
    {
        var raw = """{"client_secret":"my-leaked-secret-123","api_key": "my-leaked-key-456","access_token":"tok-789","note":"client_secret=plain-sec-01 api_key: plain-key-02"}""";
        var scrubbed = SecretScrubber.Scrub(raw);

        Assert.DoesNotContain("my-leaked-secret-123", scrubbed);
        Assert.DoesNotContain("my-leaked-key-456", scrubbed);
        Assert.DoesNotContain("tok-789", scrubbed);
        Assert.DoesNotContain("plain-sec-01", scrubbed);
        Assert.DoesNotContain("plain-key-02", scrubbed);
        Assert.Contains("[REDACTED]", scrubbed);
    }

    [Fact]
    public void AddConnectorPlatform_SelectsSecretStoreByDeterministicPrecedence()
    {
        // 1. KEY_VAULT_URL wins over Postgres
        var spKv = new ServiceCollection()
            .AddConnectorPlatform(BuildConfig(new()
            {
                ["KEY_VAULT_URL"] = "https://kv-test.vault.azure.net/",
                ["ConnectionStrings:Default"] = "Host=localhost;Database=samsync"
            }))
            .BuildServiceProvider();
        using (var scope = spKv.CreateScope())
        {
            Assert.IsType<KeyVaultConnectorSecretStore>(scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>());
        }

        // 2. Postgres wins when KEY_VAULT_URL is absent
        var spPg = new ServiceCollection()
            .AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase("di-pg-check"))
            .AddConnectorPlatform(BuildConfig(new()
            {
                ["ConnectionStrings:Default"] = "Host=localhost;Database=samsync"
            }))
            .BuildServiceProvider();
        using (var scope = spPg.CreateScope())
        {
            Assert.IsType<EncryptedPostgresConnectorSecretStore>(scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>());
        }

        // 3. InMemory fallback when neither is set
        var spMem = new ServiceCollection()
            .AddConnectorPlatform(BuildConfig(new()))
            .BuildServiceProvider();
        using (var scope = spMem.CreateScope())
        {
            Assert.IsType<InMemoryConnectorSecretStore>(scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>());
        }
    }

    private sealed class MockKeyVaultSecretClient : IKeyVaultSecretClient
    {
        public Dictionary<string, KeyVaultSecretValue> Secrets { get; } = new(StringComparer.Ordinal);

        public Task SetSecretAsync(string secretName, string value, CancellationToken ct = default)
        {
            Secrets[secretName] = new KeyVaultSecretValue(value, DateTimeOffset.UtcNow);
            return Task.CompletedTask;
        }

        public Task<KeyVaultSecretValue?> GetSecretAsync(string secretName, CancellationToken ct = default)
            => Task.FromResult(Secrets.TryGetValue(secretName, out var val) ? val : null);

        public Task DeleteSecretAsync(string secretName, CancellationToken ct = default)
        {
            Secrets.Remove(secretName);
            return Task.CompletedTask;
        }
    }
}
