using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SamSyncOrbit.Documents;

public static class DocumentsServiceCollectionExtensions
{
    public static IServiceCollection AddDocumentGenerator(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<DocumentDataResolver>();
        services.AddSingleton(SupplierDetails.From(configuration));
        services.AddSingleton<DocumentHtmlRenderer>();

        var pdfRendererUrl = configuration["PDF_RENDERER_URL"] ?? configuration["PdfRenderer:Url"];
        if (!string.IsNullOrWhiteSpace(pdfRendererUrl))
        {
            var normalizedUrl = pdfRendererUrl.Trim().TrimEnd('/') + "/";
            services.AddSingleton(new GotenbergOptions { BaseUrl = normalizedUrl });
            services.AddHttpClient<IPdfRenderer, GotenbergPdfRenderer>(client =>
            {
                client.BaseAddress = new Uri(normalizedUrl, UriKind.Absolute);
                client.Timeout = TimeSpan.FromSeconds(60);
            });
        }
        else
        {
            services.AddSingleton<IPdfRenderer, DemoFallbackPdfRenderer>();
        }

        var storageAccountUrl = configuration["STORAGE_ACCOUNT_URL"] ?? configuration["Storage:AccountUrl"];
        if (!string.IsNullOrWhiteSpace(storageAccountUrl))
        {
            var trimmedStorageUrl = storageAccountUrl.Trim();
            services.AddSingleton<IMonitorReleaseStore>(new AzureBlobMonitorReleaseStore(trimmedStorageUrl));
            services.AddSingleton<IHelpMediaStore>(new AzureBlobHelpMediaStore(trimmedStorageUrl));
            services.AddSingleton<IDocumentBlobStore>(sp =>
                new AzureBlobDocumentStore(
                    trimmedStorageUrl,
                    sp.GetRequiredService<ILogger<AzureBlobDocumentStore>>()));
        }
        else
        {
            services.AddSingleton<IDocumentBlobStore, InMemoryDocumentBlobStore>();
            services.AddSingleton<IMonitorReleaseStore, InMemoryMonitorReleaseStore>();
            services.AddSingleton<IHelpMediaStore, NoHelpMediaStore>();
        }

        return services;
    }
}
