using System.Collections.Concurrent;

namespace SamSyncOrbit.Documents;

public sealed class InMemoryDocumentBlobStore : IDocumentBlobStore
{
    private const string UriPrefix = "memory://generated-files/";
    private readonly ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.OrdinalIgnoreCase);

    public Task<string> UploadPdfAsync(string blobPath, byte[] pdfBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var key = NormalizeKey(blobPath);
        _blobs[key] = [.. pdfBytes];
        return Task.FromResult(UriPrefix + key);
    }

    public Task<byte[]?> DownloadPdfAsync(string blobUriOrPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(blobUriOrPath))
        {
            return Task.FromResult<byte[]?>(null);
        }

        var key = NormalizeKey(blobUriOrPath);
        return Task.FromResult<byte[]?>(_blobs.TryGetValue(key, out var bytes) ? [.. bytes] : null);
    }

    public Task<bool> DeletePdfAsync(string blobUriOrPath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(blobUriOrPath))
        {
            return Task.FromResult(false);
        }

        var key = NormalizeKey(blobUriOrPath);
        return Task.FromResult(_blobs.TryRemove(key, out _));
    }

    private static string NormalizeKey(string input)
    {
        var s = input.Trim();
        if (s.StartsWith(UriPrefix, StringComparison.OrdinalIgnoreCase))
        {
            s = s[UriPrefix.Length..];
        }
        s = s.Replace('\\', '/').TrimStart('/');
        if (s.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Blob path must not contain '..'.", nameof(input));
        }
        return s;
    }
}
