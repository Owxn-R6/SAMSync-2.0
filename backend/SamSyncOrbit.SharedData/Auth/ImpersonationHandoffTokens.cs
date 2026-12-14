using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SamSyncOrbit.SharedData.Auth;

public sealed record ImpersonationHandoffPayload(
    string Nonce,
    Guid AdminUserId,
    Guid TargetUserId,
    string TargetApp,
    Guid ImpersonationSessionId,
    long ExpiresAtUnix);

/// <summary>
/// Mints and validates short-lived, single-use HMAC-SHA256 signed tokens for
/// cross-origin impersonation handoff between the Admin Console and SAMSync/ORBIT.
/// </summary>
public static class ImpersonationHandoffTokens
{
    public static string CreateToken(string signingKey, ImpersonationHandoffPayload payload)
    {
        var keyBytes = GetSigningKeyBytes(signingKey);
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        var payloadB64 = Base64UrlEncode(payloadBytes);

        using var hmac = new HMACSHA256(keyBytes);
        var sigBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadB64));
        return $"{payloadB64}.{Base64UrlEncode(sigBytes)}";
    }

    public static bool TryValidateToken(
        string signingKey,
        string? token,
        string expectedTargetApp,
        out ImpersonationHandoffPayload? payload)
    {
        payload = null;
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
        {
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return false;
        }

        byte[] payloadBytes;
        byte[] providedSig;
        try
        {
            payloadBytes = Base64UrlDecode(parts[0]);
            providedSig = Base64UrlDecode(parts[1]);
        }
        catch (FormatException)
        {
            return false;
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(signingKey));
        var expectedSig = hmac.ComputeHash(Encoding.UTF8.GetBytes(parts[0]));
        if (!CryptographicOperations.FixedTimeEquals(providedSig, expectedSig))
        {
            return false;
        }

        ImpersonationHandoffPayload? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ImpersonationHandoffPayload>(payloadBytes);
        }
        catch (JsonException)
        {
            return false;
        }

        if (parsed is null ||
            string.IsNullOrWhiteSpace(parsed.Nonce) ||
            parsed.AdminUserId == Guid.Empty ||
            parsed.TargetUserId == Guid.Empty ||
            parsed.AdminUserId == parsed.TargetUserId ||
            parsed.ImpersonationSessionId == Guid.Empty ||
            !string.Equals(parsed.TargetApp, expectedTargetApp, StringComparison.OrdinalIgnoreCase) ||
            parsed.ExpiresAtUnix <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        {
            return false;
        }

        payload = parsed;
        return true;
    }

    private static byte[] GetSigningKeyBytes(string signingKey)
    {
        if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
        {
            throw new InvalidOperationException("AUTH_SIGNING_KEY must be set and at least 32 characters.");
        }

        return Encoding.UTF8.GetBytes(signingKey);
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }

        return Convert.FromBase64String(s);
    }
}
