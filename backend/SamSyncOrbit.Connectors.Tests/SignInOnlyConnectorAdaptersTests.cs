using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class SignInOnlyConnectorAdaptersTests
{
    private static readonly OutboundUrlValidator Validator = new(new PublicStubDnsResolver(), new ConfigurationBuilder().Build());

    private static ConnectorConnectionContext Xensam(string baseUrl = "https://customerapi.xupervisor.com:444", string? apiKey = "test-key")
        => new(Guid.NewGuid(), "Xensam", baseUrl, "BasicApiKey", null, new ConnectorCredentials(Username: "api@example.com", Password: "test-password", ApiKey: apiKey));

    [Fact]
    public async Task Cco_signs_in_at_the_saved_token_address_and_says_nothing_is_read()
    {
        var asked = new List<string>();
        var adapter = new FlexeraCcoConnectorAdapter(Validator, new Factory(req =>
        {
            asked.Add(req.RequestUri!.ToString());
            return Json("""{"access_token":"t","expires_in":3600}""");
        }));
        var ctx = new ConnectorConnectionContext(Guid.NewGuid(), "FlexeraCCO", "https://api.flexera.eu", "OAuthClientCredentials", "1",
            new ConnectorCredentials(ClientId: "id", ClientSecret: "test-secret", TokenUrl: "https://login.flexera.eu/oidc/token"));

        var result = await adapter.TestConnectionAsync(ctx);

        Assert.True(result.Succeeded, result.Message);
        Assert.Contains("Nothing is read", result.Message);
        Assert.Equal(["https://login.flexera.eu/oidc/token"], asked);
        Assert.False((await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("costs"))).Succeeded);
    }

    [Fact]
    public async Task Cco_without_a_sign_in_fails()
    {
        var adapter = new FlexeraCcoConnectorAdapter(Validator, new Factory(_ => Json("{}")));
        var result = await adapter.TestConnectionAsync(new ConnectorConnectionContext(Guid.NewGuid(), "FlexeraCCO", "https://api.flexera.eu", "OAuthClientCredentials", "1", null));
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Xensam_swaps_the_account_and_key_for_a_session()
    {
        var adapter = new XensamConnectorAdapter(Validator, new Factory(req =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("https://customerapi.xupervisor.com:444/api/v2/user/session", req.RequestUri!.ToString());
            Assert.Equal("test-key", Assert.Single(req.Headers.GetValues("X-DreamFactory-API-Key")));
            Assert.Null(req.Headers.Authorization);
            return Json("""{"session_token":"s"}""");
        }));
        var result = await adapter.TestConnectionAsync(Xensam());
        Assert.True(result.Succeeded, result.Message);
    }

    [Fact]
    public async Task Xensam_needs_its_key_and_a_real_session()
    {
        var web = new XensamConnectorAdapter(Validator, new Factory(_ => Json("<html></html>")));
        Assert.Contains("API key", (await web.TestConnectionAsync(Xensam(apiKey: null))).Message);
        Assert.False((await web.TestConnectionAsync(Xensam())).Succeeded);
    }

    [Fact]
    public async Task Xensam_never_repeats_the_password_or_key_in_an_error()
    {
        var adapter = new XensamConnectorAdapter(Validator, new Factory(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("bad test-password test-key") }));
        var result = await adapter.TestConnectionAsync(Xensam());
        Assert.False(result.Succeeded);
        Assert.Equal(401, result.HttpStatusCode);
        Assert.DoesNotContain("test-password", result.Message);
        Assert.DoesNotContain("test-key", result.Message);
    }

    [Theory]
    [InlineData("http://customerapi.xupervisor.com")]
    [InlineData("https://127.0.0.1")]
    public async Task Xensam_blocks_an_address_that_is_not_allowed(string baseUrl)
    {
        var adapter = new XensamConnectorAdapter(Validator, new Factory(_ => throw new InvalidOperationException("must not be called")));
        var result = await adapter.TestConnectionAsync(Xensam(baseUrl));
        Assert.False(result.Succeeded);
        Assert.True(result.BlockedBySsrf);
    }

    [Fact]
    public void Both_are_registered()
    {
        var config = new ConfigurationBuilder().Build();
        using var services = new ServiceCollection().AddConnectorPlatform(config).BuildServiceProvider();
        var registry = services.GetRequiredService<IConnectorAdapterRegistry>();
        Assert.IsType<FlexeraCcoConnectorAdapter>(registry.Resolve("FlexeraCCO"));
        Assert.IsType<XensamConnectorAdapter>(registry.Resolve("Xensam"));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class PublicStubDnsResolver : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default) => Task.FromResult(new[] { IPAddress.Parse("198.51.100.25") });
    }

    private sealed class Factory(Func<HttpRequestMessage, HttpResponseMessage> responder) : IConnectorHttpClientFactory
    {
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null) => new(new Handler(responder));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(responder(request));
    }
}
