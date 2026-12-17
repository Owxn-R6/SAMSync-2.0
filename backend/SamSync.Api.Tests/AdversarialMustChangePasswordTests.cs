using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #12: somebody signed in with a temporary password can't use the API until they've changed it.
/// The UI already sends them to the change-password screen; these check the API holds the line on its own.
/// </summary>
public sealed class AdversarialMustChangePasswordTests
{
    private const string SigningKey = "test-signing-key-at-least-32-chars-0123456789";

    private static readonly Guid TempUserId = Guid.NewGuid();
    private static readonly Guid SettledUserId = Guid.NewGuid();
    private static readonly Guid TempAdminId = Guid.NewGuid();

    private static ServiceProvider BuildServices(out IConfiguration config)
    {
        config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AUTH_SIGNING_KEY"] = SigningKey })
            .Build();

        var dbName = $"must-change-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddSingleton<ApiClientAuthService>();
        services.AddAuthentication(SignedCookieAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SignedCookieAuthHandler>(SignedCookieAuthHandler.SchemeName, _ => { });

        var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.Users.AddRange(
            new SharedUser { Id = TempUserId, FullName = "Temp User", Email = "temp@example.test", AppRole = Roles.Consultant },
            new SharedUser { Id = SettledUserId, FullName = "Settled User", Email = "settled@example.test", AppRole = Roles.Consultant },
            new SharedUser { Id = TempAdminId, FullName = "Temp Admin", Email = "tempadmin@example.test", AppRole = Roles.Admin });
        db.LocalCredentials.AddRange(
            new SharedLocalCredential { UserId = TempUserId, PasswordHash = "x", MustChangePassword = true },
            new SharedLocalCredential { UserId = SettledUserId, PasswordHash = "x", MustChangePassword = false },
            new SharedLocalCredential { UserId = TempAdminId, PasswordHash = "x", MustChangePassword = true });
        db.SaveChanges();
        return provider;
    }

    private static async Task<ClaimsPrincipal?> Authenticate(
        ServiceProvider provider, IConfiguration config, Guid userId, Guid? impersonating = null)
    {
        var issuing = new DefaultHttpContext { RequestServices = provider };
        SignedCookieAuthHandler.IssueSessionCookie(
            issuing, config, userId, "x@example.test", false, impersonating, impersonating.HasValue ? Guid.NewGuid() : null);
        var token = issuing.Response.Headers.SetCookie.ToString().Split(';')[0].Split('=', 2)[1];

        var request = new DefaultHttpContext { RequestServices = provider };
        request.Request.Headers.Cookie = $"{SignedCookieAuthHandler.CookieName}={token}";
        var result = await request.AuthenticateAsync(SignedCookieAuthHandler.SchemeName);
        return result.Succeeded ? result.Principal : null;
    }

    /// <summary>Runs the middleware for one request and says whether it reached the next step, and what it answered.</summary>
    private static async Task<(bool PassedOn, int Status, JsonObject? Body)> RunGate(ClaimsPrincipal user, string path)
    {
        var passedOn = false;
        var gate = new MustChangePasswordMiddleware(_ =>
        {
            passedOn = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext { User = user };
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        await gate.InvokeAsync(context);

        context.Response.Body.Position = 0;
        var text = await new StreamReader(context.Response.Body).ReadToEndAsync();
        return (passedOn, context.Response.StatusCode, text.Length > 0 ? JsonNode.Parse(text)!.AsObject() : null);
    }

    [Fact]
    public async Task A_temporary_password_is_marked_on_the_session()
    {
        using var provider = BuildServices(out var config);
        var principal = await Authenticate(provider, config, TempUserId);

        Assert.NotNull(principal);
        Assert.True(principal!.HasClaim(SignedCookieAuthHandler.MustChangePasswordClaim, "true"));
    }

    [Fact]
    public async Task A_chosen_password_is_not_marked()
    {
        using var provider = BuildServices(out var config);
        var principal = await Authenticate(provider, config, SettledUserId);

        Assert.NotNull(principal);
        Assert.False(principal!.HasClaim(c => c.Type == SignedCookieAuthHandler.MustChangePasswordClaim));
    }

    [Fact]
    public async Task Changing_the_password_lifts_the_mark_on_the_same_cookie()
    {
        using var provider = BuildServices(out var config);
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var cred = await db.LocalCredentials.SingleAsync(c => c.UserId == TempUserId);
            cred.MustChangePassword = false;
            await db.SaveChangesAsync();
        }

        var principal = await Authenticate(provider, config, TempUserId);
        Assert.False(principal!.HasClaim(c => c.Type == SignedCookieAuthHandler.MustChangePasswordClaim));
    }

    [Fact]
    public async Task An_Admin_with_a_temporary_password_is_still_marked_while_viewing_as_somebody_else()
    {
        using var provider = BuildServices(out var config);
        var principal = await Authenticate(provider, config, TempAdminId, impersonating: SettledUserId);

        Assert.NotNull(principal);
        Assert.Equal(SettledUserId.ToString(), principal!.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.True(principal.HasClaim(SignedCookieAuthHandler.MustChangePasswordClaim, "true"));
    }

    [Theory]
    [InlineData("/api/accounts")]
    [InlineData("/api/accounts/acc-001")]
    [InlineData("/api/documents/doc-001")]
    [InlineData("/api/notifications")]
    [InlineData("/api/auth/impersonate")]
    [InlineData("/api/auth/me/../../accounts")]
    [InlineData("/API/ACCOUNTS")]
    public async Task Everything_else_is_refused_until_the_password_is_changed(string path)
    {
        using var provider = BuildServices(out var config);
        var principal = await Authenticate(provider, config, TempUserId);

        var (passedOn, status, body) = await RunGate(principal!, path);

        Assert.False(passedOn);
        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Equal(MustChangePasswordMiddleware.Code, (string?)body!["code"]);
        Assert.True((bool?)body["mustChangePassword"]);
    }

    [Theory]
    [InlineData("/api/health")]
    [InlineData("/api/auth/me")]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/logout")]
    [InlineData("/api/auth/change-password")]
    [InlineData("/api/auth/impersonate/stop")]
    [InlineData("/index.html")]
    public async Task Signing_out_and_changing_the_password_still_work(string path)
    {
        using var provider = BuildServices(out var config);
        var principal = await Authenticate(provider, config, TempUserId);

        var (passedOn, _, _) = await RunGate(principal!, path);
        Assert.True(passedOn);
    }

    [Fact]
    public async Task Somebody_with_their_own_password_is_not_held_up()
    {
        using var provider = BuildServices(out var config);
        var principal = await Authenticate(provider, config, SettledUserId);

        var (passedOn, _, _) = await RunGate(principal!, "/api/accounts");
        Assert.True(passedOn);
    }

    [Fact]
    public async Task Anonymous_requests_are_left_to_authorization()
    {
        var (passedOn, _, _) = await RunGate(new ClaimsPrincipal(new ClaimsIdentity()), "/api/accounts");
        Assert.True(passedOn);
    }
}
