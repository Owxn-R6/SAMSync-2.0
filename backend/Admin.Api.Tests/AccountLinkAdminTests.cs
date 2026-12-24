using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #148: the admin console's set-your-password and reset links when no email is set up.</summary>
public sealed class AccountLinkAdminTests
{
    private static readonly Guid AdminId = Guid.NewGuid();
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["SAMSYNC_SITE_URL"] = "https://sync.example.test" })
        .Build();

    private static (ServiceProvider Provider, UsersController Users, PlatformDbContext Db) Setup()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Config);
        var name = $"links-{Guid.NewGuid():N}";
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(name));
        var provider = services.BuildServiceProvider();
        var db = provider.GetRequiredService<PlatformDbContext>();
        db.Users.Add(new SharedUser { Id = AdminId, FullName = "Admin", Email = "admin@example.test", AppRole = "Admin" });
        db.SaveChanges();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, AdminId.ToString())], "test"));
        var users = new UsersController(provider, Config)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = provider, User = user } },
        };
        return (provider, users, db);
    }

    private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public void Only_Admins_can_send_links()
    {
        var policy = typeof(UsersController).GetCustomAttribute<AuthorizeAttribute>()?.Policy;
        Assert.Equal(AdminPolicies.AdminOnly, policy);
    }

    [Fact]
    public async Task Without_email_the_Admin_gets_the_link_to_pass_on()
    {
        var (provider, users, db) = Setup();
        await using var _ = provider;
        var person = new SharedUser { Id = Guid.NewGuid(), FullName = "Alex", Email = "alex@example.test", AppRole = "CJT" };
        db.Users.Add(person);
        db.LocalCredentials.Add(new SharedLocalCredential { UserId = person.Id, PasswordHash = "x", LastLoginAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var versionBefore = person.SessionVersion;

        var body = Json(Assert.IsType<OkObjectResult>(await users.SendResetLink(person.Id, default)).Value);

        Assert.False(body.GetProperty("sent").GetBoolean());
        Assert.False(body.GetProperty("emailConnected").GetBoolean());
        Assert.Equal("reset", body.GetProperty("purpose").GetString());
        var link = body.GetProperty("link").GetString()!;
        Assert.StartsWith("https://sync.example.test/set-password#token=", link);
        Assert.Equal(AccountLinks.Hash(link.Split("#token=")[1]), (await db.PasswordLinks.SingleAsync()).TokenHash);
        // Nothing changes until they use it: same password, same sessions
        Assert.Equal("x", (await db.LocalCredentials.SingleAsync(c => c.UserId == person.Id)).PasswordHash);
        Assert.Equal(versionBefore, (await db.Users.SingleAsync(u => u.Id == person.Id)).SessionVersion);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "PasswordLinkEmailFailed" && a.ActorUserId == AdminId));
    }

    [Fact]
    public async Task Someone_who_never_signed_in_gets_a_set_your_password_link()
    {
        var (provider, users, db) = Setup();
        await using var _ = provider;
        var person = new SharedUser { Id = Guid.NewGuid(), FullName = "New", Email = "new@example.test", AppRole = "Consultant" };
        db.Users.Add(person);
        await db.SaveChangesAsync();

        var body = Json(Assert.IsType<OkObjectResult>(await users.SendResetLink(person.Id, default)).Value);
        Assert.Equal("invite", body.GetProperty("purpose").GetString());
    }

    [Fact]
    public async Task Switched_off_and_retired_accounts_get_no_link()
    {
        var (provider, users, db) = Setup();
        await using var _ = provider;
        var off = new SharedUser { Id = Guid.NewGuid(), FullName = "Off", Email = "off@example.test", AppRole = "Lead", IsActive = false };
        var retired = new SharedUser { Id = Guid.NewGuid(), FullName = "Gone", Email = "gone@example.test", AppRole = "Lead", ArchivedAt = DateTimeOffset.UtcNow };
        db.Users.AddRange(off, retired);
        await db.SaveChangesAsync();

        Assert.IsType<BadRequestObjectResult>(await users.SendResetLink(off.Id, default));
        Assert.IsType<NotFoundObjectResult>(await users.SendResetLink(retired.Id, default));
        Assert.Empty(await db.PasswordLinks.ToListAsync());
    }

    [Fact]
    public async Task A_new_user_gets_an_invite_link()
    {
        var (provider, users, db) = Setup();
        await using var _ = provider;

        var created = Assert.IsType<CreatedResult>(await users.Create(
            new UsersController.SaveUserPayload("Sam New", "sam.new@example.test", "Support", null, null, null), default));
        var invite = Json(created.Value).GetProperty("invite");

        Assert.False(invite.GetProperty("sent").GetBoolean());
        Assert.StartsWith("https://sync.example.test/set-password#token=", invite.GetProperty("link").GetString());
        var link = await db.PasswordLinks.SingleAsync();
        Assert.Equal(AccountLinks.Invite, link.Purpose);
        Assert.Equal(TimeSpan.FromHours(72), link.ExpiresAt - link.CreatedAt);
    }
}
