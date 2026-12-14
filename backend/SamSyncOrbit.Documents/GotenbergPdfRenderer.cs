using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;

namespace SamSyncOrbit.Documents;

public sealed class PdfRenderOptions
{
    public string PaperWidthInches { get; set; } = "8.27";
    public string PaperHeightInches { get; set; } = "11.69";
    public string MarginTopInches { get; set; } = "0.63";
    public string MarginBottomInches { get; set; } = "0.71";
    public string MarginLeftInches { get; set; } = "0.47";
    public string MarginRightInches { get; set; } = "0.47";
    public bool DisplayHeaderFooter { get; set; } = true;
    public bool PrintBackground { get; set; } = true;
    public bool PreferCssPageSize { get; set; } = true;
}

public sealed class GotenbergOptions
{
    public string BaseUrl { get; set; } = string.Empty;
    public TimeSpan[] RetryDelays { get; set; } =
    [
        TimeSpan.FromMilliseconds(1500),
        TimeSpan.FromMilliseconds(3000),
        TimeSpan.FromMilliseconds(6000)
    ];
}

public interface IPdfRenderer
{
    Task<byte[]> RenderHtmlToPdfAsync(
        RenderedDocumentBundle bundle,
        PdfRenderOptions? options = null,
        CancellationToken ct = default);
}

public sealed class GotenbergPdfRenderer(
    HttpClient httpClient,
    GotenbergOptions gotenbergOptions,
    ILogger<GotenbergPdfRenderer> logger) : IPdfRenderer
{
    private const string ConvertEndpointPath = "forms/chromium/convert/html";

    public async Task<byte[]> RenderHtmlToPdfAsync(
        RenderedDocumentBundle bundle,
        PdfRenderOptions? options = null,
        CancellationToken ct = default)
    {
        options ??= new PdfRenderOptions();
        var delays = gotenbergOptions.RetryDelays is { Length: > 0 }
            ? gotenbergOptions.RetryDelays
            : [TimeSpan.FromMilliseconds(1500), TimeSpan.FromMilliseconds(3000), TimeSpan.FromMilliseconds(6000)];

        var endpointUri = BuildEndpointUri(gotenbergOptions.BaseUrl, httpClient.BaseAddress);
        Exception? lastException = null;

        for (var attempt = 0; attempt <= delays.Length; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                using var form = BuildMultipartForm(bundle, options);
                using var response = await httpClient.PostAsync(endpointUri, form, ct);

                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadAsByteArrayAsync(ct);
                }

                if (IsTransientStatus(response.StatusCode) && attempt < delays.Length)
                {
                    var delay = delays[attempt];
                    logger.LogWarning(
                        "Gotenberg returned transient HTTP {StatusCode} on attempt {Attempt}/{MaxAttempts}; retrying in {DelayMs}ms.",
                        (int)response.StatusCode, attempt + 1, delays.Length + 1, delay.TotalMilliseconds);
                    await Task.Delay(delay, ct);
                    continue;
                }

                var errorBody = await response.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException(
                    $"Gotenberg PDF conversion failed with HTTP {(int)response.StatusCode}: {errorBody}",
                    null,
                    response.StatusCode);
            }
            catch (HttpRequestException ex) when (attempt < delays.Length && (ex.StatusCode is null || IsTransientStatus(ex.StatusCode.Value)))
            {
                lastException = ex;
                var delay = delays[attempt];
                logger.LogWarning(
                    ex,
                    "Gotenberg request error on attempt {Attempt}/{MaxAttempts}; retrying in {DelayMs}ms.",
                    attempt + 1, delays.Length + 1, delay.TotalMilliseconds);
                await Task.Delay(delay, ct);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested && attempt < delays.Length)
            {
                lastException = ex;
                var delay = delays[attempt];
                logger.LogWarning(
                    ex,
                    "Gotenberg request timed out on attempt {Attempt}/{MaxAttempts}; retrying in {DelayMs}ms.",
                    attempt + 1, delays.Length + 1, delay.TotalMilliseconds);
                await Task.Delay(delay, ct);
            }
        }

        throw new InvalidOperationException(
            $"Gotenberg PDF conversion failed after {delays.Length + 1} attempts.",
            lastException);
    }

    private static Uri BuildEndpointUri(string? baseUrl, Uri? clientBaseAddress)
    {
        if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            var trimmed = baseUrl.TrimEnd('/') + "/";
            return new Uri(new Uri(trimmed, UriKind.Absolute), ConvertEndpointPath);
        }

        if (clientBaseAddress is not null)
        {
            return new Uri(ConvertEndpointPath, UriKind.Relative);
        }

        throw new InvalidOperationException("PDF_RENDERER_URL / Gotenberg BaseUrl is not configured.");
    }

    private static MultipartFormDataContent BuildMultipartForm(RenderedDocumentBundle bundle, PdfRenderOptions options)
    {
        var form = new MultipartFormDataContent();

        AddHtmlFile(form, "index.html", bundle.IndexHtml);

        var includeHeaderFooter = options.DisplayHeaderFooter &&
                                  (!string.IsNullOrWhiteSpace(bundle.HeaderHtml) || !string.IsNullOrWhiteSpace(bundle.FooterHtml));
        if (includeHeaderFooter)
        {
            if (!string.IsNullOrWhiteSpace(bundle.HeaderHtml))
            {
                AddHtmlFile(form, "header.html", bundle.HeaderHtml);
            }
            if (!string.IsNullOrWhiteSpace(bundle.FooterHtml))
            {
                AddHtmlFile(form, "footer.html", bundle.FooterHtml);
            }
        }

        form.Add(new StringContent(includeHeaderFooter ? "true" : "false"), "displayHeaderFooter");
        form.Add(new StringContent(options.PaperWidthInches), "paperWidth");
        form.Add(new StringContent(options.PaperHeightInches), "paperHeight");
        form.Add(new StringContent(options.MarginTopInches), "marginTop");
        form.Add(new StringContent(options.MarginBottomInches), "marginBottom");
        form.Add(new StringContent(options.MarginLeftInches), "marginLeft");
        form.Add(new StringContent(options.MarginRightInches), "marginRight");
        form.Add(new StringContent(options.PrintBackground ? "true" : "false"), "printBackground");
        form.Add(new StringContent(options.PreferCssPageSize ? "true" : "false"), "preferCssPageSize");

        return form;
    }

    private static void AddHtmlFile(MultipartFormDataContent form, string fileName, string html)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/html") { CharSet = "utf-8" };
        form.Add(content, "files", fileName);
    }

    private static bool IsTransientStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;
}

public sealed class DemoFallbackPdfRenderer(ILogger<DemoFallbackPdfRenderer> logger) : IPdfRenderer
{
    public Task<byte[]> RenderHtmlToPdfAsync(
        RenderedDocumentBundle bundle,
        PdfRenderOptions? options = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        logger.LogInformation("PDF_RENDERER_URL is unset; generating deterministic Demo fallback PDF stub ({TocCount} sections).", bundle.TocEntries.Count);

        var summaryLine = $"SAMSync / ORBIT Demo PDF ({bundle.TocEntries.Count} section(s), {bundle.IndexHtml.Length} chars HTML)";
        var escaped = summaryLine
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);

        var streamContent = $"BT /F1 12 Tf 48 760 Td ({escaped}) Tj ET";
        var objects = new List<string>
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n",
            $"4 0 obj\n<< /Length {Encoding.ASCII.GetByteCount(streamContent)} >>\nstream\n{streamContent}\nendstream\nendobj\n",
            "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n"
        };

        var sb = new StringBuilder();
        sb.Append("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        foreach (var obj in objects)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(obj);
        }

        var xrefOffset = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objects.Count + 1}\n");
        sb.Append("0000000000 65535 f \n");
        for (var i = 1; i < offsets.Count; i++)
        {
            sb.Append($"{offsets[i]:D10} 00000 n \n");
        }
        sb.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");

        return Task.FromResult(Encoding.ASCII.GetBytes(sb.ToString()));
    }
}
