using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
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
    public async Task Anyone_who_edits_contacts_may_opt_one_out_cjt_included_but_only_an_admin_may_undo_it()
    {
        async Task<bool> Can(string policy, params Claim[] claims)
            => (await factory.Services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(new(new ClaimsIdentity(claims, "test")), policy)).Succeeded;
        foreach (var role in Roles.All)
        {
            Assert.Equal(role != Roles.ReadOnly, await Can(AuthorizationPolicies.ContactsOptOut, new Claim(ClaimTypes.Role, role)));
            Assert.Equal(role == Roles.Admin, await Can(AuthorizationPolicies.ContactsOptOutRemove, new Claim(ClaimTypes.Role, role)));
        }
        Assert.True(await Can(AuthorizationPolicies.ContactsOptOut, new Claim(ClaimTypes.Role, Roles.Cjt)));
        var apiClient = new[]
        {
            new Claim(ClaimTypes.Role, Roles.Admin), new Claim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient),
            new Claim(ApiClientAuthService.ScopeClaim, "accounts:write"),
        };
        Assert.False(await Can(AuthorizationPolicies.ContactsOptOut, apiClient));
        Assert.False(await Can(AuthorizationPolicies.ContactsOptOutRemove, apiClient));
    }

    [Fact]
    public void Every_endpoint_has_its_policy_and_only_unsubscribe_is_open_to_anyone()
    {
        var expected = new Dictionary<string, string?>
        {
            [nameof(MailingListController.Filters)] = AuthorizationPolicies.MailingListsExport,
            [nameof(MailingListController.Preview)] = AuthorizationPolicies.MailingListsExport,
            [nameof(MailingListController.Export)] = AuthorizationPolicies.MailingListsExport,
            [nameof(MailingListController.Unsubscribe)] = null,
            [nameof(MailingListController.OptOutStatus)] = AuthorizationPolicies.AccountsRead,
            [nameof(MailingListController.OptOut)] = AuthorizationPolicies.ContactsOptOut,
            [nameof(MailingListController.RemoveOptOut)] = AuthorizationPolicies.ContactsOptOutRemove,
        };
        var methods = typeof(MailingListController).GetMethods().Where(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), true).Length > 0).ToList();
        Assert.Equal(expected.Keys.Order(), methods.Select(m => m.Name).Order());
        foreach (var m in methods)
        {
            var open = m.GetCustomAttributes(typeof(AllowAnonymousAttribute), false).Length > 0;
            Assert.Equal(expected[m.Name] is null, open);
            if (!open) Assert.Equal(expected[m.Name], ((AuthorizeAttribute)m.GetCustomAttributes(typeof(AuthorizeAttribute), false).Single()).Policy);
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

    private static MailingListController Api(SamSyncDbContext db, bool demo = false, string? signingKey = "test-signing-key-that-is-at-least-32-chars", string email = AdminEmail, string role = Roles.Admin)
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
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.Role, role)], "test")) },
            },
        };
    }

    private static string Token(JsonElement export) => export.GetProperty("unsubscribeUrl").GetString()!.Split("#t=")[1];

    [Fact]
    public async Task Lists_exclude_suppressed_and_unsubscribe_and_staff_opt_out_work_in_memory()
    {
        var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"mailer-{Guid.NewGuid():N}").Options);
        await Scenario(db);
        await OptOutScenario(db);
    }

    [Fact]
    public async Task Lists_exclude_suppressed_and_unsubscribe_and_staff_opt_out_work_on_real_postgres_and_scripts_114_115_run_twice()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            // The script's table, not EF's, so its checks are what the test runs against
            await Execute(connection, "DROP TABLE shared.contact_suppressions");
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
            var script = await File.ReadAllTextAsync(Path.Combine(dir!.FullName, "db", "114_contact_suppressions.sql"));
            var script115 = await File.ReadAllTextAsync(Path.Combine(dir.FullName, "db", "115_contact_opt_out_by_staff.sql"));
            await Execute(connection, script);
            await Execute(connection, script115);
            await Execute(connection, script);
            await Execute(connection, script115);
            await Scenario(db);
            await OptOutScenario(db);
            // orbit.platform_checks doesn't exist in this schema: agentVersions and AgentVersion filtering degrade gracefully
            var filters = Body(await Api(db).Filters(default));
            Assert.Empty(filters.GetProperty("agentVersions").EnumerateArray());
            Assert.Empty(Body(await Api(db).Preview(new(null, AgentVersion: "7.3"), default)).GetProperty("recipients").EnumerateArray());
            await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, "INSERT INTO shared.contact_suppressions (email, source) VALUES ('nochannel@example.test', 'Staff')"));
            await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, "INSERT INTO shared.contact_suppressions (email, source, channel) VALUES ('fax@example.test', 'Staff', 'Fax')"));
            await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, "INSERT INTO shared.contact_suppressions (email, source) VALUES ('Upper@example.test', 'Unsubscribe link')"));
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Scenario(SamSyncDbContext db)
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
        // Change the signature's first character: all its bits count, so this always differs (swapping the end for "AA" sometimes didn't)
        var at = token.LastIndexOf('.') + 1;
        var tampered = token[..at] + (token[at] == 'A' ? 'B' : 'A') + token[(at + 1)..];
        Assert.Equal(400, Status(await api.Unsubscribe(new(tampered, "sam@example.test"), default)));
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

    // Staff opt a contact out (CJT included), it covers every contact with the address, and only an Admin can undo it
    private static async Task OptOutScenario(SamSyncDbContext db)
    {
        const string cjtEmail = "cjt@example.test";
        var cjt = new SharedUser { Id = Guid.NewGuid(), FullName = "Casey Cjt", Email = cjtEmail };
        var northwind = new SharedAccount { Id = Guid.NewGuid(), Name = "Northwind" };
        var tailspin = new SharedAccount { Id = Guid.NewGuid(), Name = "Tailspin" };
        var pat = new SharedContact { Id = Guid.NewGuid(), AccountId = northwind.Id, FullName = "Pat Person", Email = "pat@example.test" };
        var patAgain = new SharedContact { Id = Guid.NewGuid(), AccountId = tailspin.Id, FullName = "Pat Person", Email = " PAT@Example.test " };
        var noMail = new SharedContact { Id = Guid.NewGuid(), AccountId = tailspin.Id, FullName = "Nomail Person" };
        db.Users.Add(cjt);
        db.Accounts.AddRange(northwind, tailspin);
        db.Contacts.AddRange(pat, patAgain, noMail);
        await db.SaveChangesAsync();
        var asCjt = Api(db, email: cjtEmail, role: Roles.Cjt);
        var admin = Api(db);

        Assert.False(Body(await asCjt.OptOutStatus(pat.Id, default)).GetProperty("optedOut").GetBoolean());
        Assert.Equal(400, Status(await asCjt.OptOut(pat.Id, new(null, null), default)));
        Assert.Equal(400, Status(await asCjt.OptOut(pat.Id, new("Fax", null), default)));
        Assert.Equal(400, Status(await asCjt.OptOut(pat.Id, new("Phone", new string('x', 501)), default)));
        Assert.Equal(400, Status(await asCjt.OptOut(noMail.Id, new("Phone", null), default)));
        Assert.IsType<NotFoundResult>(await asCjt.OptOut(Guid.NewGuid(), new("Phone", null), default));
        Assert.Equal(403, Status(await Api(db, email: "nobody@example.test", role: Roles.Cjt).OptOut(pat.Id, new("Phone", null), default)));
        Assert.Empty(await db.ContactSuppressions.Where(s => s.Source == MailingListController.Staff).ToListAsync());

        var done = Body(await asCjt.OptOut(pat.Id, new("Phone", " Called the help desk "), default));
        Assert.True(done.GetProperty("optedOut").GetBoolean());
        Assert.Equal("Casey Cjt", done.GetProperty("by").GetString());
        Assert.Equal("Phone", done.GetProperty("channel").GetString());
        Assert.Equal(200, Status(await asCjt.OptOut(patAgain.Id, new("Email", null), default)));   // already out: no second row
        var row = await db.ContactSuppressions.AsNoTracking().SingleAsync(s => s.Source == MailingListController.Staff);
        Assert.Equal(("pat@example.test", cjt.Id, "Called the help desk"), (row.Email, row.CreatedBy!.Value, row.Note!));
        var audit = await db.AuditLogs.AsNoTracking().SingleAsync(l => l.Action == "ContactOptedOut");
        Assert.Equal((pat.Id, cjt.Id), (audit.EntityId!.Value, audit.ActorUserId!.Value));

        // Every contact with that address is out of every list
        Assert.True(Body(await asCjt.OptOutStatus(patAgain.Id, default)).GetProperty("optedOut").GetBoolean());
        var preview = Body(await admin.Preview(new("pat"), default));
        Assert.Empty(preview.GetProperty("recipients").EnumerateArray());
        Assert.Equal(2, preview.GetProperty("excluded").EnumerateArray().Count(x => x.GetProperty("reason").GetString() == MailingListController.Unsubscribed));

        // A link opt-out shows as such and can't be undone; a staff one needs a reason
        var linked = await db.ContactSuppressions.AsNoTracking().FirstAsync(s => s.Source == "Unsubscribe link");
        var linkStatus = Body(await asCjt.OptOutStatus(linked.ContactId!.Value, default));
        Assert.Equal(("Unsubscribe link", JsonValueKind.Null), (linkStatus.GetProperty("source").GetString(), linkStatus.GetProperty("by").ValueKind));
        Assert.Equal(409, Status(await admin.RemoveOptOut(linked.ContactId!.Value, new("Asked to come back"), default)));
        Assert.Equal(400, Status(await admin.RemoveOptOut(patAgain.Id, new("  "), default)));

        Assert.False(Body(await admin.RemoveOptOut(patAgain.Id, new("Wrong contact"), default)).GetProperty("optedOut").GetBoolean());
        Assert.Empty(await db.ContactSuppressions.Where(s => s.Source == MailingListController.Staff).ToListAsync());
        var removed = await db.AuditLogs.AsNoTracking().SingleAsync(l => l.Action == "ContactOptOutRemoved");
        Assert.Contains("Wrong contact", removed.DiffJson);
        Assert.Single(Body(await admin.Preview(new("pat"), default)).GetProperty("recipients").EnumerateArray());
        Assert.Equal(404, Status(await admin.RemoveOptOut(pat.Id, new("Again"), default)));
    }

    [Fact]
    public async Task Advanced_filters_return_only_present_values_and_combine_correctly()
    {
        var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"mailer-filters-{Guid.NewGuid():N}").Options);
        var snow = new SamLookupItem { Id = Guid.NewGuid(), Category = "platform", Code = "snow_atlas", DisplayName = "Snow Atlas" };
        var flexera = new SamLookupItem { Id = Guid.NewGuid(), Category = "platform", Code = "flexera_one", DisplayName = "FlexeraOne" };
        var unusedPlatform = new SamLookupItem { Id = Guid.NewGuid(), Category = "platform", Code = "servicenow", DisplayName = "ServiceNow" };
        var uk = new SamLookupItem { Id = Guid.NewGuid(), Category = "platform_location", Code = "uk_south", DisplayName = "UK South" };
        var us = new SamLookupItem { Id = Guid.NewGuid(), Category = "platform_location", Code = "us_east", DisplayName = "US East" };
        var unusedLoc = new SamLookupItem { Id = Guid.NewGuid(), Category = "platform_location", Code = "au_east", DisplayName = "Australia" };
        db.LookupCatalog.AddRange(snow, flexera, unusedPlatform, uk, us, unusedLoc);

        var contoso = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var fabrikam = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" };
        var retired = new SharedAccount { Id = Guid.NewGuid(), Name = "Retired Co", RetiredAt = DateTimeOffset.UtcNow };
        db.Accounts.AddRange(contoso, fabrikam, retired);

        db.AccountProfiles.AddRange(
            new SamAccountProfile { AccountId = contoso.Id, PlatformLookupId = snow.Id, PlatformLocationLookupId = uk.Id, CustomerType = "Platform", IsManagedService = true },
            new SamAccountProfile { AccountId = fabrikam.Id, PlatformLookupId = flexera.Id, PlatformLocationLookupId = us.Id, CustomerType = "Intelligence", IsManagedService = false },
            new SamAccountProfile { AccountId = retired.Id, PlatformLookupId = unusedPlatform.Id, PlatformLocationLookupId = unusedLoc.Id, CustomerType = "Consultancy only", IsManagedService = true }
        );

        var c1 = new SharedContact { Id = Guid.NewGuid(), AccountId = contoso.Id, FullName = "Alice Lead", Email = "alice@contoso.test", IsLeadContact = true };
        var c2 = new SharedContact { Id = Guid.NewGuid(), AccountId = contoso.Id, FullName = "Bob Staff", Email = "bob@contoso.test", IsLeadContact = false };
        var c3 = new SharedContact { Id = Guid.NewGuid(), AccountId = fabrikam.Id, FullName = "Cara Lead", Email = "cara@fabrikam.test", IsLeadContact = true };
        var c4 = new SharedContact { Id = Guid.NewGuid(), AccountId = retired.Id, FullName = "Dan Retired", Email = "dan@retired.test", IsLeadContact = true };
        db.Contacts.AddRange(c1, c2, c3, c4);
        await db.SaveChangesAsync();

        await using (var orbit = OrbitDbContext.On(db))
        {
            var now = DateTimeOffset.UtcNow;
            orbit.PlatformChecks.AddRange(
                new OrbitPlatformCheck { Id = Guid.NewGuid(), AccountId = contoso.Id, SourcePlatform = "SnowAtlas", CheckedAt = now.AddDays(-2), DetailJson = """{"agents":{"6.14":10}}""" },
                new OrbitPlatformCheck { Id = Guid.NewGuid(), AccountId = contoso.Id, SourcePlatform = "SnowAtlas", CheckedAt = now.AddDays(-1), DetailJson = """{"agents":{"7.3":8,"7.4":2}}""" },
                new OrbitPlatformCheck { Id = Guid.NewGuid(), AccountId = fabrikam.Id, SourcePlatform = "SnowAtlas", CheckedAt = now.AddDays(-1), DetailJson = """{"agents":{"7.4":5}}""" },
                new OrbitPlatformCheck { Id = Guid.NewGuid(), AccountId = retired.Id, SourcePlatform = "SnowAtlas", CheckedAt = now, DetailJson = """{"agents":{"9.9":99}}""" }
            );
            await orbit.SaveChangesAsync();
        }

        var api = Api(db);
        var filters = Body(await api.Filters(default));
        Assert.Equal(["FlexeraOne", "Snow Atlas"], filters.GetProperty("platforms").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["UK South", "US East"], filters.GetProperty("platformLocations").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["Intelligence", "Platform"], filters.GetProperty("customerTypes").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["7.3", "7.4"], filters.GetProperty("agentVersions").EnumerateArray().Select(x => x.GetString()));

        static string[] Emails(JsonElement preview) => preview.GetProperty("recipients").EnumerateArray().Select(r => r.GetProperty("email").GetString()!).ToArray();

        var snowPreview = Body(await api.Preview(new(null, Platform: "snow atlas"), default));
        Assert.Equal(["alice@contoso.test", "bob@contoso.test"], Emails(snowPreview));
        Assert.Equal("Snow Atlas", snowPreview.GetProperty("recipients")[0].GetProperty("platform").GetString());

        Assert.Equal(["alice@contoso.test", "bob@contoso.test", "cara@fabrikam.test"], Emails(Body(await api.Preview(new(null, AgentVersion: "7.4"), default))));
        Assert.Equal(["alice@contoso.test", "bob@contoso.test"], Emails(Body(await api.Preview(new(null, AgentVersion: "7.3"), default))));
        Assert.Empty(Emails(Body(await api.Preview(new(null, AgentVersion: "6.14"), default))));
        Assert.Equal(["cara@fabrikam.test"], Emails(Body(await api.Preview(new(null, PlatformLocation: "US East"), default))));
        Assert.Equal(["cara@fabrikam.test"], Emails(Body(await api.Preview(new(null, CustomerType: "intelligence"), default))));
        Assert.Equal(["alice@contoso.test", "bob@contoso.test"], Emails(Body(await api.Preview(new(null, ManagedServiceOnly: true), default))));
        Assert.Equal(["alice@contoso.test"], Emails(Body(await api.Preview(new(null, LeadOnly: true, Platform: "Snow Atlas", AgentVersion: "7.4", ManagedServiceOnly: true), default))));

        // db/161: a filter matches any of a customer's platforms, and both filters must match the same one
        db.AccountPlatforms.Add(new SamAccountPlatform { Id = Guid.NewGuid(), AccountId = fabrikam.Id, Platform = "Dex" });
        await db.SaveChangesAsync();
        Assert.Equal(["cara@fabrikam.test"], Emails(Body(await api.Preview(new(null, Platform: "Dex"), default))));
        Assert.Empty(Emails(Body(await api.Preview(new(null, Platform: "Dex", PlatformLocation: "US East"), default))));
        Assert.Contains("Dex", Body(await api.Filters(default)).GetProperty("platforms").EnumerateArray().Select(x => x.GetString()));
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
