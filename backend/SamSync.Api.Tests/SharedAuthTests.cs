using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData.Auth;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #32: the auth code SAMSync, the Admin API and the internal services now share (SamSyncOrbit.Auth).</summary>
public sealed class SharedAuthTests
{
    private const string SigningKey = "test-signing-key-at-least-32-chars-0123456789";

    private static IConfiguration Config(params (string Key, string? Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => s.Value)).Build();

    private static string IssueToken(IConfiguration config, Guid userId, bool rememberMe = false, int sessionVersion = 0)
    {
        var http = new DefaultHttpContext();
        SessionCookie.Issue(http, config, userId, "someone@example.test", rememberMe, sessionVersion: sessionVersion);
        return http.Response.Headers.SetCookie.ToString().Split(';')[0].Split('=', 2)[1];
    }

    [Fact]
    public void Session_cookie_reads_back_what_was_issued()
    {
        var config = Config(("AUTH_SIGNING_KEY", SigningKey));
        var id = Guid.NewGuid();

        var payload = SessionCookie.Read(IssueToken(config, id, rememberMe: true, sessionVersion: 3), config);

        Assert.NotNull(payload);
        Assert.Equal(id, payload.UserId);
        Assert.True(payload.RememberMe);
        Assert.Equal(3, payload.SessionVersion);
    }

    [Fact]
    public void Session_cookie_is_http_only_strict_and_secure_behind_https()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers["X-Forwarded-Proto"] = "https";
        SessionCookie.Issue(http, Config(("AUTH_SIGNING_KEY", SigningKey)), Guid.NewGuid(), "someone@example.test");

        var cookie = http.Response.Headers.SetCookie.ToString().ToLowerInvariant();
        Assert.StartsWith(SessionCookie.CookieName + "=", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("secure", cookie);
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("a.b.c")]
    [InlineData("!!!.???")]
    public void Session_cookie_refuses_malformed_tokens(string token)
    {
        Assert.Null(SessionCookie.Read(token, Config(("AUTH_SIGNING_KEY", SigningKey))));
    }

    [Fact]
    public void Session_cookie_refuses_a_changed_payload_or_another_key()
    {
        var config = Config(("AUTH_SIGNING_KEY", SigningKey));
        var token = IssueToken(config, Guid.NewGuid());
        var signature = token.Split('.')[1];
        var forged = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new SessionTokenPayload(Guid.NewGuid(), "admin@example.test", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()))));

        Assert.Null(SessionCookie.Read($"{forged}.{signature}", config));
        Assert.Null(SessionCookie.Read(token, Config(("AUTH_SIGNING_KEY", SigningKey + "-other"))));
    }

    [Fact]
    public void Session_cookie_refuses_an_expired_token()
    {
        var key = Encoding.UTF8.GetBytes(SigningKey);
        var body = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new SessionTokenPayload(Guid.NewGuid(), "someone@example.test", DateTimeOffset.UtcNow.AddSeconds(-1).ToUnixTimeSeconds()))));
        var token = $"{body}.{Base64Url.EncodeToString(TokenKeys.Sign(key, TokenKeys.Session, body))}";

        Assert.Null(SessionCookie.Read(token, Config(("AUTH_SIGNING_KEY", SigningKey))));
    }

    [Fact]
    public void Session_cookie_needs_a_long_signing_key()
    {
        var token = IssueToken(Config(("AUTH_SIGNING_KEY", SigningKey)), Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => SessionCookie.Read(token, Config(("AUTH_SIGNING_KEY", "too-short"))));
    }

    private static async Task<int> CsrfStatus(Func<HttpRequest, bool>? usesApiCredentials, string method, string path, string? header = null, string? bearer = null)
    {
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        http.Request.Method = method;
        http.Request.Path = path;
        if (header is not null) http.Request.Headers[CsrfHeaderMiddleware.HeaderName] = header;
        if (bearer is not null) http.Request.Headers.Authorization = $"Bearer {bearer}";
        await new CsrfHeaderMiddleware(_ => Task.CompletedTask, usesApiCredentials).InvokeAsync(http);
        return http.Response.StatusCode;
    }

    [Fact]
    public async Task Csrf_header_is_needed_on_api_writes_only()
    {
        Assert.Equal(403, await CsrfStatus(null, "POST", "/api/accounts"));
        Assert.Equal(403, await CsrfStatus(null, "DELETE", "/api/accounts/1", header: "samsync"));
        Assert.Equal(200, await CsrfStatus(null, "POST", "/api/accounts", header: CsrfHeaderMiddleware.HeaderValue));
        Assert.Equal(200, await CsrfStatus(null, "GET", "/api/accounts"));
        Assert.Equal(200, await CsrfStatus(null, "POST", "/health"));
    }

    [Fact]
    public async Task Csrf_exempts_api_credentials_only_where_the_service_says_so()
    {
        // The Admin API passes no exemption: a Bearer header there doesn't stop the cookie being used
        Assert.Equal(403, await CsrfStatus(null, "POST", "/api/users", bearer: "x"));
        Assert.Equal(200, await CsrfStatus(ApiClientAuthService.HasApiCredentials, "POST", "/api/accounts", bearer: "x"));
        Assert.Equal(403, await CsrfStatus(ApiClientAuthService.HasApiCredentials, "POST", "/api/accounts"));
    }

    [Theory]
    [InlineData("/api/auth/me", true)]
    [InlineData("/API/AUTH/CHANGE-PASSWORD", true)]
    [InlineData("/api/auth/impersonate/stop", true)]
    [InlineData("/api/accounts", false)]
    [InlineData("/api/auth/me/extra", false)]
    [InlineData("/index.html", true)]
    public void Must_change_password_allows_only_the_listed_api_paths(string path, bool allowed)
    {
        Assert.Equal(allowed, MustChangePasswordMiddleware.IsAllowed(path));
    }

    [Theory]
    [InlineData("the-key", true)]
    [InlineData("the-kez", false)]
    [InlineData("the-key-longer", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Internal_key_must_match_exactly(string? provided, bool matches)
    {
        var http = new DefaultHttpContext();
        if (provided is not null) http.Request.Headers[InternalKey.HeaderName] = provided;
        Assert.Equal(matches, InternalKey.Matches(http.Request, Encoding.UTF8.GetBytes("the-key")));
    }

    [Fact]
    public void Internal_key_is_required_in_azure()
    {
        var app = new ApplicationBuilder(new ServiceCollection().BuildServiceProvider());
        var ex = Assert.Throws<InvalidOperationException>(() => app.UseInternalKey(Config(("CONTAINER_APP_NAME", "samsync-notify"))));
        Assert.Contains(InternalKey.Setting, ex.Message);
    }

    [Fact]
    public async Task Internal_key_guards_everything_but_health()
    {
        var app = new ApplicationBuilder(new ServiceCollection().BuildServiceProvider());
        app.UseInternalKey(Config((InternalKey.Setting, " the-key ")));
        app.Run(http => { http.Response.StatusCode = 200; return Task.CompletedTask; });
        var pipeline = app.Build();

        async Task<int> Status(string path, string? key)
        {
            var http = new DefaultHttpContext();
            http.Request.Path = path;
            if (key is not null) http.Request.Headers[InternalKey.HeaderName] = key;
            await pipeline(http);
            return http.Response.StatusCode;
        }

        Assert.Equal(200, await Status("/health", null));
        Assert.Equal(401, await Status("/notify", null));
        Assert.Equal(401, await Status("/notify", "wrong"));
        Assert.Equal(200, await Status("/notify", "the-key"));
    }
}
