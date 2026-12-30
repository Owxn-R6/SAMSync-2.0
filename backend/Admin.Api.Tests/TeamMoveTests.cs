using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>A team move hands open work over (WorkHandover), on a real database signed in as the admin console's role.</summary>
[Collection("Real PostgreSQL")]
public sealed class TeamMoveTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task A_move_lists_only_open_work_and_hands_it_over_with_the_team_change_and_an_audit_line_each()
    {
        var server = TestEnvironment.Postgres;
        var dbName = $"move_test_{Guid.NewGuid():N}";
        var owner = new NpgsqlConnectionStringBuilder(server) { Database = dbName, Pooling = false }.ConnectionString;
        var asApp = new NpgsqlConnectionStringBuilder(owner) { Options = "-c role=role_admin_api" }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {dbName}");
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(root.FullName, "SamSync.sln"))) root = root.Parent!;
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            foreach (var script in Directory.GetFiles(Path.Combine(root.FullName, "db"), "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f))).Order(StringComparer.Ordinal))
                await Execute(owner, await File.ReadAllTextAsync(script));

            Guid mover = Guid.NewGuid(), taker = Guid.NewGuid(), joanne = Guid.NewGuid(), account = Guid.NewGuid();
            Guid open = Guid.NewGuid(), done = Guid.NewGuid(), task = Guid.NewGuid(), renewal = Guid.NewGuid(), closed = Guid.NewGuid(),
                caseId = Guid.NewGuid(), saving = Guid.NewGuid(), problem = Guid.NewGuid(), followUp = Guid.NewGuid(), planItem = Guid.NewGuid();
            SamSyncDbContext Pg() => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(owner).Options);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            await using (var db = Pg())
            {
                db.Users.Add(new SharedUser { Id = AdminDemoAuthHandler.DemoAdminId, FullName = "Test Admin", Email = "admin@example.com", AppRole = "Admin" });
                db.Users.Add(new SharedUser { Id = mover, FullName = "Mo Vering", Email = "mo@example.com", AppRole = "Consultant", TeamName = "SAM Technical" });
                db.Users.Add(new SharedUser { Id = taker, FullName = "Tay Kerr", Email = "tay@example.com", AppRole = "Consultant", TeamName = "SAM Technical" });
                db.Users.Add(new SharedUser { Id = joanne, FullName = "Jo Anne", Email = "jo.anne@example.com", AppRole = "CJT", TeamName = "Customer Journey" });
                db.Accounts.Add(new SharedAccount { Id = account, Name = "Northwind Traders" });
                await db.SaveChangesAsync();
                db.AccountProfiles.Add(new SamAccountProfile { AccountId = account, SamSupportUserId = mover });
                db.ConsultancyProjects.Add(new SamConsultancyProject { Id = open, AccountId = account, ProjectName = "Open one", ConsultantUserId = mover, CjtUserId = mover });
                db.ConsultancyProjects.Add(new SamConsultancyProject { Id = done, AccountId = account, ProjectName = "Done one", ConsultantUserId = mover, StatusCode = "Completed" });
                db.ConsultancyTasks.Add(new SamConsultancyTask { Id = task, ProjectId = open, TaskName = "Kick-off", AssignedUserId = mover });
                db.AccountRenewals.Add(new SharedAccountRenewal { Id = renewal, AccountId = account, StartDate = today, EndDate = today.AddYears(1), OwnerUserId = mover });
                db.AccountRenewals.Add(new SharedAccountRenewal { Id = closed, AccountId = account, StartDate = today, EndDate = today.AddYears(2), OwnerUserId = mover, Outcome = "Renewed" });
                db.Cases.Add(new SharedCase { Id = caseId, AccountId = account, AssignedUserId = mover, CaseSource = "Internal", CaseNumber = "INT-1", State = "Open", IsActive = true });
                db.AccountSavings.Add(new SamAccountSaving { Id = saving, AccountId = account, Title = "Unused seats", OwnerUserId = mover });
                db.Problems.Add(new SamProblem { Id = problem, Title = "Slow scans", OwnerUserId = mover });
                db.AccountPlans.Add(new SamAccountPlan { AccountId = account, QbrOwnerUserId = mover });
                db.AccountPlanItems.Add(new SamAccountPlanItem { Id = planItem, AccountId = account, Title = "Grow", OwnerUserId = mover });
                db.AccountActivities.Add(new SamAccountActivity { Id = followUp, AccountId = account, ActivityDate = today, FollowUpDate = today, FollowUpOwnerUserId = mover });
                await db.SaveChangesAsync();
            }

            var client = factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:Default", asApp);
                builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
                builder.ConfigureTestServices(services =>
                {
                    foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) || d.ServiceType == typeof(SamSyncDbContext)
                                 || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(SamSyncDbContext)))).ToList())
                        services.Remove(d);
                    services.AddDbContext<SamSyncDbContext>(o => o.UseSharedPostgres(asApp));
                    services.AddTransient<AdminRoleHandler>();
                    services.PostConfigure<AuthenticationOptions>(o =>
                    {
                        if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(AdminRoleHandler);
                    });
                });
            }).CreateBrowserClient();
            var preview = (await client.GetFromJsonAsync<JsonObject>($"/api/users/{mover}/handover?teamName=Delivery"))!;
            var items = preview["items"]!.AsArray().Select(i => i!.AsObject()).ToList();
            Assert.Equal(["case", "followUp", "planItem", "problem", "project", "projectCjt", "qbr", "renewal", "samSupport", "saving", "task"],
                items.Select(i => (string)i["type"]!).Order(StringComparer.Ordinal));
            Assert.Equal(["followUp", "planItem", "qbr", "renewal", "saving"],
                items.Where(i => (bool)i["canKeep"]!).Select(i => (string)i["type"]!).Order(StringComparer.Ordinal));

            object Payload(string team, IEnumerable<object>? handovers) => new
            {
                fullName = "Mo Vering", email = "mo@example.com", role = "Consultant", teamName = team, isActive = true, canBeAssigned = true, handovers
            };
            // Nothing chosen for work Delivery can't hold: refused, and the team stays
            var refused = await client.PutAsJsonAsync($"/api/users/{mover}", Payload("Delivery", null));
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            await using (var db = Pg()) Assert.Equal("SAM Technical", (await db.Users.SingleAsync(u => u.Id == mover)).TeamName);

            // Everything except the renewal, which Delivery may keep
            var choices = items.Where(i => (string)i["type"]! != "renewal")
                .Select(i => (object)new { type = (string)i["type"]!, id = (string)i["id"]!, toUserId = (string)i["type"]! == "projectCjt" ? joanne : taker }).ToList();
            var saved = await client.PutAsJsonAsync($"/api/users/{mover}", Payload("Delivery", choices));
            Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());

            await using (var db = Pg())
            {
                Assert.Equal("Delivery", (await db.Users.SingleAsync(u => u.Id == mover)).TeamName);
                var projects = await db.ConsultancyProjects.ToDictionaryAsync(p => p.Id, p => p.ConsultantUserId);
                Assert.Equal((taker, mover), (projects[open]!.Value, projects[done]!.Value));
                // Delivery can't be a CJT, and the one chosen is in SAM Technical, so it stays until somebody in Customer Journey takes it
                Assert.Equal(joanne, (await db.ConsultancyProjects.SingleAsync(p => p.Id == open)).CjtUserId);
                var renewals = await db.AccountRenewals.ToDictionaryAsync(r => r.Id, r => r.OwnerUserId);
                Assert.Equal((mover, mover), (renewals[renewal]!.Value, renewals[closed]!.Value));
                Assert.Equal(taker, (await db.ConsultancyTasks.SingleAsync()).AssignedUserId);
                Assert.Equal(taker, (await db.Cases.SingleAsync()).AssignedUserId);
                Assert.Equal(taker, (await db.AccountProfiles.SingleAsync()).SamSupportUserId);
                Assert.Equal(taker, (await db.AccountSavings.SingleAsync()).OwnerUserId);
                Assert.Equal(taker, (await db.Problems.SingleAsync()).OwnerUserId);
                Assert.Equal(taker, (await db.AccountPlans.SingleAsync()).QbrOwnerUserId);
                Assert.Equal(taker, (await db.AccountPlanItems.SingleAsync()).OwnerUserId);
                Assert.Equal(("Tay Kerr", taker), await db.AccountActivities.Select(a => new ValueTuple<string?, Guid?>(a.FollowUpOwner, a.FollowUpOwnerUserId)).SingleAsync());
                var audit = await db.AuditLogs.Where(a => a.Action == "WorkHandedOver").ToListAsync();
                Assert.Equal(choices.Count, audit.Count);
                Assert.All(audit, a => Assert.Contains("Team move", a.DiffJson));
                Assert.All(audit, a => Assert.Equal(AdminDemoAuthHandler.DemoAdminId, a.ActorUserId));
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(server, $"DROP DATABASE IF EXISTS {dbName} WITH (FORCE)");
        }
    }

    private sealed class AdminRoleHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()), new Claim(ClaimTypes.Role, "Admin")],
                AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }

    private static async Task Execute(string connection, string sql)
    {
        await using var source = NpgsqlDataSource.Create(connection);
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }
}
