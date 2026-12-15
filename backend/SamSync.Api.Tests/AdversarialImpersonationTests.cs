using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #13: impersonation must not hide the real Admin, and an Admin may not impersonate another Admin.</summary>
public sealed class AdversarialImpersonationTests
{
    private const string SigningKey = "test-signing-key-at-least-32-chars-0123456789";

    private static readonly Guid AdminId = Guid.NewGuid();
    private static readonly Guid OtherAdminId = Guid.NewGuid();
    private static readonly Guid ConsultantId = Guid.NewGuid();

    private static ServiceProvider BuildServices(out IConfiguration config)
    {
        config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AUTH_SIGNING_KEY"] = SigningKey })
            .Build();

        var dbName = $"impersonation-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddHttpContextAccessor();
        services.AddSingleton<ImpersonationAuditInterceptor>();
        services.AddDbContext<PlatformDbContext>((sp, o) => o
            .UseInMemoryDatabase(dbName)
            .AddInterceptors(sp.GetRequiredService<ImpersonationAuditInterceptor>()));
        services.AddSingleton<ApiClientAuthService>();
        services.AddAuthentication(SignedCookieAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SignedCookieAuthHandler>(SignedCookieAuthHandler.SchemeName, _ => { });

        var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.Users.AddRange(
            new SharedUser { Id = AdminId, FullName = "Real Admin", Email = "admin@example.test", AppRole = Roles.Admin },
            new SharedUser { Id = OtherAdminId, FullName = "Other Admin", Email = "admin2@example.test", AppRole = Roles.Admin },
            new SharedUser { Id = ConsultantId, FullName = "Consultant", Email = "consultant@example.test", AppRole = Roles.Consultant });
        db.SaveChanges();
        return provider;
    }

    /// <summary>Signs a session cookie the same way the API does, then authenticates a request that carries it.</summary>
    private static async Task<ClaimsPrincipal?> AuthenticateImpersonating(ServiceProvider provider, IConfiguration config, Guid targetId)
    {
        var issuing = new DefaultHttpContext { RequestServices = provider };
        SignedCookieAuthHandler.IssueSessionCookie(issuing, config, AdminId, "admin@example.test", false, targetId, Guid.NewGuid());
        var setCookie = issuing.Response.Headers.SetCookie.ToString();
        var token = setCookie.Split(';')[0].Split('=', 2)[1];

        var request = new DefaultHttpContext { RequestServices = provider };
        request.Request.Headers.Cookie = $"{SignedCookieAuthHandler.CookieName}={token}";
        var result = await request.AuthenticateAsync(SignedCookieAuthHandler.SchemeName);
        return result.Succeeded ? result.Principal : null;
    }

    [Fact]
    public async Task Admin_impersonating_a_consultant_acts_as_the_consultant()
    {
        using var provider = BuildServices(out var config);
        var principal = await AuthenticateImpersonating(provider, config, ConsultantId);

        Assert.NotNull(principal);
        Assert.Equal(ConsultantId.ToString(), principal!.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal(AdminId.ToString(), principal.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByUserIdClaim));
    }

    [Fact]
    public async Task Admin_to_Admin_impersonation_is_not_honoured()
    {
        using var provider = BuildServices(out var config);
        var principal = await AuthenticateImpersonating(provider, config, OtherAdminId);

        Assert.NotNull(principal);
        Assert.Equal(AdminId.ToString(), principal!.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Null(principal.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByUserIdClaim));
    }

    [Fact]
    public async Task Audit_rows_written_while_impersonating_name_the_real_Admin()
    {
        using var provider = BuildServices(out var config);
        var principal = await AuthenticateImpersonating(provider, config, ConsultantId);

        var accessor = provider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = principal! };

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            // A controller writes the row the usual way, using the session's NameIdentifier (the impersonated user).
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = ConsultantId,
                Action = "CaseUpdated",
                DiffJson = """{"field":"priority"}""",
            });
            await db.SaveChangesAsync();
        }

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            var row = await db.AuditLogs.SingleAsync();
            Assert.Equal(AdminId, row.ActorUserId);
            var diff = JsonNode.Parse(row.DiffJson)!.AsObject();
            Assert.Equal(ConsultantId.ToString(), (string?)diff["impersonatedUserId"]);
            Assert.Equal("priority", (string?)diff["field"]);
        }
    }

    [Fact]
    public async Task Audit_rows_are_unchanged_without_impersonation()
    {
        using var provider = BuildServices(out _);
        var accessor = provider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, ConsultantId.ToString())], "test")),
        };

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.AuditLogs.Add(new SharedAuditLog { Id = Guid.NewGuid(), ActorUserId = ConsultantId, Action = "CaseUpdated", DiffJson = "{}" });
        await db.SaveChangesAsync();

        var row = await db.AuditLogs.SingleAsync();
        Assert.Equal(ConsultantId, row.ActorUserId);
        Assert.Equal("{}", row.DiffJson);
    }
}
