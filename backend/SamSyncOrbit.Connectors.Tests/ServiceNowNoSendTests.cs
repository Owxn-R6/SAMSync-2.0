using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

/// <summary>Issue #21: the adapter the apps actually get must never write to ServiceNow, or call it to try.</summary>
public sealed class ServiceNowNoSendTests
{
    private sealed class Recorder : HttpMessageHandler, IConnectorHttpClientFactory
    {
        public int Calls;
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    [Theory]
    [InlineData("Create", null)]
    [InlineData("Update", "abc123")]
    public async Task The_registered_adapter_sends_nothing(string operation, string? externalId)
    {
        var http = new Recorder();
        // Even with settings that try to switch it on
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["sendingEnabled"] = "true", ["SERVICENOW_OUTBOUND_ENABLED"] = "true" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IConnectorHttpClientFactory>(http);
        services.AddConnectorPlatform(config);
        using var provider = services.BuildServiceProvider();
        var adapter = provider.GetServices<IConnectorAdapter>().Single(a => a.PlatformType == "ServiceNow");

        var result = await adapter.PushOutboundAsync(
            new ConnectorConnectionContext(Guid.NewGuid(), "ServiceNow", "https://example.service-now.com", "OAuthClientCredentials", null, null),
            new ConnectorOutboundRequest(Guid.NewGuid(), "shared.cases", Guid.NewGuid(), operation, externalId, "{\"short_description\":\"x\"}"));

        Assert.True(result.SendingDisabled);
        Assert.False(result.Succeeded);
        Assert.Equal(0, http.Calls);
    }

    [Theory]
    [InlineData("OutgoingWebhook")]
    [InlineData("NotificationWebhook")]
    public async Task A_webhook_test_call_to_ServiceNow_is_not_made(string platform)
    {
        var http = new Recorder();
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IConnectorHttpClientFactory>(http);
        services.AddConnectorPlatform(config);
        using var provider = services.BuildServiceProvider();
        var adapter = provider.GetServices<IConnectorAdapter>().Single(a => a.PlatformType == platform);

        var result = await adapter.TestConnectionAsync(new ConnectorConnectionContext(Guid.NewGuid(), platform,
            "https://hooks.example.test", "BasicApiKey", null,
            new ConnectorCredentials(ApiKey: "https://example.service-now.com/api/x", ClientSecret: "s")));

        Assert.False(result.Succeeded);
        Assert.Contains("never sends to ServiceNow", result.Message);
        Assert.Equal(0, http.Calls);
    }
}
