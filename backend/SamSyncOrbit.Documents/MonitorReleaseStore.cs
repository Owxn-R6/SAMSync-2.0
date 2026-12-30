using System.Collections.Concurrent;
using System.Security.Cryptography;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace SamSyncOrbit.Documents;

/// <summary>
/// Service Monitor installers, in the private container monitor-releases, one per version (issue #755). The admin console
/// writes them and Sync streams them to monitors; no public or shared-access link is ever made. Never overwrites.
/// </summary>
public interface IMonitorReleaseStore
{
    /// <summary>False when a different file is already kept for this version.</summary>
    Task<bool> SaveAsync(string version, string filePath, CancellationToken ct = default);
    Task<Stream?> OpenAsync(string version, CancellationToken ct = default);
}

public sealed class AzureBlobMonitorReleaseStore(string storageAccountUrl) : IMonitorReleaseStore
{
    public const string ContainerName = "monitor-releases";

    private readonly BlobContainerClient _container =
        new BlobServiceClient(new Uri(storageAccountUrl), new DefaultAzureCredential()).GetBlobContainerClient(ContainerName);

    private BlobClient Blob(string version) => _container.GetBlobClient($"{version}/SyncServiceMonitor-win-x64.msi");

    public async Task<bool> SaveAsync(string version, string filePath, CancellationToken ct = default)
    {
        await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
        await using var file = File.OpenRead(filePath);
        try
        {
            await Blob(version).UploadAsync(file, new BlobUploadOptions { Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All } }, ct);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status is 409 or 412)
        {
            // Left by an earlier attempt: fine only if it is byte for byte the same
            file.Position = 0;
            await using var kept = await Blob(version).OpenReadAsync(cancellationToken: ct);
            var (stored, ours) = (await SHA256.HashDataAsync(kept, ct), await SHA256.HashDataAsync(file, ct));
            return stored.SequenceEqual(ours);
        }
    }

    public async Task<Stream?> OpenAsync(string version, CancellationToken ct = default)
    {
        try
        {
            return await Blob(version).OpenReadAsync(cancellationToken: ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }
}

/// <summary>For local development and tests, when no storage account is set.</summary>
public sealed class InMemoryMonitorReleaseStore : IMonitorReleaseStore
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new();

    public async Task<bool> SaveAsync(string version, string filePath, CancellationToken ct = default)
    {
        var bytes = await File.ReadAllBytesAsync(filePath, ct);
        return _files.GetOrAdd(version, bytes).SequenceEqual(bytes);
    }

    public Task<Stream?> OpenAsync(string version, CancellationToken ct = default) =>
        Task.FromResult<Stream?>(_files.TryGetValue(version, out var bytes) ? new MemoryStream(bytes, writable: false) : null);
}
