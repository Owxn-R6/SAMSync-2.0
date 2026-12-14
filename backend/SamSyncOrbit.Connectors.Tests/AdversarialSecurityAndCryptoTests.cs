using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class AdversarialSecurityAndCryptoTests
{
    private static OutboundUrlValidator CreateValidator(
        Dictionary<string, IPAddress[]> dnsMap,
        string? allowedPrivateHosts = null)
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CONNECTOR_ALLOWED_PRIVATE_HOSTS"] = allowedPrivateHosts
            })
            .Build();
        return new OutboundUrlValidator(new StubDnsResolver(dnsMap), cfg);
    }

    private static PlatformDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"adv-connectors-{Guid.NewGuid():N}")
            .Options;
        return new PlatformDbContext(options);
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> values)
        => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Theory]
    [InlineData("https://[::ffff:169.254.169.254]/latest/meta-data")]
    [InlineData("https://[::ffff:a9fe:a9fe]/latest/meta-data")]
    [InlineData("https://[::ffff:127.0.0.1]/api")]
    [InlineData("https://[::ffff:7f00:1]/api")]
    [InlineData("https://[::ffff:0.0.0.0]/api")]
    [InlineData("https://2130706433/api")]
    [InlineData("https://0x7f000001/api")]
    [InlineData("https://0177.0.0.1/api")]
    [InlineData("https://169.254.169.254./latest/meta-data")]
    [InlineData("https://user:pass@api.example.com/v1")]
    [InlineData("https://onlytoken@api.example.com/v1")]
    [InlineData("https://[::1]/api")]
    [InlineData("https://[fe80::1]/api")]
    [InlineData("https://localhost./api")]
    public async Task OutboundUrlValidator_BlocksIpv4MappedIpv6_EncodedIps_AndUserInfo(string url)
    {
        var validator = CreateValidator(new()
        {
            ["api.example.com"] = [IPAddress.Parse("93.184.216.34")]
        });

        await Assert.ThrowsAsync<ConnectorSsrfException>(() => validator.ValidateAsync(url));
    }

    [Theory]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://[::ffff:169.254.169.254]/latest/meta-data")]
    [InlineData("https://[::ffff:a9fe:a9fe]/latest/meta-data")]
    [InlineData("https://127.0.0.1/api")]
    [InlineData("https://[::ffff:127.0.0.1]/api")]
    [InlineData("https://[::1]/api")]
    [InlineData("https://localhost/api")]
    [InlineData("https://metadata.google.internal/computeMetadata/v1")]
    [InlineData("https://imds-alias.example.com/latest")]
    [InlineData("https://loopback-alias.example.com/api")]
    public async Task OutboundUrlValidator_BlocksImdsAndLoopback_EvenWhenExplicitlyInAllowlist(string url)
    {
        var validator = CreateValidator(
            new()
            {
                ["imds-alias.example.com"] = [IPAddress.Parse("::ffff:169.254.169.254")],
                ["loopback-alias.example.com"] = [IPAddress.Parse("::ffff:127.0.0.1")],
                ["localhost"] = [IPAddress.Parse("127.0.0.1")]
            },
            allowedPrivateHosts: "169.254.169.254,127.0.0.1,::ffff:169.254.169.254,::ffff:127.0.0.1,169.254.0.0/16,127.0.0.0/8,localhost,metadata.google.internal,imds-alias.example.com,loopback-alias.example.com");

        await Assert.ThrowsAsync<ConnectorSsrfException>(() => validator.ValidateAsync(url));
    }

    [Fact]
    public async Task OutboundUrlValidator_BlocksMixedDnsResult_WhenAnyAddressIsUnsafe()
    {
        var validator = CreateValidator(new()
        {
            ["dual-homed.example.com"] =
            [
                IPAddress.Parse("93.184.216.34"),
                IPAddress.Parse("::ffff:169.254.169.254")
            ]
        });

        await Assert.ThrowsAsync<ConnectorSsrfException>(() => validator.ValidateAsync("https://dual-homed.example.com/v1"));
    }

    [Theory]
    [InlineData("https://[::ffff:169.254.169.254]/oauth/token")]
    [InlineData("https://[::ffff:127.0.0.1]/oauth/token")]
    [InlineData("https://user:pass@auth.example.com/oauth/token")]
    [InlineData("http://auth.example.com/oauth/token")]
    public async Task Adapters_BlockSsrfOnTokenUrl_AcrossAllOAuthAdapters(string badTokenUrl)
    {
        var validator = CreateValidator(
            new()
            {
                ["api.example.com"] = [IPAddress.Parse("93.184.216.34")],
                ["auth.example.com"] = [IPAddress.Parse("93.184.216.34")]
            },
            allowedPrivateHosts: "169.254.169.254,127.0.0.1");

        var handler = new CountingHttpHandler(_ => JsonResponse(new { access_token = "tok" }));
        var factory = new MockConnectorHttpClientFactory(handler);

        var creds = new ConnectorCredentials(ClientId: "cid", ClientSecret: "csec", TokenUrl: badTokenUrl);
        IConnectorAdapter[] adapters =
        [
            new ServiceNowConnectorAdapter(validator, factory),
            new SnowAtlasConnectorAdapter(validator, factory),
            new AternityConnectorAdapter(validator, factory),
            new GenericRestOAuth2ConnectorAdapter(validator, factory, "CustomRest"),
            new GenericRestOAuth2ConnectorAdapter(validator, factory, "FlexeraOne")
        ];

        foreach (var adapter in adapters)
        {
            var ctx = new ConnectorConnectionContext(
                Guid.NewGuid(), adapter.PlatformType, "https://api.example.com", "OAuthClientCredentials", null, creds);
            var testRes = await adapter.TestConnectionAsync(ctx);
            Assert.False(testRes.Succeeded);
            Assert.True(testRes.BlockedBySsrf);

            var pollRes = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("records"));
            Assert.False(pollRes.Succeeded);
            Assert.True(pollRes.BlockedBySsrf);
        }

        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData("https://[::ffff:169.254.169.254]/steal")]
    [InlineData("https://[::ffff:127.0.0.1]/steal")]
    [InlineData("https://user:pass@api.example.com/page2")]
    [InlineData("http://api.example.com/page2")]
    public async Task Adapters_BlockSsrfOnPaginationNextLink_AcrossAllPaginatedAdapters(string badNextLink)
    {
        var validator = CreateValidator(
            new()
            {
                ["api.example.com"] = [IPAddress.Parse("93.184.216.34")]
            },
            allowedPrivateHosts: "169.254.169.254,127.0.0.1");

        // SnowSLM
        var slmHandler = new CountingHttpHandler(_ => JsonResponse(new
        {
            items = new[] { new { customerId = "c1", customerName = "Contoso" } },
            nextLink = badNextLink
        }));
        var slm = new SnowSlmConnectorAdapter(validator, new MockConnectorHttpClientFactory(slmHandler));
        var slmRes = await slm.PollDatasetAsync(
            new ConnectorConnectionContext(Guid.NewGuid(), "SnowSLM", "https://api.example.com", "BearerToken", null, new ConnectorCredentials(BearerToken: "t")),
            new ConnectorPollRequest("customers"));
        Assert.False(slmRes.Succeeded);
        Assert.True(slmRes.BlockedBySsrf);
        Assert.Equal(1, slmHandler.CallCount);

        // Aternity
        var aternityHandler = new CountingHttpHandler(_ => JsonResponse(new Dictionary<string, object?>
        {
            ["value"] = new[] { new { accountCode = "ACC1", totalDevices = 10 } },
            ["@odata.nextLink"] = badNextLink
        }));
        var aternity = new AternityConnectorAdapter(validator, new MockConnectorHttpClientFactory(aternityHandler));
        var aternityRes = await aternity.PollDatasetAsync(
            new ConnectorConnectionContext(Guid.NewGuid(), "Aternity", "https://api.example.com", "BearerToken", null, new ConnectorCredentials(BearerToken: "t")),
            new ConnectorPollRequest("device_health"));
        Assert.False(aternityRes.Succeeded);
        Assert.True(aternityRes.BlockedBySsrf);
        Assert.Equal(1, aternityHandler.CallCount);

        // GenericRestOAuth2 (CustomRest & FlexeraOne)
        foreach (var platform in new[] { "CustomRest", "FlexeraOne" })
        {
            var restHandler = new CountingHttpHandler(_ => JsonResponse(new
            {
                items = new[] { new { id = "r1" } },
                nextLink = badNextLink
            }));
            var rest = new GenericRestOAuth2ConnectorAdapter(validator, new MockConnectorHttpClientFactory(restHandler), platform);
            var restRes = await rest.PollDatasetAsync(
                new ConnectorConnectionContext(Guid.NewGuid(), platform, "https://api.example.com", "BearerToken", null, new ConnectorCredentials(BearerToken: "t")),
                new ConnectorPollRequest(platform == "FlexeraOne" ? "inventory_summary" : "records"));
            Assert.False(restRes.Succeeded);
            Assert.True(restRes.BlockedBySsrf);
            Assert.Equal(1, restHandler.CallCount);
        }
    }

    [Fact]
    public async Task EncryptedPostgresStore_RejectsTamperedAuthTag_TamperedNonce_WrongKey_AndInvalidTagOrNonceLengths()
    {
        var key1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var key2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await using var db = CreateInMemoryDb();

        var store1 = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new() { ["CONNECTOR_ENCRYPTION_KEY"] = key1 }));
        var store2 = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new() { ["CONNECTOR_ENCRYPTION_KEY"] = key2 }));

        // 1. Tampered AuthTag
        var idTag = Guid.NewGuid();
        await store1.SaveAsync(idTag, null, new ConnectorCredentials(ClientSecret: "tag-secret-1234"), null);
        var rowTag = await db.ConnectionSecrets.SingleAsync(s => s.ConnectionId == idTag);
        var badTag = rowTag.AuthTag.ToArray();
        badTag[0] ^= 0x01;
        rowTag.AuthTag = badTag;
        await db.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => store1.GetAsync(idTag, null));

        // 2. Tampered Nonce
        var idNonce = Guid.NewGuid();
        await store1.SaveAsync(idNonce, null, new ConnectorCredentials(ClientSecret: "nonce-secret-1234"), null);
        var rowNonce = await db.ConnectionSecrets.SingleAsync(s => s.ConnectionId == idNonce);
        var badNonce = rowNonce.Nonce.ToArray();
        badNonce[0] ^= 0x80;
        rowNonce.Nonce = badNonce;
        await db.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => store1.GetAsync(idNonce, null));

        // 3. Invalid AuthTag length (15 bytes) and Invalid Nonce length (11 bytes)
        var idBadLen = Guid.NewGuid();
        await store1.SaveAsync(idBadLen, null, new ConnectorCredentials(ClientSecret: "len-secret-1234"), null);
        var rowBadLen = await db.ConnectionSecrets.SingleAsync(s => s.ConnectionId == idBadLen);
        rowBadLen.AuthTag = new byte[15];
        await db.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => store1.GetAsync(idBadLen, null));

        rowBadLen.AuthTag = new byte[16];
        rowBadLen.Nonce = new byte[11];
        await db.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => store1.GetAsync(idBadLen, null));

        // 4. Wrong 32-byte key on GetAsync
        var idWrongKey = Guid.NewGuid();
        await store1.SaveAsync(idWrongKey, null, new ConnectorCredentials(ClientSecret: "wrong-key-secret"), null);
        await Assert.ThrowsAnyAsync<CryptographicException>(() => store2.GetAsync(idWrongKey, null));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(64)]
    public async Task EncryptedPostgresStore_RejectsInvalidBase64KeyLengths_OnSaveAndDecrypt(int byteLen)
    {
        var validKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var badLenKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(byteLen));

        await using var db = CreateInMemoryDb();
        var validStore = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new() { ["CONNECTOR_ENCRYPTION_KEY"] = validKey }));
        var badStore = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new() { ["CONNECTOR_ENCRYPTION_KEY"] = badLenKey }));

        var connId = Guid.NewGuid();
        await validStore.SaveAsync(connId, null, new ConnectorCredentials(ApiKey: "valid-secret-value"), null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            badStore.SaveAsync(Guid.NewGuid(), null, new ConnectorCredentials(ApiKey: "abc123"), null));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            badStore.GetAsync(connId, null));
    }

    [Theory]
    [InlineData("00112233445566778899aabbccddeeff")] // 32 hex chars (16 bytes)
    [InlineData("00112233445566778899aabbccddeeff00112233445566778899aabbccddee")] // 62 hex chars (31 bytes)
    [InlineData("00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff00")] // 66 hex chars (33 bytes)
    public async Task EncryptedPostgresStore_RejectsInvalidHexKeyLengths(string badHex)
    {
        await using var db = CreateInMemoryDb();
        var badStore = new EncryptedPostgresConnectorSecretStore(db, BuildConfig(new() { ["CONNECTOR_ENCRYPTION_KEY"] = badHex }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            badStore.SaveAsync(Guid.NewGuid(), null, new ConnectorCredentials(ApiKey: "abc123"), null));
    }

    private static HttpResponseMessage JsonResponse(object body)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };

    private sealed class StubDnsResolver(Dictionary<string, IPAddress[]> map) : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(map.TryGetValue(host, out var ips) ? ips : []);
    }

    private sealed class MockConnectorHttpClientFactory(HttpMessageHandler handler) : IConnectorHttpClientFactory
    {
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null)
            => new(handler, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(10) };
    }

    private sealed class CountingHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request));
        }
    }
}
