using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

/// <summary>OAuth authorization-code sign-in (auth mode OAuthAuthorizationCode) for ServiceNow.</summary>
public sealed class ServiceNowSignInTests
{
    private const string BaseUrl = "https://demo.service-now.com";
    private const string RedirectUri = "https://admin.example/";

    private static ServiceNowConnectorAdapter Adapter(Handler handler)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        return new ServiceNowConnectorAdapter(new OutboundUrlValidator(new StubDns(), cfg), new Factory(handler));
    }

    private static ConnectorConnectionContext Ctx(ConnectorCredentials? creds)
        => new(Guid.NewGuid(), "ServiceNow", BaseUrl, "OAuthAuthorizationCode", null, creds);

    [Fact]
    public async Task Exchange_SendsAuthorizationCodeGrantWithRedirectUri_AndReturnsOnlyTheRefreshToken()
    {
        var handler = new Handler(_ => Json(new { access_token = "at-1", refresh_token = "rt-1", expires_in = 1800 }));
        var adapter = Adapter(handler);

        var result = await adapter.ExchangeAuthorizationCodeAsync(
            Ctx(new ConnectorCredentials(ClientId: "cid", ClientSecret: "csecret")), "one-time-code", RedirectUri);

        Assert.True(result.Succeeded);
        Assert.Equal("rt-1", result.RefreshToken);
        Assert.DoesNotContain("at-1", result.Message);
        var (uri, body) = Assert.Single(handler.Requests);
        Assert.Equal("/oauth_token.do", uri.AbsolutePath);
        var form = ParseForm(body);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal("one-time-code", form["code"]);
        Assert.Equal(RedirectUri, form["redirect_uri"]);
        Assert.Equal("cid", form["client_id"]);
    }

    [Fact]
    public async Task Exchange_FailsWhenNoRefreshTokenIsReturned()
    {
        var adapter = Adapter(new Handler(_ => Json(new { access_token = "at-1" })));

        var result = await adapter.ExchangeAuthorizationCodeAsync(
            Ctx(new ConnectorCredentials(ClientId: "cid", ClientSecret: "csecret")), "code", RedirectUri);

        Assert.False(result.Succeeded);
        Assert.Null(result.RefreshToken);
    }

    [Fact]
    public async Task Exchange_ErrorNeverEchoesTheCodeOrSecret()
    {
        var adapter = Adapter(new Handler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":"invalid_grant","detail":"code one-time-code-xyz for csecret-123 rejected"}""", Encoding.UTF8, "application/json")
        }));

        var result = await adapter.ExchangeAuthorizationCodeAsync(
            Ctx(new ConnectorCredentials(ClientId: "cid", ClientSecret: "csecret-123")), "one-time-code-xyz", RedirectUri);

        Assert.False(result.Succeeded);
        Assert.DoesNotContain("one-time-code-xyz", result.Message);
        Assert.DoesNotContain("csecret-123", result.Message);
    }

    [Fact]
    public async Task Poll_UsesRefreshTokenGrant_SendsBearer_AndReportsARotatedRefreshToken()
    {
        string? rotated = null;
        var handler = new Handler(req => req.RequestUri!.AbsolutePath == "/oauth_token.do"
            ? Json(new { access_token = "at-2", refresh_token = "rt-new" })
            : Json(new { result = Array.Empty<object>() }));
        var adapter = Adapter(handler);
        var ctx = Ctx(new ConnectorCredentials(ClientId: "cid", ClientSecret: "csecret", RefreshToken: "rt-old"))
            with
            {
                OnRefreshTokenRotated = (token, _) =>
                {
                    rotated = token;
                    return Task.CompletedTask;
                }
            };

        var poll = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest("accounts"));

        Assert.True(poll.Succeeded, poll.Message);
        var form = ParseForm(handler.Requests[0].Body);
        Assert.Equal("refresh_token", form["grant_type"]);
        Assert.Equal("rt-old", form["refresh_token"]);
        Assert.Equal("Bearer at-2", handler.AuthHeaders[1]);
        Assert.Equal("rt-new", rotated);
    }

    [Fact]
    public async Task Poll_WithoutSignIn_FailsWithoutCallingThePlatform()
    {
        var handler = new Handler(_ => Json(new { }));
        var adapter = Adapter(handler);

        var poll = await adapter.PollDatasetAsync(
            Ctx(new ConnectorCredentials(ClientId: "cid", ClientSecret: "csecret")), new ConnectorPollRequest("accounts"));

        Assert.False(poll.Succeeded);
        Assert.Contains("Sign in", poll.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Poll_WhenRefreshIsRejected_AsksForANewSignIn_AndHidesTheRefreshToken()
    {
        var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("""{"error":"invalid_grant","token":"rt-secret-old"}""", Encoding.UTF8, "application/json")
        });
        var adapter = Adapter(handler);

        var poll = await adapter.PollDatasetAsync(
            Ctx(new ConnectorCredentials(ClientId: "cid", ClientSecret: "csecret", RefreshToken: "rt-secret-old")),
            new ConnectorPollRequest("accounts"));

        Assert.False(poll.Succeeded);
        Assert.Contains("sign in again", poll.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rt-secret-old", poll.Message);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void RefreshToken_CountsAsStoredCredentials_ButIsNeverShownAsTheHint()
    {
        var meta = ConnectorSecretMetadataBuilder.Build(new ConnectorCredentials(RefreshToken: "rt-only-secret"));
        Assert.True(meta.HasCredentials);
        Assert.Null(meta.SecretHint);
    }

    private static Dictionary<string, string> ParseForm(string body)
        => body.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0].Replace('+', ' ')), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
    };

    private sealed class StubDns : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(new[] { IPAddress.Parse("198.51.100.25") });
    }

    private sealed class Factory(Handler handler) : IConnectorHttpClientFactory
    {
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null)
            => new(handler, disposeHandler: false) { Timeout = timeout ?? TimeSpan.FromSeconds(10) };
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(Uri Uri, string Body)> Requests { get; } = [];
        public List<string?> AuthHeaders { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri!, body));
            AuthHeaders.Add(request.Headers.Authorization?.ToString());
            return responder(request);
        }
    }
}
