using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

public sealed class SowApprovalSettingsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string _role = Roles.Admin;
    private readonly string _liveName = $"sow-approval-{Guid.NewGuid():N}";

    private PlatformDbContext Db() => new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(_liveName).Options);

    private HttpClient Client(string role = Roles.Admin)
    {
        _role = role;
        var liveName = _liveName;
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
            builder.ConfigureTestServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) || d.ServiceType == typeof(PlatformDbContext)
                             || d.ServiceType == typeof(DemoDatabase)
                             || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(PlatformDbContext)))).ToList())
                    services.Remove(d);
                services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(liveName));
                services.AddTransient<RoleAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(RoleAuthHandler);
                });
            });
        }).CreateBrowserClient();
    }

    [Theory]
    [InlineData(Roles.Lead)]
    [InlineData(Roles.Consultant)]
    [InlineData(Roles.Cjt)]
    [InlineData(Roles.ReadOnly)]
    public async Task Only_admins_can_read_or_change_sow_approval_settings(string role)
    {
        var client = Client(role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/sow-approval")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/sow-approval", new { requireApprovalForFinal = true, designatedApproverUserIds = Array.Empty<Guid>() })).StatusCode);
    }

    [Fact]
    public async Task Defaults_off_rejects_non_lead_admin_or_unknown_ids_and_saves_with_audit()
    {
        var adminId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var consultantId = Guid.NewGuid();
        var inactiveLeadId = Guid.NewGuid();
        var archivedLeadId = Guid.NewGuid();
        await using (var db = Db())
        {
            db.Users.AddRange(
                new SharedUser { Id = adminId, FullName = "Admin User", Email = "admin@example.test", AppRole = Roles.Admin, IsActive = true },
                new SharedUser { Id = leadId, FullName = "Lead User", Email = "lead@example.test", AppRole = Roles.Lead, IsActive = true },
                new SharedUser { Id = consultantId, FullName = "Consultant User", Email = "cons@example.test", AppRole = Roles.Consultant, IsActive = true },
                new SharedUser { Id = inactiveLeadId, FullName = "Inactive Lead", Email = "inactive@example.test", AppRole = Roles.Lead, IsActive = false },
                new SharedUser { Id = archivedLeadId, FullName = "Archived Lead", Email = "archived@example.test", AppRole = Roles.Lead, IsActive = true, ArchivedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        var client = Client();
        var initial = await client.GetFromJsonAsync<JsonObject>("/api/sow-approval");
        Assert.True((bool?)initial!["available"]);
        Assert.False((bool?)initial["requireApprovalForFinal"]);
        Assert.Empty(initial["designatedApproverUserIds"]!.AsArray());
        Assert.Equal(2, initial["eligibleApprovers"]!.AsArray().Count);

        foreach (var badId in new[] { consultantId, inactiveLeadId, archivedLeadId, Guid.NewGuid() })
        {
            var badRes = await client.PutAsJsonAsync("/api/sow-approval", new { requireApprovalForFinal = true, designatedApproverUserIds = new[] { badId } });
            Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);
        }

        var saveRes = await client.PutAsJsonAsync("/api/sow-approval", new { requireApprovalForFinal = true, designatedApproverUserIds = new[] { leadId, adminId } });
        Assert.Equal(HttpStatusCode.OK, saveRes.StatusCode);

        var reloaded = await client.GetFromJsonAsync<JsonObject>("/api/sow-approval");
        Assert.True((bool?)reloaded!["requireApprovalForFinal"]);
        Assert.Equal(2, reloaded["designatedApproverUserIds"]!.AsArray().Count);

        await using (var db = Db())
        {
            var saved = await SowApprovalSettings.ReadAsync(db, default);
            Assert.True(saved.RequireApprovalForFinal);
            Assert.Equal(2, saved.DesignatedApproverUserIds.Count);
            Assert.Contains(db.AuditLogs, a => a.Action == "SowApprovalSettingsChanged");
        }
    }

    private sealed class RoleAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()),
                new Claim(ClaimTypes.Name, "Test Admin"),
                new Claim(ClaimTypes.Role, _role),
            ], AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }
}
