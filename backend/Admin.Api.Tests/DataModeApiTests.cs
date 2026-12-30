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
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #140: only admins flip the live/demo switch, every change is audited, and demo needs a ready demo database.</summary>
public sealed class DataModeApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string _role = "Admin";
    private readonly string _liveName = $"dm-live-{Guid.NewGuid():N}";
    private readonly string _demoName = $"dm-demo-{Guid.NewGuid():N}";

    private SamSyncDbContext Db(string name) => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(name).Options);

    private HttpClient Client(bool withDemo, string role = "Admin")
    {
        _role = role;
        var liveName = _liveName;
        var demoName = _demoName;
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
            builder.ConfigureTestServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) || d.ServiceType == typeof(SamSyncDbContext)
                             || d.ServiceType == typeof(DemoDatabase)
                             || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(SamSyncDbContext)))).ToList())
                    services.Remove(d);
                services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(liveName));
                if (withDemo) services.AddSingleton(new DemoDatabase(() => Db(demoName)));
                services.AddTransient<RoleAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(RoleAuthHandler);
                });
            });
        }).CreateBrowserClient();
    }

    [Fact]
    public async Task Only_admins_can_read_or_change_the_switch()
    {
        var client = Client(withDemo: true, role: "Lead");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/data-mode")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/data-mode", new { mode = "demo" })).StatusCode);
    }

    // Issue #784: locking is the safe direction, so it never waits for a demo database. Unlocking needs Postgres (LiveLockTests)
    [Fact]
    public async Task Locking_always_works_and_says_what_is_wrong_with_the_demo_database()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Client(true).PutAsJsonAsync("/api/data-mode", new { mode = "staging" })).StatusCode);
        foreach (var withDemo in new[] { false, true })
        {
            var response = await Client(withDemo).PutAsJsonAsync("/api/data-mode", new { mode = "demo" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("demo database", (string?)(await response.Content.ReadFromJsonAsync<JsonObject>())!["warning"]);
        }
        Assert.Equal(HttpStatusCode.Conflict, (await Client(true).PutAsJsonAsync("/api/data-mode", new { mode = "live", password = "x" })).StatusCode);
        await using var live = Db(_liveName);
        Assert.Equal(DataModes.Demo, (await live.AppSettings.SingleAsync()).Value);
    }

    [Fact]
    public async Task Switching_records_the_mode_audits_it_and_copies_staff_into_demo()
    {
        await using (var live = Db(_liveName))
        {
            live.Users.Add(new SharedUser { Id = AdminDemoAuthHandler.DemoAdminId, FullName = "Test Admin", Email = "admin@corp.example", AppRole = "Admin" });
            live.AppSettings.Add(new SharedAppSetting { Key = DataModes.SettingKey, Value = DataModes.Live });
            await live.SaveChangesAsync();
        }
        await using (var demo = Db(_demoName))
        {
            demo.Accounts.Add(new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso Pharma" });
            await demo.SaveChangesAsync();
        }

        var client = Client(withDemo: true);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/data-mode", new { mode = "DEMO" })).StatusCode);
        var state = await client.GetFromJsonAsync<JsonObject>("/api/data-mode");
        Assert.Equal("demo", (string?)state!["mode"]);
        Assert.Equal("Test Admin", (string?)state["updatedBy"]);

        await using var liveCheck = Db(_liveName);
        Assert.Equal(DataModes.Demo, (await liveCheck.AppSettings.SingleAsync()).Value);
        var audit = await liveCheck.AuditLogs.SingleAsync(a => a.Action == "LiveLocked");
        Assert.Equal(AdminDemoAuthHandler.DemoAdminId, audit.ActorUserId);
        Assert.Contains("\"to\":\"demo\"", audit.DiffJson);
        await using var demoCheck = Db(_demoName);
        Assert.True(await demoCheck.Users.AnyAsync(u => u.Id == AdminDemoAuthHandler.DemoAdminId));
        Assert.Empty(demoCheck.AppSettings);
    }

    // Issue #141: the AI summaries switch uses the same admin-only settings table, so it's tested here.
    [Fact]
    public async Task Only_admins_change_AI_summaries_and_every_change_is_audited()
    {
        var lead = Client(withDemo: false, role: "Lead");
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PutAsJsonAsync("/api/ai-summaries", new { mode = "automatic", dailyLimit = 50 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PutAsJsonAsync("/api/ai-summaries", new { mode = "manual", dailyLimit = 5, spendLimitGbp = 500 })).StatusCode);

        var client = Client(withDemo: false);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/ai-summaries", new { mode = "always", dailyLimit = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/ai-summaries", new { mode = "manual", dailyLimit = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/ai-summaries", new { mode = "Manual", dailyLimit = 5 })).StatusCode);

        // #694: the daily spend limit starts at £5, is validated, Admins only, and audited
        Assert.Equal(5m, (await client.GetFromJsonAsync<JsonObject>("/api/ai-summaries"))!["spendLimitGbp"]!.GetValue<decimal>());
        foreach (var bad in new[] { -1m, 1001m, 1.005m })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/ai-summaries", new { mode = "manual", dailyLimit = 5, spendLimitGbp = bad })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/ai-summaries", new { mode = "manual", dailyLimit = 5, spendLimitGbp = 2.5m })).StatusCode);

        var state = await client.GetFromJsonAsync<JsonObject>("/api/ai-summaries");
        Assert.Equal(2.5m, state!["spendLimitGbp"]!.GetValue<decimal>());
        Assert.Equal(0m, state["spentTodayGbp"]!.GetValue<decimal>());
        Assert.Equal(("manual", 5, 0), ((string?)state!["mode"], (int)state["dailyLimit"]!, (int)state["usedToday"]!));
        await using var live = Db(_liveName);
        var audits = await live.AuditLogs.Where(a => a.Action == "AiSummarySettingsChanged").ToListAsync();
        Assert.Equal(2, audits.Count); // the refused ones leave no trace
        var audit = Assert.Single(audits, a => a.DiffJson!.Contains("2.5"));
        Assert.Equal(AdminDemoAuthHandler.DemoAdminId, audit.ActorUserId);
    }

    [Theory]
    [InlineData("Lead")]
    [InlineData("Consultant")]
    [InlineData("ReadOnly")]
    public async Task Only_admins_read_or_change_health_score_settings(string role)
    {
        var other = Client(withDemo: false, role: role);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/health-score")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync("/api/health-score", new HealthScoreSettings { AgedCaseDays = 10 })).StatusCode);
    }

    [Fact]
    public async Task Admin_changes_health_score_settings_with_validation_and_audit()
    {
        var client = Client(withDemo: false);
        var initial = await client.GetFromJsonAsync<JsonObject>("/api/health-score");
        Assert.Equal(30, (int)initial!["settings"]!["agedCaseDays"]!);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/health-score", new HealthScoreSettings { AgedCaseDays = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/health-score", new HealthScoreSettings { SpikePercent = 50 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/health-score", new HealthScoreSettings { AgedCaseDays = 14 })).StatusCode);

        var state = await client.GetFromJsonAsync<JsonObject>("/api/health-score");
        Assert.Equal(14, (int)state!["settings"]!["agedCaseDays"]!);
        Assert.Equal(30, (int)state["defaults"]!["agedCaseDays"]!);
        await using var live = Db(_liveName);
        Assert.Equal(14, HealthScoreSettings.Parse((await live.AppSettings.SingleAsync(s => s.Key == HealthScoreSettings.Key)).Value).AgedCaseDays);
        Assert.Equal(AdminDemoAuthHandler.DemoAdminId, (await live.AuditLogs.SingleAsync(a => a.Action == "HealthScoreSettingsChanged")).ActorUserId);
    }

    // Issue #547: SLA policies and project templates are admin-only settings rows too
    [Fact]
    public async Task Only_admins_change_SLA_policies_and_project_templates_with_validation_and_audit()
    {
        var lead = Client(withDemo: false, role: "Lead");
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.GetAsync("/api/sla-policies")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PutAsJsonAsync("/api/project-templates", Array.Empty<object>())).StatusCode);

        var client = Client(withDemo: false);
        var empty = await client.GetFromJsonAsync<JsonObject>("/api/sla-policies");
        Assert.Empty(empty!["items"]!.AsArray());
        Assert.Equal(4, (double)empty["defaults"]!["p1Hours"]!);

        var gold = new SlaPolicy(Guid.NewGuid(), "Gold", 2, 4, 8, 16);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/sla-policies", new[] { gold with { P1Hours = 0 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/sla-policies", new[] { gold, gold with { Id = Guid.NewGuid(), Name = " gold " } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/sla-policies", new[] { gold })).StatusCode);
        Assert.Equal("Gold", (string?)(await client.GetFromJsonAsync<JsonObject>("/api/sla-policies"))!["items"]![0]!["name"]);

        var template = new ProjectTemplate(Guid.NewGuid(), "Healthcheck", [new("Kick-off", 2, 0), new("Report", 8, 10)]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/project-templates", new[] { template with { Tasks = [] } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/project-templates", new[] { template with { Tasks = [new("Late", 1, 1000)] } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/project-templates", new[] { template })).StatusCode);

        await using var live = Db(_liveName);
        Assert.Equal(gold, Assert.Single(SlaPolicy.Parse((await live.AppSettings.SingleAsync(s => s.Key == SlaPolicy.Key)).Value)));
        Assert.Equal(10, Assert.Single(ProjectTemplate.Parse((await live.AppSettings.SingleAsync(s => s.Key == ProjectTemplate.Key)).Value)).Tasks[1].DueDays);
        Assert.Equal(1, await live.AuditLogs.CountAsync(a => a.Action == "SlaPoliciesChanged" && a.ActorUserId == AdminDemoAuthHandler.DemoAdminId));
        Assert.Equal(1, await live.AuditLogs.CountAsync(a => a.Action == "ProjectTemplatesChanged"));
    }

    // Issue #551: playbooks are an admin-only settings row like the project templates
    [Fact]
    public async Task Only_admins_change_playbooks_and_each_task_needs_a_known_person()
    {
        var lead = Client(withDemo: false, role: "Lead");
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PutAsJsonAsync("/api/playbooks", Array.Empty<object>())).StatusCode);

        var client = Client(withDemo: false);
        Assert.Empty((await client.GetFromJsonAsync<JsonObject>("/api/playbooks"))!["items"]!.AsArray());
        var atRisk = new Playbook(Guid.NewGuid(), "At-risk", [new("Call the customer", 0, "SamSupport"), new("Review with the CJT", 7, "CjtContact")]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/playbooks", new[] { atRisk with { Tasks = [new("Who?", 1, "Owner")] } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/playbooks", new[] { atRisk with { Tasks = [new("Late", 400, "SamSupport")] } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/playbooks", new[] { atRisk with { Tasks = [] } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/playbooks", new[] { atRisk })).StatusCode);

        await using var live = Db(_liveName);
        Assert.Equal("CjtContact", Assert.Single(Playbook.Parse((await live.AppSettings.SingleAsync(s => s.Key == Playbook.Key)).Value)).Tasks[1].AssignTo);
        Assert.Equal(1, await live.AuditLogs.CountAsync(a => a.Action == "PlaybooksChanged"));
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
