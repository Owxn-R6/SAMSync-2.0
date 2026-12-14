namespace SamSyncOrbit.Documents;

public interface IDocumentBlobStore
{
    Task<string> UploadPdfAsync(string blobPath, byte[] pdfBytes, CancellationToken ct = default);
    Task<byte[]?> DownloadPdfAsync(string blobUriOrPath, CancellationToken ct = default);
    Task<bool> DeletePdfAsync(string blobUriOrPath, CancellationToken ct = default);
}
