using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSync.Api.Models;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #486: work only goes to active users who can be assigned it, picked by id. Someone already on a record stays
/// there after they leave or stop being assignable, so the record still saves.
/// </summary>
public sealed class PeopleAssignmentApiTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> f, string role = "Admin")
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    [Fact]
    public async Task A_team_limits_new_assignments_to_its_work_and_keeps_who_a_record_has()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var users = isolated.Services.GetRequiredService<InMemoryStore>().Users;
        async Task<HttpStatusCode> Put<T>(string url, T body) => (await client.PutAsJsonAsync(url, body)).StatusCode;

        // usr-002 has the project and moves to Customer Journey
        users.Single(u => u.Id == "usr-002").TeamName = "Customer Journey";
        var project = (await client.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.Single(p => p.Id == "prj-001");
        Assert.Equal(HttpStatusCode.OK, await Put("/api/consultancy/prj-001", project));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/consultancy", new ConsultancyProject { AccountId = "acc-001", ProjectName = "X", ConsultantUserId = "usr-002" })).StatusCode);
        var renewal = (await client.GetFromJsonAsync<List<AccountRenewal>>("/api/renewals"))!.Single(r => r.Id == "ren-001");
        renewal.OwnerUserId = "usr-002";
        Assert.Equal(HttpStatusCode.OK, await Put("/api/renewals/ren-001", renewal));

        var moved = (await client.GetFromJsonAsync<System.Text.Json.Nodes.JsonArray>("/api/users"))!.Single(u => (string)u!["id"]! == "usr-002")!;
        Assert.Equal(["tasks", "cjtContact", "renewals", "accountPlans", "followUps", "projectCjt"], moved["workKinds"]!.AsArray().Select(k => (string)k!));

        // No team: as before
        users.Single(u => u.Id == "usr-002").TeamName = null;
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/consultancy", new ConsultancyProject { AccountId = "acc-001", ProjectName = "Y", ConsultantUserId = "usr-002", CjtUserId = "usr-004" })).StatusCode);
    }

    [Fact]
    public async Task A_new_project_needs_a_cjt_from_customer_journey_and_keeps_one_once_set()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var users = isolated.Services.GetRequiredService<InMemoryStore>().Users;
        async Task<ConsultancyProject> Saved() => (await client.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.Single(p => p.Id == "prj-001");
        async Task<HttpStatusCode> Put(ConsultancyProject p) => (await client.PutAsJsonAsync("/api/consultancy/prj-001", p)).StatusCode;
        async Task<HttpResponseMessage> New(string cjt, decimal hours = 1) => await client.PostAsJsonAsync("/api/consultancy",
            new ConsultancyProject { AccountId = "acc-001", ProjectName = "X", CjtUserId = cjt, EstimatedHours = hours });

        var none = await New("");
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Contains("Pick the CJT who manages this project.", await none.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await New("usr-002")).StatusCode);   // not Customer Journey
        users.Single(u => u.Id == "usr-002").TeamName = null;
        Assert.Equal(HttpStatusCode.BadRequest, (await New("usr-002")).StatusCode);   // no team isn't enough
        Assert.Equal(HttpStatusCode.BadRequest, (await New("usr-004", 4320)).StatusCode);
        var created = await (await New("usr-004", 22.5m)).Content.ReadFromJsonAsync<ConsultancyProject>();
        Assert.Equal(("Jordan Blake", 22.5m), (created!.Cjt, created.EstimatedHours));

        // An older project with none saves, and takes one; after that it can be changed but not removed
        var project = await Saved();
        Assert.Equal("", project.CjtUserId);
        Assert.Equal(HttpStatusCode.OK, await Put(project));
        project.EstimatedHours = 4320;
        Assert.Equal(HttpStatusCode.BadRequest, await Put(project));
        (project.EstimatedHours, project.CjtUserId) = (24, "usr-004");
        Assert.Equal(HttpStatusCode.OK, await Put(project));
        project.CjtUserId = "";
        Assert.Equal(HttpStatusCode.BadRequest, await Put(project));

        users.Single(u => u.Id == "usr-004").IsActive = false;   // has left, and stays on the record
        Assert.Equal(HttpStatusCode.OK, await Put(await Saved()));
    }

    [Fact]
    public async Task Users_say_whether_they_can_be_assigned()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        isolated.Services.GetRequiredService<InMemoryStore>().Users.Single(u => u.Id == "usr-004").CanBeAssigned = false;
        var users = await Client(isolated).GetFromJsonAsync<List<AppUser>>("/api/users");
        Assert.False(users!.Single(u => u.Id == "usr-004").CanBeAssigned);
        Assert.True(users!.Single(u => u.Id == "usr-002").CanBeAssigned);
    }

    [Fact]
    public async Task Each_kind_of_record_refuses_someone_who_cant_be_assigned_and_keeps_who_it_has()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var users = isolated.Services.GetRequiredService<InMemoryStore>().Users;
        users.Single(u => u.Id == "usr-004").CanBeAssigned = false;  // can't be given work
        users.Single(u => u.Id == "usr-005").IsActive = false;       // has left

        async Task<HttpStatusCode> Put<T>(string url, T body) => (await client.PutAsJsonAsync(url, body)).StatusCode;
        async Task<HttpStatusCode> Post<T>(string url, T body) => (await client.PostAsJsonAsync(url, body)).StatusCode;

        var project = (await client.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.Single(p => p.Id == "prj-001");
        Assert.Equal("usr-002", project.ConsultantUserId);
        foreach (var nobody in new[] { "usr-004", "usr-005", "not-a-user" })
        {
            project.ConsultantUserId = nobody;
            Assert.Equal(HttpStatusCode.BadRequest, await Put("/api/consultancy/prj-001", project));
        }
        project.ConsultantUserId = "usr-003";
        Assert.Equal(HttpStatusCode.OK, await Put("/api/consultancy/prj-001", project));
        Assert.Equal("Samira Patel", (await client.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.Single(p => p.Id == "prj-001").Consultant);
        Assert.Equal(HttpStatusCode.BadRequest, await Post("/api/consultancy", new ConsultancyProject { AccountId = "acc-001", ProjectName = "X", ConsultantUserId = "usr-004" }));

        var task = (await client.GetFromJsonAsync<List<ConsultancyTask>>("/api/tasks"))!.Single(t => t.Id == "tsk-001");
        task.AssignedUserId = "usr-004";
        Assert.Equal(HttpStatusCode.BadRequest, await Put("/api/tasks/tsk-001", task));
        Assert.Equal(HttpStatusCode.BadRequest, await Post("/api/tasks", new ConsultancyTask { TaskName = "T", AssignedUserId = "usr-005" }));
        Assert.Equal(HttpStatusCode.NotFound, await Put("/api/tasks/no-such-task", task));

        var doc = (await client.GetFromJsonAsync<List<SamDocument>>("/api/documents"))!.Single(d => d.Id == "doc-001");
        doc.ConsultantUserId = "usr-004";
        Assert.Equal(HttpStatusCode.BadRequest, await Put("/api/documents/doc-001", doc));

        var supportCase = (await client.GetFromJsonAsync<List<SupportCase>>("/api/cases"))!.Single(c => c.Id == "cas-001");
        supportCase.AssignedUserId = "usr-004";
        Assert.Equal(HttpStatusCode.BadRequest, await Put("/api/cases/cas-001", supportCase));

        var renewal = (await client.GetFromJsonAsync<List<AccountRenewal>>("/api/renewals"))!.Single(r => r.Id == "ren-001");
        renewal.OwnerUserId = "usr-004";
        Assert.Equal(HttpStatusCode.BadRequest, await Put("/api/renewals/ren-001", renewal));

        var activity = new AccountActivity { AccountId = "acc-001", Type = "Call", Date = "2026-01-01", Summary = "S", FollowUpOwnerUserId = "usr-004" };
        Assert.Equal(HttpStatusCode.BadRequest, await Post("/api/activities", activity));
        activity.FollowUpOwnerUserId = "usr-002";
        var created = await (await client.PostAsJsonAsync("/api/activities", activity)).Content.ReadFromJsonAsync<AccountActivity>();
        Assert.Equal("Alex Mercer", created!.FollowUpOwner);

        // Once they can't be assigned, the people already on records stay, and those records still save
        users.Single(u => u.Id == "usr-002").CanBeAssigned = false;
        users.Single(u => u.Id == "usr-003").IsActive = false;
        Assert.Equal(HttpStatusCode.OK, await Put("/api/consultancy/prj-001", (await client.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.Single(p => p.Id == "prj-001")));
        Assert.Equal(HttpStatusCode.OK, await Put("/api/tasks/tsk-001", (await client.GetFromJsonAsync<List<ConsultancyTask>>("/api/tasks"))!.Single(t => t.Id == "tsk-001")));
        Assert.Equal(HttpStatusCode.OK, await Put("/api/cases/cas-001", (await client.GetFromJsonAsync<List<SupportCase>>("/api/cases"))!.Single(c => c.Id == "cas-001")));
        Assert.Equal(HttpStatusCode.OK, await Put($"/api/activities/{created.Id}", created));
        Assert.Equal("Alex Mercer", (await client.GetFromJsonAsync<List<ConsultancyTask>>("/api/tasks"))!.Single(t => t.Id == "tsk-001").AssignedTo);
    }

    [Fact]
    public async Task Bulk_case_assignment_takes_a_user_id_who_can_be_assigned()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var store = isolated.Services.GetRequiredService<InMemoryStore>();
        store.Users.Single(u => u.Id == "usr-004").CanBeAssigned = false;
        // A case raised in Sync: ServiceNow owns the sample case's assignee (issue #693).
        var sample = store.Cases.Single(c => c.Id == "cas-001");
        (sample.CaseSource, sample.ServiceNowId) = ("Internal", "");

        var refused = await client.PostAsJsonAsync("/api/bulk-update", new { recordType = "cases", ids = new[] { "cas-001" }, changes = new { assignedUserId = "usr-004" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var done = await client.PostAsJsonAsync("/api/bulk-update", new { recordType = "cases", ids = new[] { "cas-001" }, changes = new { assignedUserId = "usr-002" } });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal("Alex Mercer", (await client.GetFromJsonAsync<List<SupportCase>>("/api/cases"))!.Single(c => c.Id == "cas-001").AssignedUser);
    }
}
