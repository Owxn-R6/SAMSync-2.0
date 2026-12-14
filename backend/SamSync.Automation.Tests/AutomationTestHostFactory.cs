using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;

namespace SamSync.Automation.Tests;

internal sealed class AutomationTestHostFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = $"automation-tests-{Guid.NewGuid():N}";
    private readonly string? _internalKey;
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _httpHandler;

    public AutomationTestHostFactory(
        Func<HttpRequestMessage, HttpResponseMessage> httpHandler,
        string? internalKey = null)
    {
        _httpHandler = httpHandler;
        _internalKey = internalKey;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            var dict = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = null,
                ["KEY_VAULT_URL"] = null,
                ["INTERNAL_SERVICE_KEY"] = _internalKey
            };
            cfg.AddInMemoryCollection(dict);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PlatformDbContext>>();
            services.RemoveAll<PlatformDbContext>();
            services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(_dbName));

            services.RemoveAll<IDnsResolver>();
            services.AddSingleton<IDnsResolver>(new StubPublicDnsResolver());

            services.RemoveAll<IConnectorHttpClientFactory>();
            services.AddSingleton<IConnectorHttpClientFactory>(
                new StubConnectorHttpClientFactory(new StubHttpMessageHandler(_httpHandler)));
        });
    }

    public static HttpResponseMessage JsonResponse(object payload, HttpStatusCode statusCode = HttpStatusCode.OK)
        => new(statusCode)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private sealed class StubPublicDnsResolver : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
    }

    private sealed class StubConnectorHttpClientFactory(HttpMessageHandler handler) : IConnectorHttpClientFactory
    {
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null)
            => new(handler, disposeHandler: false)
            {
                Timeout = timeout ?? TimeSpan.FromSeconds(30)
            };
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
