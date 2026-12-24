using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #138: only Admins (people, not API clients) build mailing lists; Sync itself never sends them.</summary>
public sealed class MailingListPermissionTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private async Task<bool> Allowed(ClaimsPrincipal user)
        => (await factory.Services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, AuthorizationPolicies.MailingListsExport)).Succeeded;

    [Fact]
    public async Task Only_an_admin_person_may_build_a_mailing_list()
    {
        foreach (var role in Roles.All)
            Assert.Equal(role == Roles.Admin, await Allowed(new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"))));
        Assert.False(await Allowed(new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, Roles.Admin),
            new Claim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient),
            new Claim(ApiClientAuthService.ScopeClaim, "accounts:read"),
        ], "test"))));
    }

    [Fact]
    public void Lists_need_the_policy_and_only_unsubscribe_is_open_to_anyone()
    {
        var methods = typeof(MailingListController).GetMethods().Where(m => m.GetCustomAttributes(typeof(HttpPostAttribute), false).Length > 0).ToList();
        Assert.Equal(3, methods.Count);
        foreach (var m in methods)
        {
            var open = m.GetCustomAttributes(typeof(AllowAnonymousAttribute), false).Length > 0;
            Assert.Equal(m.Name == nameof(MailingListController.Unsubscribe), open);
            if (!open) Assert.Equal(AuthorizationPolicies.MailingListsExport, ((AuthorizeAttribute)m.GetCustomAttributes(typeof(AuthorizeAttribute), false).Single()).Policy);
        }
    }

    [Fact]
    public void The_mailer_never_sends_email_itself()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        var source = File.ReadAllText(Path.Combine(dir!.FullName, "backend", "SamSync.Api", "Controllers", "MailingListController.cs"));
        foreach (var sending in new[] { "SendEmailAsync", "SendLinkAsync", "SmtpClient", "NotifyEngineClient", "account-email", "Outbox", "HttpClient" })
            Assert.DoesNotContain(sending, source);
    }
}

[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class MailingListTests
{
    private const string AdminEmail = "admin@example.test";

    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);

    private static int Status(IActionResult r) => r is ObjectResult o ? o.StatusCode ?? 200 : 0;

    private static MailingListController Api(PlatformDbContext db, bool demo = false, string? signingKey = "test-signing-key-that-is-at-least-32-chars")
    {
        var services = new ServiceCollection().AddSingleton(db);
        if (demo)
        {
            var mode = new ActiveDataMode();
            mode.Set(DataModes.Demo);
            services.AddSingleton(mode);
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AUTH_SIGNING_KEY"] = signingKey, ["SAMSYNC_SITE_URL"] = "https://sync.example.test",
        }).Build();
        return new MailingListController(services.BuildServiceProvider(), config)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, AdminEmail), new Claim(ClaimTypes.Role, Roles.Admin)], "test")) },
            },
        };
    }

    private static string Token(JsonElement export) => export.GetProperty("unsubscribeUrl").GetString()!.Split("#t=")[1];

    [Fact]
    public Task Lists_exclude_suppressed_and_unsubscribe_works_in_memory()
        => Scenario(new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"mailer-{Guid.NewGuid():N}").Options));

    [Fact]
    public async Task Lists_exclude_suppressed_and_unsubscribe_works_on_real_postgres_and_script_114_runs_twice()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            // The script's table, not EF's, so its checks are what the test runs against
            await Execute(connection, "DROP TABLE shared.contact_suppressions");
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
            var script = await File.ReadAllTextAsync(Path.Combine(dir!.FullName, "db", "114_contact_suppressions.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            await Scenario(db);
            await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, "INSERT INTO shared.contact_suppressions (email, source) VALUES ('Upper@example.test', 'Unsubscribe link')"));
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Scenario(PlatformDbContext db)
    {
        var admin = new SharedUser { Id = Guid.NewGuid(), FullName = "Ada Admin", Email = AdminEmail };
        var contoso = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var fabrikam = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" };
        var retired = new SharedAccount { Id = Guid.NewGuid(), Name = "Retired Co", RetiredAt = DateTimeOffset.UtcNow };
        SharedContact Contact(SharedAccount a, string name, string? email, bool lead = false) => new() { Id = Guid.NewGuid(), AccountId = a.Id, FullName = name, Email = email, IsLeadContact = lead };
        var alex = Contact(contoso, "Alex Example", "alex@example.test", lead: true);
        var sam = Contact(contoso, "Sam Sample", " Sam@Example.test ");
        var samAgain = Contact(fabrikam, "Sam Sample", "sam@example.test");
        var noEmail = Contact(fabrikam, "No Email", null);
        var bad = Contact(fabrikam, "Bad Email", "not an email");
        var gone = Contact(retired, "Gone Person", "gone@example.test");
        db.Users.Add(admin);
        db.Accounts.AddRange(contoso, fabrikam, retired);
        db.Contacts.AddRange(alex, sam, samAgain, noEmail, bad, gone);
        await db.SaveChangesAsync();
        var api = Api(db);

        // Deduplicated by address, retired accounts left out, every exclusion has a reason and no address
        var preview = Body(await api.Preview(new(null), default));
        Assert.Equal(new[] { "alex@example.test", "sam@example.test" }, preview.GetProperty("recipients").EnumerateArray().Select(r => r.GetProperty("email").GetString()));
        var excluded = preview.GetProperty("excluded").EnumerateArray().ToList();
        Assert.Equal(new[] { "Email address isn't valid", "No email address", "Same address as another contact on this list" }, excluded.Select(x => x.GetProperty("reason").GetString()).Order());
        Assert.All(excluded, x => Assert.False(x.TryGetProperty("email", out _)));
        Assert.Single(Body(await api.Preview(new(null, LeadOnly: true), default)).GetProperty("recipients").EnumerateArray());
        Assert.Single(Body(await api.Preview(new("fabrikam"), default)).GetProperty("recipients").EnumerateArray());

        // The export is BCC-ready and audited with who was on it
        var export = Body(await api.Export(new(null), default));
        Assert.Equal("alex@example.test; sam@example.test", export.GetProperty("bcc").GetString());
        Assert.StartsWith("https://sync.example.test/unsubscribe#t=l.", export.GetProperty("unsubscribeUrl").GetString());
        var audit = await db.AuditLogs.AsNoTracking().SingleAsync(l => l.Action == MailingListController.ExportedAction);
        Assert.Equal(admin.Id, audit.ActorUserId);
        Assert.Contains(sam.Id.ToString(), audit.DiffJson);

        // A tampered or foreign link is refused; an address not on that list changes nothing; both get the same answer
        var token = Token(export);
        Assert.Equal(400, Status(await api.Unsubscribe(new(token[..^2] + "AA", "sam@example.test"), default)));
        Assert.Equal(400, Status(await Api(db, signingKey: "another-signing-key-also-32-characters-long").Unsubscribe(new(token, "sam@example.test"), default)));
        Assert.Equal(400, Status(await api.Unsubscribe(new(token, "not an email"), default)));
        Assert.Equal(MailingListController.UnsubscribeAnswer, Body(await api.Unsubscribe(new(token, "gone@example.test"), default)).GetProperty("message").GetString());
        Assert.Empty(await db.ContactSuppressions.ToListAsync());

        // The recipient opts out (any case); it applies to every contact with that address, on every later list and export
        Assert.Equal(MailingListController.UnsubscribeAnswer, Body(await api.Unsubscribe(new(token, "SAM@example.test"), default)).GetProperty("message").GetString());
        Assert.Equal(200, Status(await api.Unsubscribe(new(token, "sam@example.test"), default)));
        Assert.Equal("sam@example.test", (await db.ContactSuppressions.SingleAsync()).Email);
        Assert.Single(await db.AuditLogs.Where(l => l.Action == "ContactUnsubscribed" && l.EntityId != null).ToListAsync());
        var after = Body(await api.Preview(new(null), default));
        Assert.Equal(new[] { "alex@example.test" }, after.GetProperty("recipients").EnumerateArray().Select(r => r.GetProperty("email").GetString()));
        Assert.Equal(2, after.GetProperty("excluded").EnumerateArray().Count(x => x.GetProperty("reason").GetString() == MailingListController.Unsubscribed));
        Assert.Equal("alex@example.test", Body(await api.Export(new(null), default)).GetProperty("bcc").GetString());
        Assert.Equal(400, Status(await api.Export(new("sam"), default)));

        // A demo-mode link opts nobody out of the real lists
        var demoExport = Body(await Api(db, demo: true).Export(new("alex"), default));
        Assert.StartsWith("d.", Token(demoExport));
        Assert.Equal(200, Status(await api.Unsubscribe(new(Token(demoExport), "alex@example.test"), default)));
        Assert.Single(await db.ContactSuppressions.ToListAsync());

        // Exports are rate limited per Admin
        for (var i = await db.AuditLogs.CountAsync(l => l.Action == MailingListController.ExportedAction); i < MailingListController.ExportsPerHour; i++)
            await api.Export(new("alex"), default);
        Assert.Equal(429, Status(await api.Export(new("alex"), default)));
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
