using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #595: Admins manage shared email draft templates with validation and audit logging.</summary>
public sealed class EmailTemplatesTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string _role = "Admin";
    private readonly string _dbName = $"et-{Guid.NewGuid():N}";

    private PlatformDbContext Db() => new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(_dbName).Options);

    private HttpClient DbClient(string role = "Admin")
    {
        _role = role;
        var dbName = _dbName;
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
            builder.ConfigureTestServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) || d.ServiceType == typeof(PlatformDbContext)
                             || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(PlatformDbContext)))).ToList())
                    services.Remove(d);
                services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
                services.AddTransient<RoleAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(RoleAuthHandler);
                });
            });
        }).CreateBrowserClient();
    }

    [Theory]
    [InlineData("Lead")]
    [InlineData("Consultant")]
    [InlineData("Support")]
    [InlineData("CJT")]
    [InlineData("ReadOnly")]
    public async Task Only_admins_can_read_or_change_email_templates(string role)
    {
        var client = DbClient(role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/email-templates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/email-templates", new { name = "N", category = "Incident", subject = "S", body = "B" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync($"/api/email-templates/{Guid.NewGuid()}", new { name = "N", category = "Incident", subject = "S", body = "B" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/email-templates/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Admins_create_update_toggle_and_delete_templates_with_validation_and_audit()
    {
        var client = DbClient();

        // Validation rejects empty fields, over-length fields and unknown categories
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/email-templates", new { name = " ", category = "Incident", subject = "S", body = "B" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/email-templates", new { name = "N", category = "Other", subject = "S", body = "B" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/email-templates", new { name = "N", category = "Incident", subject = "", body = "B" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/email-templates", new { name = "N", category = "Incident", subject = "S", body = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/email-templates", new { name = new string('a', SamEmailTemplate.MaxNameLength + 1), category = "Incident", subject = "S", body = "B" })).StatusCode);

        // Create
        var created = await client.PostAsJsonAsync("/api/email-templates", new
        {
            name = "  Major incident notice  ",
            category = "Incident",
            subject = "[Incident] {{platform}} for {{customerName}}",
            body = "Hi {{contactName}},\nUpdate for {{date}}.",
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var createdJson = (await created.Content.ReadFromJsonAsync<JsonObject>())!;
        var id = Guid.Parse((string)createdJson["id"]!);
        Assert.Equal("Major incident notice", (string?)createdJson["name"]);

        // Read back
        var list = (await client.GetFromJsonAsync<JsonArray>("/api/email-templates"))!;
        Assert.Single(list);
        Assert.Equal("Incident", (string?)list[0]!["category"]);

        // Update & deactivate
        var updated = await client.PutAsJsonAsync($"/api/email-templates/{id}", new
        {
            name = "Updated notice",
            category = "Maintenance",
            subject = "Planned work for {{customerName}}",
            body = "Maintenance on {{date}}.",
            isActive = false,
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var updatedJson = (await updated.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(("Updated notice", "Maintenance", false), ((string?)updatedJson["name"], (string?)updatedJson["category"], (bool)updatedJson["isActive"]!));

        // 404 on missing id
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/email-templates/{Guid.NewGuid()}", new { name = "X", category = "Incident", subject = "S", body = "B" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/email-templates/{Guid.NewGuid()}")).StatusCode);

        // Delete
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/email-templates/{id}")).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<JsonArray>("/api/email-templates"))!);

        await using var db = Db();
        Assert.Equal(
            ["EmailTemplateCreated", "EmailTemplateUpdated", "EmailTemplateDeleted"],
            await db.AuditLogs.OrderBy(a => a.OccurredAt).Select(a => a.Action).ToListAsync());
    }

    [Fact]
    public async Task Demo_mode_without_database_serves_seeded_templates_and_supports_crud()
    {
        var client = factory.CreateBrowserClient();
        var list = (await client.GetFromJsonAsync<JsonArray>("/api/email-templates"))!;
        Assert.Equal(4, list.Count);

        var created = await client.PostAsJsonAsync("/api/email-templates", new
        {
            name = "Demo template",
            category = "ServiceUpdate",
            subject = "Update for {{customerName}}",
            body = "Hello {{contactName}}",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (string)(await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/email-templates/{id}")).StatusCode);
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
