using System.Security.Cryptography;
using System.Text;

namespace SamSyncOrbit.SharedData.Auth;

/// <summary>
/// One key per token purpose, derived from AUTH_SIGNING_KEY, so a token of one kind never verifies as another.
/// KEEP IN STEP with orbit/src/Orbit.Web/SamSyncLogin.cs (the session key and the legacy setting).
/// </summary>
public static class TokenKeys
{
    public const string Session = "session";
    public const string ApiToken = "api-token";
    public const string Handoff = "impersonation-handoff";
    /// <summary>Issue #138: mailing list unsubscribe links.</summary>
    public const string Unsubscribe = "unsubscribe";

    /// <summary>
    /// Tokens signed with AUTH_SIGNING_KEY itself (made before this) are refused unless this setting is "true".
    /// shortcut: the setting exists only so a deploy can keep old tokens working for one release; then delete it and the old path.
    /// </summary>
    public const string AcceptLegacySetting = "AUTH_ACCEPT_LEGACY_SIGNATURES";

    public static bool AcceptsLegacy(string? setting) => string.Equals(setting?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public static byte[] Derive(byte[] signingKey, string purpose)
        => HKDF.DeriveKey(HashAlgorithmName.SHA256, signingKey, 32, info: Encoding.UTF8.GetBytes($"samsync:{purpose}:v1"));

    public static byte[] Sign(byte[] signingKey, string purpose, string data)
        => HMACSHA256.HashData(Derive(signingKey, purpose), Encoding.UTF8.GetBytes(data));

    public static bool Verify(byte[] signingKey, string purpose, string data, byte[] signature, bool acceptLegacy)
        => CryptographicOperations.FixedTimeEquals(signature, Sign(signingKey, purpose, data))
           || (acceptLegacy && CryptographicOperations.FixedTimeEquals(signature, HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(data))));
}
