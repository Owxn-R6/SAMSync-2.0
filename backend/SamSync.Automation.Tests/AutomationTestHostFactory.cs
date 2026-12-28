using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;

namespace SamSync.Automation.Tests;

internal sealed class AutomationTestHostFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = $"automation-tests-{Guid.NewGuid():N}";
    private readonly string? _internalKey;
    private readonly bool _serviceNowSending;
    private readonly string? _jobKey;
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _httpHandler;

    public AutomationTestHostFactory(
        Func<HttpRequestMessage, HttpResponseMessage> httpHandler,
        string? internalKey = null,
        bool serviceNowSending = true,
        string? jobKey = null)
    {
        _jobKey = jobKey;
        _httpHandler = httpHandler;
        _internalKey = internalKey;
        _serviceNowSending = serviceNowSending;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (_jobKey is not null) builder.UseSetting("FLEXERA_JOB_KEY", _jobKey);
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            var dict = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = null,
                ["KEY_VAULT_URL"] = null,
                ["INTERNAL_SERVICE_KEY"] = _internalKey,
                ["FLEXERA_JOB_KEY"] = _jobKey
            };
            cfg.AddInMemoryCollection(dict);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<SamSyncDbContext>>();
            services.RemoveAll<SamSyncDbContext>();
            services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(_dbName));

            services.RemoveAll<IDnsResolver>();
            services.AddSingleton<IDnsResolver>(new StubPublicDnsResolver());

            services.RemoveAll<IConnectorHttpClientFactory>();
            services.AddSingleton<IConnectorHttpClientFactory>(
                new StubConnectorHttpClientFactory(new StubHttpMessageHandler(_httpHandler)));

            // The engine's send mechanics are still tested, against the stub. The app itself never turns this on (issue #21).
            // Registered last, so it replaces the real ServiceNow adapter in the registry.
            if (_serviceNowSending)
            {
                services.AddSingleton<IConnectorAdapter>(sp => new ServiceNowConnectorAdapter(
                    sp.GetRequiredService<OutboundUrlValidator>(), sp.GetRequiredService<IConnectorHttpClientFactory>(), sendingEnabled: true));
            }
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
