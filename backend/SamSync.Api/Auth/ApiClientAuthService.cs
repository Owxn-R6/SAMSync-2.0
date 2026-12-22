using System.Buffers.Text;
using SamSyncOrbit.SharedData.Auth;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Auth;

public sealed class ApiClientAuthService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ApiClientAuthService> logger)
{
    public const string AuthTypeClaim = "auth_type";
    public const string AuthTypeApiClient = "api_client";
    public const string AuthTypeUserSession = "user_session";
    public const string ClientIdClaim = "client_id";
    public const string ScopeClaim = "api_scope";
    public const int AccessTokenLifetimeSeconds = 3600;

    // Only reachable in Development: Program.cs refuses to start anywhere else without AUTH_SIGNING_KEY.
    private static readonly byte[] FallbackDevKeyBytes = RandomNumberGenerator.GetBytes(32);

    /// <summary>Issue #14: wrong secrets allowed per client within <see cref="SecretFailureWindow"/> before it is locked.</summary>
    public const int MaxSecretFailures = 5;
    public static readonly TimeSpan SecretFailureWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan SecretLockoutDuration = TimeSpan.FromMinutes(15);

    private sealed record SecretFailures(int Count, DateTimeOffset FirstAt, DateTimeOffset? LockedUntil);

    // Per replica, in memory: only real client ids are tracked, so it can't be grown by guessing ids.
    // With several replicas an attacker gets MaxSecretFailures per replica; the rate limiter on /api/auth/token caps the rest.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SecretFailures> _secretFailures = new(StringComparer.Ordinal);

    /// <summary>How long a correct secret is remembered, so a working client doesn't pay for the slow check on every call.</summary>
    public static readonly TimeSpan VerifiedSecretLifetime = TimeSpan.FromSeconds(60);

    private sealed record Verified(string SecretHash, DateTimeOffset Until);

    // Only correct secrets are added, so guessing can't grow it. Keyed on a hash, so no secret is held in memory.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Verified> _verified = new(StringComparer.Ordinal);

    private static string VerifiedKey(string clientId, string secret) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{clientId.Trim()}\n{secret.Trim()}")));

    public bool RecentlyVerified(string clientId, string secret) =>
        _verified.TryGetValue(VerifiedKey(clientId, secret), out var v) && v.Until > DateTimeOffset.UtcNow;

    // The caller has already read the client, so revoking, expiry and rotation (a new stored hash) still apply at once.
    private bool VerifySecret(string clientId, string storedHash, string secret, DateTimeOffset now)
    {
        var key = VerifiedKey(clientId, secret);
        if (_verified.TryGetValue(key, out var v) && v.Until > now && v.SecretHash == storedHash)
        {
            return true;
        }

        if (!PasswordHashing.VerifyPassword(storedHash, secret.Trim()))
        {
            return false;
        }

        _verified[key] = new Verified(storedHash, now.Add(VerifiedSecretLifetime));
        return true;
    }

    public bool IsSecretLockedOut(string clientId, DateTimeOffset now) =>
        _secretFailures.TryGetValue(clientId, out var f) && f.LockedUntil is { } until && until > now;

    private void RecordWrongSecret(string clientId, DateTimeOffset now)
    {
        _secretFailures.AddOrUpdate(
            clientId,
            _ => new SecretFailures(1, now, MaxSecretFailures <= 1 ? now.Add(SecretLockoutDuration) : null),
            (_, f) =>
            {
                if ((f.LockedUntil is { } until && until <= now) || now - f.FirstAt > SecretFailureWindow)
                {
                    f = new SecretFailures(0, now, null);
                }

                var count = f.Count + 1;
                return new SecretFailures(count, f.FirstAt, count >= MaxSecretFailures ? now.Add(SecretLockoutDuration) : f.LockedUntil);
            });
    }

    private sealed record ApiAccessTokenPayload(
        Guid Sub,
        string Cid,
        long Iat,
        long Exp,
        string Typ);

    public static string GenerateClientId()
        => "sam_cli_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    public static string GenerateClientSecret()
        => "sam_sec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string GetSecretPrefix(string secret)
        => secret.Length <= 14 ? secret : secret[..14];

    public static bool HasApiCredentials(HttpRequest request)
    {
        if (request.Headers.ContainsKey("X-Client-Id") || request.Headers.ContainsKey("X-Client-Secret"))
        {
            return true;
        }

        var auth = request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(auth))
        {
            return false;
        }

        return auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
               || auth.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase);
    }

    public string IssueAccessToken(SharedApiClient client, out int expiresInSeconds)
    {
        expiresInSeconds = AccessTokenLifetimeSeconds;
        var now = DateTimeOffset.UtcNow;
        var payload = new ApiAccessTokenPayload(
            Sub: client.Id,
            Cid: client.ClientId,
            Iat: now.ToUnixTimeSeconds(),
            Exp: now.AddSeconds(expiresInSeconds).ToUnixTimeSeconds(),
            Typ: "api_client_access");

        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var payloadB64 = Base64Url.EncodeToString(payloadBytes);

        var sigBytes = TokenKeys.Sign(GetSigningKeyBytes(), TokenKeys.ApiToken, payloadB64);
        return $"v1.{payloadB64}.{Base64Url.EncodeToString(sigBytes)}";
    }

    public async Task<SharedApiClient?> ValidateClientSecretAsync(
        string clientId,
        string clientSecret,
        string? remoteIp,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return null;
        }

        var normalizedId = clientId.Trim();
        var now = DateTimeOffset.UtcNow;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetLivePlatformDb();
        if (db is null)
        {
            var store = scope.ServiceProvider.GetService<InMemoryStore>();
            var memClient = store?.ApiClients.FirstOrDefault(c =>
                string.Equals(c.ClientId, normalizedId, StringComparison.Ordinal));
            if (memClient is null || !memClient.IsActive)
            {
                return null;
            }
            if (memClient.ExpiresAt.HasValue && memClient.ExpiresAt.Value <= now)
            {
                return null;
            }
            if (!VerifySecret(normalizedId, memClient.SecretHash, clientSecret, now))
            {
                return null;
            }

            memClient.LastUsedAt = now;
            memClient.LastUsedIp = remoteIp;
            return memClient;
        }

        var entity = await db.ApiClients
            .FirstOrDefaultAsync(c => c.ClientId == normalizedId, ct);
        if (entity is null || !entity.IsActive || (entity.ExpiresAt.HasValue && entity.ExpiresAt.Value <= now))
        {
            // Issue #14: as slow as a real check, so the timing doesn't say which client ids exist
            PasswordHashing.VerifyAgainstNobody(clientSecret);
            return null;
        }

        // Issue #14: after too many wrong secrets the client is refused for a while, without spending a hash on it
        if (IsSecretLockedOut(entity.ClientId, now))
        {
            logger.LogWarning("API client {ClientId} is locked out after repeated wrong secrets.", entity.ClientId);
            return null;
        }

        if (!VerifySecret(normalizedId, entity.SecretHash, clientSecret, now))
        {
            RecordWrongSecret(entity.ClientId, now);
            return null;
        }

        _secretFailures.TryRemove(entity.ClientId, out _);

        if (entity.LastUsedAt is null || (now - entity.LastUsedAt.Value) > TimeSpan.FromSeconds(60))
        {
            entity.LastUsedAt = now;
            entity.LastUsedIp = remoteIp;
            await db.SaveChangesAsync(ct);
        }

        return entity;
    }

    public async Task<SharedApiClient?> ValidateBearerTokenAsync(
        string token,
        string? remoteIp,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Trim().Split('.');
        if (parts.Length != 3 || !string.Equals(parts[0], "v1", StringComparison.Ordinal))
        {
            return null;
        }

        byte[] payloadBytes;
        byte[] providedSig;
        try
        {
            payloadBytes = Base64Url.DecodeFromChars(parts[1]);
            providedSig = Base64Url.DecodeFromChars(parts[2]);
        }
        catch (FormatException)
        {
            return null;
        }

        if (!TokenKeys.Verify(GetSigningKeyBytes(), TokenKeys.ApiToken, parts[1], providedSig, TokenKeys.AcceptsLegacy(configuration[TokenKeys.AcceptLegacySetting])))
        {
            return null;
        }

        ApiAccessTokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ApiAccessTokenPayload>(payloadBytes);
        }
        catch (JsonException)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        if (payload is null ||
            !string.Equals(payload.Typ, "api_client_access", StringComparison.Ordinal) ||
            payload.Exp <= now.ToUnixTimeSeconds() ||
            string.IsNullOrWhiteSpace(payload.Cid))
        {
            return null;
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetLivePlatformDb();
        if (db is null)
        {
            var store = scope.ServiceProvider.GetService<InMemoryStore>();
            var memClient = store?.ApiClients.FirstOrDefault(c =>
                c.Id == payload.Sub && string.Equals(c.ClientId, payload.Cid, StringComparison.Ordinal));
            if (memClient is null || !memClient.IsActive)
            {
                return null;
            }
            if (memClient.ExpiresAt.HasValue && memClient.ExpiresAt.Value <= now)
            {
                return null;
            }

            memClient.LastUsedAt = now;
            memClient.LastUsedIp = remoteIp;
            return memClient;
        }

        var entity = await db.ApiClients
            .FirstOrDefaultAsync(c => c.Id == payload.Sub && c.ClientId == payload.Cid, ct);
        if (entity is null || !entity.IsActive)
        {
            return null;
        }

        if (entity.ExpiresAt.HasValue && entity.ExpiresAt.Value <= now)
        {
            return null;
        }

        if (entity.LastUsedAt is null || (now - entity.LastUsedAt.Value) > TimeSpan.FromSeconds(60))
        {
            entity.LastUsedAt = now;
            entity.LastUsedIp = remoteIp;
            await db.SaveChangesAsync(ct);
        }

        return entity;
    }

    public async Task<AuthenticateResult> AuthenticateRequestAsync(
        HttpContext httpContext,
        string schemeName,
        CancellationToken ct = default)
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
        var authHeader = httpContext.Request.Headers.Authorization.FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(authHeader) &&
            authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var bearer = authHeader["Bearer ".Length..].Trim();
            var client = await ValidateBearerTokenAsync(bearer, remoteIp, ct);
            if (client is null)
            {
                return AuthenticateResult.Fail("Invalid or expired API access token.");
            }

            return AuthenticateResult.Success(new AuthenticationTicket(BuildPrincipal(client, schemeName), schemeName));
        }

        var (clientId, clientSecret) = ExtractClientPair(httpContext.Request);
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return AuthenticateResult.Fail("Missing API client credentials.");
        }

        var validated = await ValidateClientSecretAsync(clientId, clientSecret, remoteIp, ct);
        if (validated is null)
        {
            logger.LogWarning("Rejected API client authentication attempt for ClientId {ClientId}.", clientId);
            return AuthenticateResult.Fail("Invalid API client credentials.");
        }

        return AuthenticateResult.Success(new AuthenticationTicket(BuildPrincipal(validated, schemeName), schemeName));
    }

    public static (string? ClientId, string? ClientSecret) ExtractClientPair(HttpRequest request)
    {
        var headerId = request.Headers["X-Client-Id"].FirstOrDefault();
        var headerSecret = request.Headers["X-Client-Secret"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(headerId) || !string.IsNullOrWhiteSpace(headerSecret))
        {
            return (headerId?.Trim(), headerSecret?.Trim());
        }

        var authHeader = request.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(authHeader) &&
            authHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            var encoded = authHeader["Basic ".Length..].Trim();
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                var colonIdx = decoded.IndexOf(':');
                if (colonIdx > 0)
                {
                    return (decoded[..colonIdx].Trim(), decoded[(colonIdx + 1)..].Trim());
                }
            }
            catch (FormatException)
            {
                return (null, null);
            }
        }

        return (null, null);
    }

    public static ClaimsPrincipal BuildPrincipal(SharedApiClient client, string schemeName)
    {
        var permissions = ApiPermissionCatalog.DeserializePermissions(client.PermissionsJson);
        var scopes = ApiPermissionCatalog.ExpandScopes(permissions);

        var claims = new List<Claim>
        {
            new(AuthTypeClaim, AuthTypeApiClient),
            new(ClaimTypes.NameIdentifier, client.Id.ToString()),
            new(ClaimTypes.Name, client.Name),
            new(ClaimTypes.Email, $"api-client:{client.ClientId}"),
            new(ClientIdClaim, client.ClientId),
        };

        foreach (var scope in scopes)
        {
            claims.Add(new Claim(ScopeClaim, scope));
        }

        var identity = new ClaimsIdentity(claims, schemeName);
        return new ClaimsPrincipal(identity);
    }

    private byte[] GetSigningKeyBytes()
    {
        var configured = configuration["AUTH_SIGNING_KEY"];
        if (!string.IsNullOrWhiteSpace(configured) && configured.Length >= 32)
        {
            return Encoding.UTF8.GetBytes(configured);
        }

        return FallbackDevKeyBytes;
    }
}
