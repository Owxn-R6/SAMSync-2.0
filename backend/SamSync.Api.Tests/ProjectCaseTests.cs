using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSync.TestSupport;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issues #654 and #663: cases raised from a consultancy project, and activities logged from a case or project.</summary>
public sealed class ProjectCaseTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> app, string role)
    {
        var c = app.CreateClient();
        c.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        c.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return c;
    }

    [Theory]
    [InlineData(Roles.Admin, true)]
    [InlineData(Roles.Lead, true)]
    [InlineData(Roles.Consultant, true)]
    [InlineData(Roles.Support, false)]
    [InlineData(Roles.Cjt, false)]
    [InlineData(Roles.ReadOnly, false)]
    public async Task Only_consultants_leads_and_admins_raise_a_case_from_a_project(string role, bool may)
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var client = Client(app, role);
        var project = (await client.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.First();
        var response = await client.PostAsJsonAsync($"/api/consultancy/{project.Id}/cases",
            new SupportCase { ShortDescription = "Fix the connector", Description = "From the healthcheck", AccountName = "Someone else" });
        if (!may)
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            return;
        }
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<SupportCase>())!;
        // The customer comes from the project, not the request, and it's a Sync case that isn't in ServiceNow
        Assert.Equal((project.Id, project.AccountName, "From the healthcheck"), (created.ConsultancyProjectId, created.AccountName, created.Description));
        Assert.Equal((CaseRules.Internal, ""), (created.CaseSource, created.ServiceNowId));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/consultancy/nope/cases", new SupportCase { ShortDescription = "x" })).StatusCode);
    }

    [Fact]
    public async Task The_link_cant_be_set_or_changed_through_the_cases_endpoints()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var support = Client(app, Roles.Support);
        var response = await support.PostAsJsonAsync("/api/cases", new SupportCase { ShortDescription = "x", ConsultancyProjectId = "prj-1" });
        var created = (await response.Content.ReadFromJsonAsync<SupportCase>())!;
        Assert.Null(created.ConsultancyProjectId);
        created.ConsultancyProjectId = "prj-1";
        var updated = await (await support.PutAsJsonAsync($"/api/cases/{created.Id}", created)).Content.ReadFromJsonAsync<SupportCase>();
        Assert.Null(updated!.ConsultancyProjectId);
    }

    [Fact]
    public async Task An_activity_links_only_to_its_own_customers_case_or_project()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var admin = Client(app, Roles.Admin);
        var project = (await admin.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.First();
        var other = (await admin.GetFromJsonAsync<List<Account>>("/api/accounts"))!.First(a => a.Id != project.AccountId);
        AccountActivity Activity(string accountId) => new()
        {
            AccountId = accountId, Type = "Call", Date = "2026-12-01", Summary = "Catch-up", ConsultancyProjectId = project.Id,
        };
        var mine = await (await admin.PostAsJsonAsync("/api/activities", Activity(project.AccountId))).Content.ReadFromJsonAsync<AccountActivity>();
        Assert.Equal(project.Id, mine!.ConsultancyProjectId);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/activities", Activity(other.Id))).StatusCode);
        var badCase = Activity(project.AccountId);
        badCase.CaseId = "nope";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/activities", badCase)).StatusCode);
    }

    [Fact]
    public async Task The_database_keeps_the_links_and_a_sync_cases_description()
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
            var accountId = Guid.NewGuid();
            db.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);
            const string Actor = "lee@example.test";

            var project = await repo.CreateProjectAsync(new ConsultancyProject { AccountId = accountId.ToString(), ProjectName = "Healthcheck" }, Actor);
            var created = await repo.CreateCaseAsync(new SupportCase { ShortDescription = "Help", Description = "Outcome", ConsultancyProjectId = project.Id }, Actor);
            await repo.CreateActivityAsync(new AccountActivity
            {
                AccountId = accountId.ToString(), Type = "Call", Date = "2026-12-01", Summary = "Catch-up", CaseId = created.Id, ConsultancyProjectId = project.Id,
            }, Actor);
            db.ChangeTracker.Clear();

            var saved = (await repo.GetCasesAsync()).Single();
            Assert.Equal((project.Id, accountId.ToString(), "Outcome"), (saved.ConsultancyProjectId, saved.AccountId, saved.Description));
            // A save without a description leaves it, and never moves the link
            saved.Description = null;
            saved.ConsultancyProjectId = null;
            var updated = await repo.UpdateCaseAsync(saved.Id, saved, Actor);
            Assert.Equal((project.Id, "Outcome"), (updated!.ConsultancyProjectId, updated.Description));
            var activity = (await repo.GetActivitiesAsync(null, null)).Single();
            Assert.Equal((created.Id, project.Id), (activity.CaseId, activity.ConsultancyProjectId));
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
