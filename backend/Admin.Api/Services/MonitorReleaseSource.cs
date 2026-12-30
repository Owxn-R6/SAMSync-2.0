using System.Security.Cryptography;
using System.Text.Json;
using Sync.ServiceMonitor;

namespace Admin.Api.Services;

/// <summary>The public keys a Service Monitor release may be signed with (update-keys.json). None yet means no release is accepted.</summary>
public sealed record MonitorSigningKeys(IReadOnlyDictionary<string, string> Pems);

public sealed record FetchedRelease(UpdateManifest Manifest, byte[] ManifestBytes, string KeyId, string Signature);

/// <summary>
/// Reads the latest Service Monitor release from its fixed GitHub address (issue #755). Nothing from a request ever
/// becomes part of a URL. Every download is capped and timed, and the installer must match the signed manifest.
/// </summary>
public sealed class MonitorReleaseSource(IHttpClientFactory http, MonitorSigningKeys keys)
{
    public const string HttpClientName = "monitor-release";
    public const string BaseUrl = "https://github.com/Owxn-R6/SAMSync-2.0/releases/download/service-monitor-latest/";
    public const string NotSetUp = "Signed releases aren't set up yet.";

    public bool SignedReleasesSetUp => keys.Pems.Count > 0;

    private sealed record SignatureFile(string? KeyId, string? Signature);

    /// <summary>The verified manifest. Throws InvalidDataException with a plain reason.</summary>
    public async Task<FetchedRelease> ManifestAsync(CancellationToken ct)
    {
        if (!SignedReleasesSetUp) throw new InvalidDataException(NotSetUp);
        var manifest = await ReadAsync("monitor-manifest.json", 64 * 1024, ct);
        var signatureFile = await ReadAsync("monitor-manifest.sig.json", 4 * 1024, ct);
        SignatureFile? sig;
        byte[] signature;
        try
        {
            sig = JsonSerializer.Deserialize<SignatureFile>(signatureFile, JsonSerializerOptions.Web);
            signature = Convert.FromBase64String(sig?.Signature ?? "");
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            throw new InvalidDataException("The release signature could not be read.");
        }
        var verified = UpdateManifest.Verify(manifest, sig?.KeyId ?? "", signature, keys.Pems);
        return new(verified, manifest, sig!.KeyId!, sig.Signature!);
    }

    /// <summary>Saves the installer to <paramref name="path"/> and checks its size and hash against the signed manifest.</summary>
    public async Task DownloadMsiAsync(UpdateManifest manifest, string path, CancellationToken ct)
    {
        await using (var file = File.Create(path))
        {
            await CopyAsync("SyncServiceMonitor-win-x64.msi", file, manifest.MsiSize, TimeSpan.FromMinutes(3), ct);
            if (file.Length != manifest.MsiSize) throw new InvalidDataException("The installer isn't the size the signed manifest gives.");
        }
        await using var read = File.OpenRead(path);
        if (Convert.ToHexStringLower(await SHA256.HashDataAsync(read, ct)) != manifest.MsiSha256)
            throw new InvalidDataException("The installer doesn't match the signed manifest.");
    }

    private async Task<byte[]> ReadAsync(string asset, int cap, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await CopyAsync(asset, buffer, cap, TimeSpan.FromSeconds(30), ct);
        return buffer.ToArray();
    }

    private async Task CopyAsync(string asset, Stream to, long cap, TimeSpan timeout, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            using var response = await http.CreateClient(HttpClientName).GetAsync(BaseUrl + asset, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new InvalidDataException($"The latest release has no {asset}. {NotSetUp}");
            response.EnsureSuccessStatusCode();
            await using var from = await response.Content.ReadAsStreamAsync(limit.Token);
            var chunk = new byte[81920];
            long total = 0;
            int read;
            while ((read = await from.ReadAsync(chunk, limit.Token)) > 0)
            {
                if ((total += read) > cap) throw new InvalidDataException($"{asset} is larger than expected.");
                await to.WriteAsync(chunk.AsMemory(0, read), limit.Token);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidDataException("GitHub couldn't be reached. Try again in a moment.");
        }
    }
}
