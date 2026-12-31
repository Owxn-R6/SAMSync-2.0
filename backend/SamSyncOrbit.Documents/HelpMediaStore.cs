using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;

namespace SamSyncOrbit.Documents;

/// <summary>The Help page's video files, uploaded by hand to help/ in the private container samsync-docs. The repo is public, so they aren't in it.</summary>
public interface IHelpMediaStore
{
    /// <summary>Null when the file isn't there. The stream can seek, so a browser can jump about in the video.</summary>
    Task<Stream?> OpenAsync(string name, CancellationToken ct = default);
}

public sealed class AzureBlobHelpMediaStore(string storageAccountUrl) : IHelpMediaStore
{
    private readonly BlobContainerClient _container =
        new BlobServiceClient(new Uri(storageAccountUrl), new DefaultAzureCredential()).GetBlobContainerClient("samsync-docs");

    public async Task<Stream?> OpenAsync(string name, CancellationToken ct = default)
    {
        try
        {
            return await _container.GetBlobClient($"help/{name}").OpenReadAsync(cancellationToken: ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }
}

/// <summary>For local development and tests, when no storage account is set: no videos.</summary>
public sealed class NoHelpMediaStore : IHelpMediaStore
{
    public Task<Stream?> OpenAsync(string name, CancellationToken ct = default) => Task.FromResult<Stream?>(null);
}
