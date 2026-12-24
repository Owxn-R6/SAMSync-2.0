using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace SamSync.Api.Services;

/// <summary>
/// Issue #16: where note attachment files live. Not registered without STORAGE_ACCOUNT_URL, and then files stay
/// inline in shared.timeline_notes.attachments_json as before (local runs and tests).
/// </summary>
public interface INoteAttachmentStore
{
    Task UploadAsync(string key, byte[] content, string contentType, CancellationToken ct = default);
    Task<byte[]?> DownloadAsync(string key, CancellationToken ct = default);
}

/// <summary>The private samsync-docs container, reached with the app's managed identity (infra/main.bicep samsyncBlobRole).</summary>
public sealed class BlobNoteAttachmentStore(BlobContainerClient container) : INoteAttachmentStore
{
    public const string ContainerName = "samsync-docs";

    public static BlobNoteAttachmentStore? FromConfiguration(IConfiguration configuration)
    {
        var url = configuration["STORAGE_ACCOUNT_URL"] ?? configuration["Storage:AccountUrl"];
        return string.IsNullOrWhiteSpace(url)
            ? null
            : new(new BlobServiceClient(new Uri(url.Trim()), new DefaultAzureCredential()).GetBlobContainerClient(ContainerName));
    }

    public async Task UploadAsync(string key, byte[] content, string contentType, CancellationToken ct = default)
    {
        var options = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType, ContentDisposition = "attachment" },
        };
        await container.GetBlobClient(key).UploadAsync(new BinaryData(content), options, ct);
    }

    public async Task<byte[]?> DownloadAsync(string key, CancellationToken ct = default)
    {
        try
        {
            return (await container.GetBlobClient(key).DownloadContentAsync(ct)).Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }
}
