using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #403: mass update from the list pages. Admins only, the single edit's rules, all or nothing, audited.</summary>
public sealed class BulkUpdateTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    private static ClaimsPrincipal As(string role) => new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test"));

    [Fact]
    public async Task Only_admins_have_bulk_data_and_never_api_clients()
    {
        var auth = factory.Services.GetRequiredService<IAuthorizationService>();
        Assert.True((await auth.AuthorizeAsync(As(Roles.Admin), AuthorizationPolicies.BulkData)).Succeeded);
        foreach (var role in Roles.All.Except([Roles.Admin]))
            Assert.False((await auth.AuthorizeAsync(As(role), AuthorizationPolicies.BulkData)).Succeeded, role);
        var apiClient = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, Roles.Admin),
            new Claim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient),
            new Claim(ApiClientAuthService.ScopeClaim, "accounts:write"),
        ], "test"));
        Assert.False((await auth.AuthorizeAsync(apiClient, AuthorizationPolicies.BulkData)).Succeeded);
    }

    private HttpClient Client(WebApplicationFactory<Program> app, string role)
    {
        var c = app.CreateClient();
        c.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        c.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return c;
    }

    private static object Body(string type, IEnumerable<string> ids, object changes) => new { recordType = type, ids, changes };

    [Fact]
    public async Task Over_http_an_admin_updates_many_records_and_cjt_and_leads_get_403()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var admin = Client(app, Roles.Admin);
        var ids = (await admin.GetFromJsonAsync<List<Account>>("/api/accounts"))!.Take(2).Select(c => c.Id).ToList();
        Assert.Equal(2, ids.Count);
        var body = Body("accounts", ids, new { accountManager = "Bulk Person", billingSchedule = "3 Years" });

        Assert.Equal(HttpStatusCode.Forbidden, (await Client(app, Roles.Cjt).PostAsJsonAsync("/api/bulk-update", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(app, Roles.Lead).PostAsJsonAsync("/api/bulk-update", body)).StatusCode);

        var res = await admin.PostAsJsonAsync("/api/bulk-update", body);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(2, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("updated").GetInt32());
        var after = await admin.GetFromJsonAsync<List<Account>>("/api/accounts");
        Assert.All(after!.Where(c => ids.Contains(c.Id)), c => Assert.Equal(("Bulk Person", "3 Years"), (c.AccountManager, c.BillingSchedule)));

        var project = (await admin.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.First();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/bulk-update", Body("consultancy", [project.Id], new { status = "Completed", chargeable = true }))).StatusCode);
        Assert.Equal(("Completed", true), (await admin.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.Select(p => (p.Status, p.Chargeable)).First());

        var supportCase = (await admin.GetFromJsonAsync<List<SupportCase>>("/api/cases"))!.First();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/bulk-update", Body("cases", [supportCase.Id], new { priority = "P1" }))).StatusCode);
        Assert.Equal("P1", (await admin.GetFromJsonAsync<List<SupportCase>>("/api/cases"))!.Single(c => c.Id == supportCase.Id).Priority);
    }

    [Fact]
    public async Task One_record_failing_the_single_edit_rules_saves_nothing_and_names_it()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var admin = Client(app, Roles.Admin);
        var accounts = (await admin.GetFromJsonAsync<List<Account>>("/api/accounts"))!;
        // Setting Platform alone leaves an account's location from another platform, which the single edit refuses too.
        var target = accounts.First(a => !string.IsNullOrEmpty(a.PlatformLocation) && !AccountFieldOptions.LocationsFor("Xensam").Contains(a.PlatformLocation));
        var other = accounts.First(a => a.Id != target.Id);

        var res = await admin.PostAsJsonAsync("/api/bulk-update", Body("accounts", [other.Id, target.Id], new { platform = "Xensam", accountManager = "Bulk Person" }));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var failures = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("failures");
        Assert.Contains(failures.EnumerateArray(), f => f.GetProperty("id").GetString() == target.Id && f.GetProperty("name").GetString() == target.Name);
        var after = (await admin.GetFromJsonAsync<List<Account>>("/api/accounts"))!;
        Assert.DoesNotContain(after, a => a.AccountManager == "Bulk Person");
    }

    [Fact]
    public async Task A_managed_service_type_is_refused_on_an_account_that_is_not_managed()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var admin = Client(app, Roles.Admin);
        var accounts = (await admin.GetFromJsonAsync<List<Account>>("/api/accounts"))!;
        var managed = accounts[0];
        var notManaged = accounts[1];
        managed.IsManagedService = true;
        notManaged.IsManagedService = false;
        foreach (var a in new[] { managed, notManaged })
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/accounts/{a.Id}", a)).StatusCode);

        var res = await admin.PostAsJsonAsync("/api/bulk-update", Body("accounts", [managed.Id, notManaged.Id], new { managedServiceType = "Tier 1" }));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var failures = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("failures").EnumerateArray().ToList();
        Assert.Equal(notManaged.Id, Assert.Single(failures).GetProperty("id").GetString());
        var after = (await admin.GetFromJsonAsync<List<Account>>("/api/accounts"))!;
        Assert.NotEqual("Tier 1", after.Single(a => a.Id == managed.Id).ManagedServiceType);

        res = await admin.PostAsJsonAsync("/api/bulk-update", Body("accounts", [managed.Id], new { managedServiceType = "Tier 1" }));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Theory]
    [InlineData("cases", "{\"shortDescription\":\"x\"}")] // not on the allow-list
    [InlineData("consultancy", "{\"revenue\":1}")]
    [InlineData("consultancy", "{\"chargeable\":\"yes\"}")] // wrong type
    [InlineData("cases", "{\"priority\":null}")]
    [InlineData("cases", "{}")]
    [InlineData("renewals", "{\"note\":\"x\"}")]
    public async Task Bad_requests_are_refused_before_anything_is_read(string type, string changes)
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var admin = Client(app, Roles.Admin);
        var projects = (await admin.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!;
        var res = await admin.PostAsJsonAsync("/api/bulk-update",
            new { recordType = type, ids = new[] { projects[0].Id }, changes = JsonDocument.Parse(changes).RootElement });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task A_consultancy_status_not_in_the_list_is_refused()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var admin = Client(app, Roles.Admin);
        var project = (await admin.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.First();
        var res = await admin.PostAsJsonAsync("/api/bulk-update", Body("consultancy", [project.Id], new { status = "Bogus" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
    }

    [Fact]
    public async Task An_unknown_id_is_reported_and_nothing_is_saved()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var admin = Client(app, Roles.Admin);
        var contact = (await admin.GetFromJsonAsync<List<AccountContact>>("/api/contacts"))!.First();
        var res = await admin.PostAsJsonAsync("/api/bulk-update", Body("contacts", [contact.Id, "no-such-contact"], new { influence = "Low" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var invalid = await admin.PostAsJsonAsync("/api/bulk-update", Body("contacts", [contact.Id], new { influence = "Huge" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        Assert.Equal(contact.Influence, (await admin.GetFromJsonAsync<List<AccountContact>>("/api/contacts"))!.Single(c => c.Id == contact.Id).Influence);
    }

    private static BulkUpdateController Controller(ISamSyncRepository repo) => new(repo)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, Roles.Admin), new Claim(ClaimTypes.Email, "admin@example.test")], "test")),
            },
        },
    };

    private static async Task<(Guid A, Guid B)> SeedProjects(PlatformDbContext db)
    {
        var account = Guid.NewGuid();
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        db.Accounts.Add(new SharedAccount { Id = account, Name = "Bulk Co", IsActive = true });
        db.ConsultancyProjects.AddRange(
            new SamConsultancyProject { Id = a, AccountId = account, ProjectName = "A", StatusCode = "New", WorkTypeCode = "Healthcheck", Revenue = 100 },
            new SamConsultancyProject { Id = b, AccountId = account, ProjectName = "B", StatusCode = "New", WorkTypeCode = "Healthcheck" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return (a, b);
    }

    [Fact]
    public async Task In_demo_mode_the_change_and_its_audit_go_to_the_demo_database_only()
    {
        static PlatformDbContext Db(string name) => new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(name).Options);
        await using var demo = Db($"bulk-demo-{Guid.NewGuid():N}");
        await using var live = Db($"bulk-live-{Guid.NewGuid():N}");
        var (a, b) = await SeedProjects(demo);
        await SeedProjects(live);
        var mode = new ActiveDataMode();
        mode.Set(DataModes.Demo);
        var repo = new PostgresSamSyncRepository(demo, new PostgresOutboxMessageBus(demo), null, live, mode);

        var result = await Controller(repo).Update(new BulkUpdateRequest("consultancy", [a.ToString(), b.ToString()],
            new() { ["status"] = JsonSerializer.SerializeToElement("Completed"), ["invoiced"] = JsonSerializer.SerializeToElement(true) }), default);

        Assert.IsType<OkObjectResult>(result);
        var saved = await demo.ConsultancyProjects.AsNoTracking().ToListAsync();
        Assert.All(saved, p => Assert.Equal(("Completed", true), (p.StatusCode, p.IsInvoiced)));
        Assert.Equal(100, saved.Single(p => p.Id == a).Revenue); // fields not on the request are kept
        var audits = await demo.AuditLogs.AsNoTracking().Where(l => l.Action == "BulkUpdated").ToListAsync();
        Assert.Equal(new[] { a, b }.Order(), audits.Select(l => l.EntityId!.Value).Order());
        Assert.All(audits, l => Assert.Contains("\"from\"", l.DiffJson));
        Assert.All(await live.ConsultancyProjects.AsNoTracking().ToListAsync(), p => Assert.Equal("New", p.StatusCode));
        Assert.Empty(await live.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task On_real_postgres_a_failed_batch_is_rolled_back_with_its_audit()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var (a, b) = await SeedProjects(db);
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);
            var changed = (await repo.GetProjectsAsync()).Single(p => p.Id == a.ToString());
            changed.Status = "Completed";

            var committed = await repo.InTransactionAsync(async () =>
            {
                await repo.UpdateProjectAsync(a.ToString(), changed, "admin@example.test");
                await repo.AuditBulkUpdateAsync("consultancy", a.ToString(), new { status = "Completed" }, "admin@example.test");
                return await repo.UpdateProjectAsync(Guid.NewGuid().ToString(), changed, "admin@example.test") is not null;
            });

            Assert.False(committed);
            db.ChangeTracker.Clear();
            Assert.Equal("New", (await db.ConsultancyProjects.AsNoTracking().SingleAsync(p => p.Id == a)).StatusCode);
            Assert.False(await db.AuditLogs.AnyAsync(l => l.Action == "BulkUpdated"));

            // And the whole endpoint commits on real PostgreSQL.
            var ok = await Controller(repo).Update(new BulkUpdateRequest("consultancy", [a.ToString(), b.ToString()],
                new() { ["workType"] = JsonSerializer.SerializeToElement("Migration") }), default);
            Assert.IsType<OkObjectResult>(ok);
            db.ChangeTracker.Clear();
            Assert.All(await db.ConsultancyProjects.AsNoTracking().ToListAsync(), p => Assert.Equal("Migration", p.WorkTypeCode));
            Assert.Equal(2, await db.AuditLogs.CountAsync(l => l.Action == "BulkUpdated"));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
