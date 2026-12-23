using System.Buffers.Text;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>A token signed for one purpose must be refused everywhere else.</summary>
public sealed class AdversarialTokenPurposeTests
{
    private const string Key = "test-signing-key-at-least-32-chars-0123456789";
    private static readonly byte[] Master = Encoding.UTF8.GetBytes(Key);
    private static readonly string[] Purposes = [TokenKeys.Session, TokenKeys.ApiToken, TokenKeys.Handoff];

    [Fact]
    public void Each_purpose_only_verifies_its_own_signature()
    {
        foreach (var signedFor in Purposes)
        foreach (var checkedAs in Purposes)
            Assert.Equal(signedFor == checkedAs,
                TokenKeys.Verify(Master, checkedAs, "payload", TokenKeys.Sign(Master, signedFor, "payload"), acceptLegacy: false));
    }

    [Theory]
    [InlineData(TokenKeys.Session, null, true)]
    [InlineData(TokenKeys.ApiToken, null, false)]
    [InlineData(TokenKeys.Handoff, null, false)]
    [InlineData("legacy", null, false)]    // signed the old way: refused by default
    [InlineData("legacy", "false", false)]
    [InlineData("legacy", "true", true)]   // accepted only while the setting is on
    [InlineData("legacy", " TRUE ", true)]
    public async Task The_session_cookie_must_be_signed_as_a_session(string signedAs, string? acceptLegacy, bool accepted)
    {
        var userId = Guid.NewGuid();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AUTH_SIGNING_KEY"] = Key,
            [TokenKeys.AcceptLegacySetting] = acceptLegacy,
        }).Build();
        var dbName = $"purpose-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddSingleton<ApiClientAuthService>();
        services.AddAuthentication(SignedCookieAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SignedCookieAuthHandler>(SignedCookieAuthHandler.SchemeName, _ => { });
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.Users.Add(new SharedUser { Id = userId, FullName = "Consultant", Email = "c@example.test", AppRole = Roles.Consultant });
        db.SaveChanges();

        var expires = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var body = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($$"""{"UserId":"{{userId}}","Email":"c@example.test","ExpiresAtUnix":{{expires}}}"""));
        var signature = signedAs == "legacy"
            ? System.Security.Cryptography.HMACSHA256.HashData(Master, Encoding.UTF8.GetBytes(body))
            : TokenKeys.Sign(Master, signedAs, body);

        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Headers.Cookie = $"{SignedCookieAuthHandler.CookieName}={body}.{Base64Url.EncodeToString(signature)}";
        Assert.Equal(accepted, (await http.AuthenticateAsync(SignedCookieAuthHandler.SchemeName)).Succeeded);
    }

    [Theory]
    [InlineData(TokenKeys.Handoff, true)]
    [InlineData(TokenKeys.Session, false)]
    [InlineData(TokenKeys.ApiToken, false)]
    public void The_handoff_token_must_be_signed_as_a_handoff(string signedAs, bool accepted)
    {
        var payload = new ImpersonationHandoffPayload("n", Guid.NewGuid(), Guid.NewGuid(), "samsync", Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds());
        var body = ImpersonationHandoffTokens.CreateToken(Key, payload).Split('.')[0];
        var token = $"{body}.{Base64Url.EncodeToString(TokenKeys.Sign(Master, signedAs, body))}";
        Assert.Equal(accepted, ImpersonationHandoffTokens.TryValidateToken(Key, token, "samsync", out _, acceptLegacy: false));
    }

    [Theory]
    [InlineData(TokenKeys.ApiToken, true)]
    [InlineData(TokenKeys.Session, false)]
    [InlineData(TokenKeys.Handoff, false)]
    public async Task The_API_token_must_be_signed_as_an_API_token(string signedAs, bool accepted)
    {
        var client = new SharedApiClient { Id = Guid.NewGuid(), ClientId = "sam_cli_test", Name = "t", IsActive = true };
        var dbName = $"purpose-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AUTH_SIGNING_KEY"] = Key, [TokenKeys.AcceptLegacySetting] = "false" }).Build());
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddSingleton<ApiClientAuthService>();
        using var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.ApiClients.Add(client);
            db.SaveChanges();
        }

        var auth = provider.GetRequiredService<ApiClientAuthService>();
        var body = auth.IssueAccessToken(client, out _).Split('.')[1];
        var token = $"v1.{body}.{Base64Url.EncodeToString(TokenKeys.Sign(Master, signedAs, body))}";
        Assert.Equal(accepted, await auth.ValidateBearerTokenAsync(token, null) is not null);
    }
}

public sealed class SigningKeyStartupTests
{
    [Theory]
    [InlineData("Production", null)]
    [InlineData("Development", "ca-samsync-api-dev")] // the deployed dev environment
    public void A_deployed_API_will_not_start_without_a_signing_key(string environment, string? containerApp)
    {
        using var app = new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting(WebHostDefaults.EnvironmentKey, environment);
            b.UseSetting("CONTAINER_APP_NAME", containerApp);
            // #218 refuses to start a deployed API with no database before this check runs, so give it one (never connected to)
            b.UseSetting("ConnectionStrings:Default", "Host=db.invalid;Database=x;Username=x;Password=x");
        });
        Assert.Contains("AUTH_SIGNING_KEY", Assert.ThrowsAny<Exception>(() => app.CreateClient()).ToString());
    }
}
