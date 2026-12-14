using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class PdfRendererAndBlobStoreTests
{
    private static RenderedDocumentBundle CreateSampleBundle() => new(
        IndexHtml: "<!DOCTYPE html><html><body><h1>Index</h1></body></html>",
        HeaderHtml: "<!DOCTYPE html><html><body><div>Header</div></body></html>",
        FooterHtml: "<!DOCTYPE html><html><body><div>Footer</div></body></html>",
        TocEntries: [new TocEntry(1, "sec-1-intro", "Executive Introduction", "Intro")],
        CombinedPreviewHtml: "<!DOCTYPE html><html><body><h1>Preview</h1></body></html>");

    [Fact]
    public async Task GotenbergPdfRenderer_SendsExpectedMultipartFieldsAndRetriesTransient503()
    {
        var capturedFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var capturedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var attemptCount = 0;
        var expectedPdf = Encoding.ASCII.GetBytes("%PDF-1.4\n%MockGotenberg\n%%EOF\n");

        var handler = new StubHttpMessageHandler(async (request, ct) =>
        {
            attemptCount++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.EndsWith("/forms/chromium/convert/html", request.RequestUri!.ToString(), StringComparison.Ordinal);

            var multipart = Assert.IsType<MultipartFormDataContent>(request.Content);
            capturedFields.Clear();
            capturedFiles.Clear();

            foreach (var part in multipart)
            {
                var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? string.Empty;
                var fileName = part.Headers.ContentDisposition?.FileName?.Trim('"');
                var body = await part.ReadAsStringAsync(ct);

                if (!string.IsNullOrEmpty(fileName))
                {
                    capturedFiles[fileName] = body;
                }
                else
                {
                    capturedFields[name] = body;
                }
            }

            if (attemptCount <= 2)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("Cold start warming up")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(expectedPdf)
            };
        });

        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://ca-pdf-renderer-dev:3000/")
        };

        var options = new GotenbergOptions
        {
            BaseUrl = "http://ca-pdf-renderer-dev:3000",
            RetryDelays = [TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)]
        };

        var renderer = new GotenbergPdfRenderer(httpClient, options, NullLogger<GotenbergPdfRenderer>.Instance);
        var pdf = await renderer.RenderHtmlToPdfAsync(CreateSampleBundle());

        Assert.Equal(3, attemptCount);
        Assert.Equal(expectedPdf, pdf);

        Assert.True(capturedFiles.ContainsKey("index.html"));
        Assert.True(capturedFiles.ContainsKey("header.html"));
        Assert.True(capturedFiles.ContainsKey("footer.html"));
        Assert.Contains("<h1>Index</h1>", capturedFiles["index.html"]);

        Assert.Equal("true", capturedFields["displayHeaderFooter"]);
        Assert.Equal("8.27", capturedFields["paperWidth"]);
        Assert.Equal("11.69", capturedFields["paperHeight"]);
        Assert.Equal("true", capturedFields["printBackground"]);
        Assert.Equal("true", capturedFields["preferCssPageSize"]);
    }

    [Fact]
    public async Task GotenbergPdfRenderer_ThrowsImmediatelyOn400AndExhaustsRetriesOn503()
    {
        var nonTransientAttempts = 0;
        var badReqClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
        {
            nonTransientAttempts++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("Invalid HTML")
            });
        }))
        {
            BaseAddress = new Uri("http://gotenberg.local/")
        };

        var renderer400 = new GotenbergPdfRenderer(
            badReqClient,
            new GotenbergOptions { RetryDelays = [TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)] },
            NullLogger<GotenbergPdfRenderer>.Instance);

        var ex400 = await Assert.ThrowsAsync<HttpRequestException>(() => renderer400.RenderHtmlToPdfAsync(CreateSampleBundle()));
        Assert.Equal(HttpStatusCode.BadRequest, ex400.StatusCode);
        Assert.Equal(1, nonTransientAttempts);

        var transientAttempts = 0;
        var unavailableClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
        {
            transientAttempts++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }))
        {
            BaseAddress = new Uri("http://gotenberg.local/")
        };

        var renderer503 = new GotenbergPdfRenderer(
            unavailableClient,
            new GotenbergOptions { RetryDelays = [TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)] },
            NullLogger<GotenbergPdfRenderer>.Instance);

        var ex503 = await Assert.ThrowsAsync<HttpRequestException>(() => renderer503.RenderHtmlToPdfAsync(CreateSampleBundle()));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex503.StatusCode);
        Assert.Equal(3, transientAttempts); // 1 initial + 2 retries

        var defaultOpts = new GotenbergOptions();
        Assert.Equal(
            [TimeSpan.FromMilliseconds(1500), TimeSpan.FromMilliseconds(3000), TimeSpan.FromMilliseconds(6000)],
            defaultOpts.RetryDelays);
    }

    [Fact]
    public async Task DemoFallbackPdfRendererAndInMemoryBlobStore_RoundTrip()
    {
        var fallback = new DemoFallbackPdfRenderer(NullLogger<DemoFallbackPdfRenderer>.Instance);
        var pdfBytes = await fallback.RenderHtmlToPdfAsync(CreateSampleBundle());

        var pdfText = Encoding.ASCII.GetString(pdfBytes);
        Assert.StartsWith("%PDF-1.4", pdfText);
        Assert.Contains("%%EOF", pdfText);

        var blobStore = new InMemoryDocumentBlobStore();
        var uri = await blobStore.UploadPdfAsync("samsync/doc-001/v1.pdf", pdfBytes);
        Assert.Equal("memory://generated-files/samsync/doc-001/v1.pdf", uri);

        var downloaded = await blobStore.DownloadPdfAsync(uri);
        Assert.NotNull(downloaded);
        Assert.Equal(pdfBytes, downloaded);

        Assert.True(await blobStore.DeletePdfAsync(uri));
        Assert.Null(await blobStore.DownloadPdfAsync(uri));
        await Assert.ThrowsAsync<ArgumentException>(() => blobStore.UploadPdfAsync("../escape.pdf", pdfBytes));
    }

    [Fact]
    public void AddDocumentGenerator_RegistersFallbackOrGotenbergBasedOnConfiguration()
    {
        var demoConfig = new ConfigurationBuilder().Build();
        var demoServices = new ServiceCollection();
        demoServices.AddLogging();
        demoServices.AddDocumentGenerator(demoConfig);
        using var demoSp = demoServices.BuildServiceProvider();

        Assert.IsType<DemoFallbackPdfRenderer>(demoSp.GetRequiredService<IPdfRenderer>());
        Assert.IsType<InMemoryDocumentBlobStore>(demoSp.GetRequiredService<IDocumentBlobStore>());

        var gotenbergConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PDF_RENDERER_URL"] = "http://ca-pdf-renderer-dev:3000"
            })
            .Build();
        var gotenbergServices = new ServiceCollection();
        gotenbergServices.AddLogging();
        gotenbergServices.AddDocumentGenerator(gotenbergConfig);
        using var gotenbergSp = gotenbergServices.BuildServiceProvider();

        Assert.IsType<GotenbergPdfRenderer>(gotenbergSp.GetRequiredService<IPdfRenderer>());
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }
}
