// Also compiled into Admin.Api (linked file): BCL only, and keep every using explicit.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sync.ServiceMonitor;

/// <summary>The signed description of one release. The exact manifest bytes are what CI signs.</summary>
public sealed record UpdateManifest(int Schema, string Product, string Version, string Commit, string MsiSha256, long MsiSize, DateTimeOffset BuiltAt)
{
    public const string ExpectedProduct = "Sync.ServiceMonitor";
    public const long MaxMsiSize = 500L * 1024 * 1024;

    /// <summary>Checks the signature, then the contents. Throws InvalidDataException with a plain reason; never returns a doubtful manifest.</summary>
    public static UpdateManifest Verify(byte[] manifest, string keyId, byte[] signature, IReadOnlyDictionary<string, string> publicKeyPems)
    {
        if (publicKeyPems is null || publicKeyPems.Count == 0) throw Fail("This build has no update signing key.");
        if (manifest is null || manifest.Length is 0 or > 64 * 1024) throw Fail("The release manifest is missing or too large.");
        if (string.IsNullOrEmpty(keyId) || !publicKeyPems.TryGetValue(keyId, out var pem)) throw Fail("The release is signed with an unknown key.");
        if (signature is not { Length: 64 }) throw Fail("The release signature is not valid.");

        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            if (key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7") throw Fail("The update signing key is not a P-256 key.");
            if (!key.VerifyData(manifest, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw Fail("The release signature is not valid.");
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            throw Fail("The update signing key could not be used.");
        }

        UpdateManifest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<UpdateManifest>(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (JsonException)
        {
            throw Fail("The release manifest could not be read.");
        }

        if (parsed is null || parsed.Schema != 1) throw Fail("The release manifest has an unsupported format.");
        if (parsed.Product != ExpectedProduct) throw Fail("The release is for a different product.");
        if (!IsVersion(parsed.Version)) throw Fail("The release version is not valid.");
        if (string.IsNullOrWhiteSpace(parsed.Commit)) throw Fail("The release manifest has no commit.");
        if (parsed.MsiSha256 is not { Length: 64 } || !parsed.MsiSha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw Fail("The release manifest has no valid file hash.");
        if (parsed.MsiSize is <= 0 or > MaxMsiSize) throw Fail("The release file size is not valid.");
        if (parsed.BuiltAt == default) throw Fail("The release manifest has no build time.");
        return parsed;
    }

    /// <summary>major.minor.build, the only shape Windows Installer compares.</summary>
    public static bool IsVersion(string? version) =>
        version is not null && Regex.IsMatch(version, @"\A(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,4})\z");

    private static InvalidDataException Fail(string reason) => new(reason);
}

public static class UpdateKeys
{
    /// <summary>keyId to public key PEM, from the embedded update-keys.json. Empty means no update can ever be installed.</summary>
    public static IReadOnlyDictionary<string, string> Load()
    {
        using var stream = typeof(UpdateKeys).Assembly.GetManifestResourceStream("update-keys.json")
            ?? throw new InvalidDataException("This build has no update signing key.");
        var keys = JsonSerializer.Deserialize<List<Entry>>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        return keys.ToDictionary(k => k.KeyId, k => k.PublicKeyPem, StringComparer.Ordinal);
    }

    private sealed record Entry(string KeyId, string PublicKeyPem);
}
