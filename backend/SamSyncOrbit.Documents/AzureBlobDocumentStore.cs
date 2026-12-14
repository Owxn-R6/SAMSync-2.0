using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;

namespace SamSyncOrbit.Documents;

public sealed class AzureBlobDocumentStore : IDocumentBlobStore
{
    public const string ContainerName = "generated-files";

    private readonly BlobServiceClient _blobServiceClient;
    private readonly BlobContainerClient _containerClient;
    private readonly ILogger<AzureBlobDocumentStore> _logger;

    public AzureBlobDocumentStore(string storageAccountUrl, ILogger<AzureBlobDocumentStore> logger)
    {
        if (string.IsNullOrWhiteSpace(storageAccountUrl))
        {
            throw new ArgumentException("Storage account URL is required.", nameof(storageAccountUrl));
        }

        _logger = logger;
        _blobServiceClient = new BlobServiceClient(new Uri(storageAccountUrl), new DefaultAzureCredential());
        _containerClient = _blobServiceClient.GetBlobContainerClient(ContainerName);
    }

    public async Task<string> UploadPdfAsync(string blobPath, byte[] pdfBytes, CancellationToken ct = default)
    {
        var normalized = NormalizeBlobPath(blobPath);
        await _containerClient.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
        var blobClient = _containerClient.GetBlobClient(normalized);

        using var ms = new MemoryStream(pdfBytes, writable: false);
        var headers = new BlobHttpHeaders { ContentType = "application/pdf" };
        await blobClient.UploadAsync(ms, new BlobUploadOptions { HttpHeaders = headers }, ct);

        _logger.LogInformation("Uploaded generated PDF to {BlobUri} ({Bytes} bytes).", blobClient.Uri, pdfBytes.Length);
        return blobClient.Uri.ToString();
    }

    public async Task<byte[]?> DownloadPdfAsync(string blobUriOrPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(blobUriOrPath))
        {
            return null;
        }

        var blobClient = ResolveBlobClient(blobUriOrPath);
        try
        {
            var response = await blobClient.DownloadContentAsync(ct);
            return response.Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task<bool> DeletePdfAsync(string blobUriOrPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(blobUriOrPath))
        {
            return false;
        }

        var blobClient = ResolveBlobClient(blobUriOrPath);
        var result = await blobClient.DeleteIfExistsAsync(cancellationToken: ct);
        return result.Value;
    }

    private BlobClient ResolveBlobClient(string blobUriOrPath)
    {
        if (Uri.TryCreate(blobUriOrPath, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            var prefix = $"/{ContainerName}/";
            var idx = uri.AbsolutePath.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var relative = uri.AbsolutePath[(idx + prefix.Length)..].TrimStart('/');
                return _containerClient.GetBlobClient(relative);
            }
        }

        return _containerClient.GetBlobClient(NormalizeBlobPath(blobUriOrPath));
    }

    private static string NormalizeBlobPath(string blobPath)
    {
        var cleaned = blobPath.Replace('\\', '/').TrimStart('/');
        if (cleaned.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Blob path must not contain '..'.", nameof(blobPath));
        }
        return cleaned;
    }
}
