using System.Security.Claims;
using Admin.Api.Auth;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Signing out, a reset, a new role or turning somebody off must refuse the cookies they already had.</summary>
public sealed class SessionRevocationTests
{
    private static readonly Guid AdminId = Guid.NewGuid();
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["AUTH_SIGNING_KEY"] = "test-signing-key-at-least-32-chars-0123456789" })
        .Build();

    [Theory]
    [InlineData("logout")]
    [InlineData("reset")]
    [InlineData("role")]
    [InlineData("deactivate-then-reactivate")]
    public async Task An_old_cookie_is_refused(string change)
    {
        var dbName = $"revoke-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Config);
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddAuthentication(AdminSignedCookieAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, AdminSignedCookieAuthHandler>(AdminSignedCookieAuthHandler.SchemeName, _ => { });
        using var provider = services.BuildServiceProvider();

        using (var seed = provider.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.Users.Add(new SharedUser { Id = AdminId, FullName = "Admin", Email = "admin@example.test", AppRole = "Admin" });
            db.SaveChanges();
        }

        var issuing = new DefaultHttpContext { RequestServices = provider };
        AdminSignedCookieAuthHandler.IssueSessionCookie(issuing, Config, AdminId, "admin@example.test");
        var cookie = issuing.Response.Headers.SetCookie.ToString().Split(';')[0];

        async Task<ClaimsPrincipal?> Authenticate()
        {
            using var scope = provider.CreateScope();
            var request = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            request.Request.Headers.Cookie = cookie;
            return (await request.AuthenticateAsync(AdminSignedCookieAuthHandler.SchemeName)).Principal;
        }

        var me = await Authenticate();
        Assert.NotNull(me);

        using (var scope = provider.CreateScope())
        {
            ControllerContext context = new() { HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = me } };
            var auth = new AuthController(scope.ServiceProvider, Config) { ControllerContext = context };
            var users = new UsersController(scope.ServiceProvider, Config) { ControllerContext = context };
            UsersController.SaveUserPayload Save(string role, bool active) => new("Admin", "admin@example.test", role, null, null, null, active);

            switch (change)
            {
                case "logout": await auth.Logout(default); break;
                case "reset": await users.ResetPassword(AdminId, null, default); break;
                case "role": await users.Update(AdminId, Save("Lead", true), default); break;
                default:
                    await users.Update(AdminId, Save("Admin", false), default);
                    await users.Update(AdminId, Save("Admin", true), default);
                    break;
            }
        }

        Assert.Null(await Authenticate());
    }
}
