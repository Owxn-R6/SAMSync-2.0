using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Auth;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;
using Line = SamSync.Api.Controllers.SowController.LineInput;

namespace SamSync.Api.Tests;

/// <summary>Issues #781 and #782: time taken, hours per SOW item, the time state and who needs replacing (ProjectTime, db/170).</summary>
[Collection("Real PostgreSQL")]
public sealed class ProjectTimeTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static TaskHours Done(decimal planned, decimal? taken) => new(planned, taken, true);
    private static TaskHours Open(decimal planned, decimal? taken = null) => new(planned, taken, false);

    [Fact]
    public void The_pace_needs_two_finished_tasks_and_stays_between_one_and_three()
    {
        // One finished task that took double says nothing yet
        Assert.Equal((1m, 8m), Pick(ProjectTime.Summary(false, 100, [Done(2, 4), Open(4)])));
        Assert.Equal((2m, 16m), Pick(ProjectTime.Summary(false, 100, [Done(2, 4), Done(2, 4), Open(4)])));
        // Quicker than planned never shortens what's left, and one bad one is capped
        Assert.Equal((1m, 6m), Pick(ProjectTime.Summary(false, 100, [Done(2, 1), Done(2, 1), Open(4)])));
        Assert.Equal((3m, 32m), Pick(ProjectTime.Summary(false, 100, [Done(1, 10), Done(1, 10), Open(4)])));
        // Nothing planned or nothing entered doesn't set the pace
        Assert.Equal(1m, ProjectTime.Summary(false, 100, [Done(2, 4), Done(0, 4), Done(2, null)]).Pace);
        static (decimal, decimal) Pick(ProjectTimeSummary s) => (s.Pace, s.Forecast);
    }

    [Fact]
    public void The_state_follows_the_budget()
    {
        string State(decimal budget, params TaskHours[] tasks) => ProjectTime.Summary(false, budget, tasks).State;
        // Exactly 10% over is still on track; anything past it isn't
        Assert.Equal("OnTrack", State(10, Open(11, 1)));
        Assert.Equal("AtRisk", State(10, Open(11.01m, 1)));
        Assert.Equal("Over", State(10, Open(2, 10.5m)));
        Assert.Equal("", State(0, Open(2, 5)));
        Assert.Equal("", State(1, Open(20)));
        Assert.Equal("OnTrack", State(10, Open(2, 0)));
        // A SOW-led project's budget is what its tasks plan. A finished task with no time counts in the likely total only
        var sow = ProjectTime.Summary(true, 999, [Done(2, null), Open(4, 5)]);
        Assert.Equal((6m, 5m, 1m, 7m, "AtRisk"), (sow.Budget, sow.Used, sow.Remaining, sow.Forecast, sow.State));
    }

    [Fact]
    public void A_person_needs_replacing_when_inactive_archived_or_moved_on_an_open_project()
    {
        var project = new SamConsultancyProject { StatusCode = "In Progress" };
        SharedUser Person(string team = "SAM Technical", bool active = true, bool archived = false, bool assignable = true)
            => new() { TeamName = team, IsActive = active, ArchivedAt = archived ? DateTimeOffset.UtcNow : null, CanBeAssigned = assignable };
        string Consultant(SharedUser? u) => ProjectTime.ReplaceReason(project, u, TeamWork.Projects);
        Assert.Equal(("Left", "Left"), (Consultant(Person(active: false)), Consultant(Person(archived: true))));
        Assert.Equal("Moved team", Consultant(Person("Delivery")));
        Assert.Equal("Moved team", ProjectTime.ReplaceReason(project, Person(), TeamWork.ProjectCjt));
        Assert.Equal(("", "", ""), (Consultant(Person()), Consultant(Person(assignable: false)), Consultant(null)));
        foreach (var status in new[] { "Completed", "Cancelled" })
        {
            project.StatusCode = status;
            Assert.Equal("", Consultant(Person(active: false)));
        }
        (project.StatusCode, project.ArchivedAt) = ("New", DateTimeOffset.UtcNow);
        Assert.Equal("", Consultant(Person(active: false)));
    }

    [Fact]
    public async Task A_task_on_a_project_needs_a_time_taken_to_be_completed_on_every_write()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", Roles.Admin);
        async Task<string> Refused(Task<HttpResponseMessage> call)
        {
            var res = await call;
            Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
            return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
        }
        ConsultancyTask Task_(string status, decimal? taken = null) => new() { ProjectId = "prj-001", TaskName = "New one", Status = status, EstimatedHours = 2, ActualHours = taken };

        Assert.Equal(ProjectTime.TakenFirst, await Refused(client.PostAsJsonAsync("/api/tasks", Task_("Completed"))));
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/tasks", Task_("Completed", 0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/tasks", Task_("New", 1001))).StatusCode);
        var made = (await (await client.PostAsJsonAsync("/api/tasks", Task_("New"))).Content.ReadFromJsonAsync<ConsultancyTask>())!;
        made.Status = "Completed";
        Assert.Equal(ProjectTime.TakenFirst, await Refused(client.PutAsJsonAsync($"/api/tasks/{made.Id}", made)));
        Assert.Equal(ProjectTime.TakenFirst, await Refused(client.PostAsJsonAsync("/api/tasks/bulk", new { ids = new[] { made.Id }, status = "Completed" })));
        made.ActualHours = -1;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/tasks/{made.Id}", made)).StatusCode);
        made.ActualHours = 3;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/tasks/{made.Id}", made)).StatusCode);
        // Already Completed still saves, with the time taken off again
        made.ActualHours = null;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/tasks/{made.Id}", made)).StatusCode);

        var project = (await client.GetFromJsonAsync<List<ConsultancyProject>>("/api/consultancy"))!.Single(p => p.Id == "prj-001");
        Assert.NotNull(project.Time);
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Sow_hours_time_taken_and_the_flags_work_on_a_database_built_by_the_scripts()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent!;
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            var scripts = Directory.GetFiles(Path.Combine(dir.FullName, "db"), "*.sql")
                .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f))).Order(StringComparer.Ordinal).ToList();
            var newest = scripts.Single(s => Path.GetFileName(s).StartsWith("170_", StringComparison.Ordinal));
            foreach (var script in scripts.Where(s => string.CompareOrdinal(Path.GetFileName(s), "170") < 0)) await Execute(connection, await File.ReadAllTextAsync(script));

            // What the code before this deploy writes and reads, on a database at 169 and after 170 has run twice
            const string OldWrites = """
                INSERT INTO shared.accounts (id, name) VALUES (gen_random_uuid(), 'Old co ' || gen_random_uuid());
                INSERT INTO samsync.consultancy_projects (account_id, project_name) SELECT id, 'Old' FROM shared.accounts LIMIT 1;
                INSERT INTO samsync.consultancy_tasks (project_id, task_name, estimated_hours) SELECT id, 'Old task', 2 FROM samsync.consultancy_projects LIMIT 1;
                SELECT estimated_hours, status_code FROM samsync.consultancy_tasks;
                SELECT kind, item_type, item, quantity FROM samsync.sow_lines;
                """;
            await Execute(connection, OldWrites);
            var sql = await File.ReadAllTextAsync(newest);
            await Execute(connection, sql);
            await Execute(connection, sql);
            await Execute(connection, OldWrites);

            await Scenario(connection);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Scenario(string connection)
    {
        await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
        var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Lee Lead", Email = "lead@example.test", TeamName = "SAM Technical", IsActive = true, CanBeAssigned = true };
        var cjt = new SharedUser { Id = Guid.NewGuid(), FullName = "Cam Journey", Email = "cam@example.test", TeamName = "Customer Journey", IsActive = true, CanBeAssigned = true };
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso", IsActive = true };
        var alex = new SharedContact { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "Alex Doe", AccountPermission = "User" };
        db.AddRange(lead, cjt, account);
        await db.SaveChangesAsync();
        db.Add(alex);
        await db.SaveChangesAsync();

        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);
        var sow = new SowController(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext { User = new(new ClaimsIdentity([new(ClaimTypes.Email, lead.Email), new(ClaimTypes.Role, Roles.Lead)], "test")) } },
        };
        var project = await repo.CreateProjectAsync(new ConsultancyProject
        {
            AccountId = account.Id.ToString(), ProjectName = "Rollout", WorkType = "Implementation", ConsultantUserId = lead.Id.ToString(), CjtUserId = cjt.Id.ToString()
        }, lead.Email);
        var id = Guid.Parse(project.Id);
        Assert.Equal((2m, 0m, ""), (project.Time!.Budget, project.Time.Used, project.Time.State));

        var today = LondonClock.Today();
        Line Item(string kind, string type, string? item = null, int? quantity = null, decimal? hours = null, Guid? takes = null)
            => new(kind, type, item, quantity, takes is null ? null : "Changed", today, alex.Id, takes, hours);
        async Task<JsonElement> Add(params Line[] lines) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await sow.Add(id, new(lines), default)).Value, JsonSerializerOptions.Web);
        async Task<List<ConsultancyTask>> Tasks() => (await repo.GetTasksAsync()).Where(t => t.ProjectId == project.Id).ToList();
        async Task<ConsultancyTask> By(string key) => (await Tasks()).Single(t => t.SowKey == key);
        async Task<ConsultancyTask> Change(string key, Action<ConsultancyTask> edit)
        {
            var task = await By(key);
            edit(task);
            return (await repo.UpdateTaskAsync(task.Id, task, lead.Email))!;
        }
        Guid LineId(JsonElement detail, string item) => detail.GetProperty("lines").EnumerateArray()
            .Single(l => l.GetProperty("item").GetString() == item && !l.GetProperty("takenBack").GetBoolean() && l.GetProperty("kind").GetString() == "Agreed").GetProperty("id").GetGuid();

        // Rule 1: the line's hours plan its "Set up" task; blank is the usual; Extenders are each; tests keep theirs
        Assert.Equal(400, ((ObjectResult)await sow.Add(id, new([Item("Agreed", "Platform", "Big", hours: 1001)]), default)).StatusCode);
        var made = await Add(Item("Agreed", "Platform", "Snow Atlas", hours: 6), Item("Agreed", "Connector", "AWS"), Item("Agreed", "Connector", "Jira", hours: 0),
            Item("Agreed", "Extenders", quantity: 2, hours: 3), Item("Agreed", "Devices", quantity: 9, hours: 5));
        var tasks = (await Tasks()).ToDictionary(t => t.SowKey, t => t.EstimatedHours);
        Assert.Equal([6m, 1m, 0m, 3m, 3m, 0.5m], new[] { "platform:snow atlas", "connector:aws", "connector:jira", "extender:1", "extender:2", "test:platform:snow atlas" }.Select(k => tasks[k]));
        Assert.Equal(tasks.Values.Sum(), made.GetProperty("totalHours").GetDecimal());
        Assert.Equal((4, 1), (made.GetProperty("defaultHours").GetProperty("Platform").GetInt32(), made.GetProperty("defaultHours").GetProperty("SSO").GetInt32()));
        Assert.Equal(JsonValueKind.Null, made.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("itemType").GetString() == "Devices").GetProperty("hours").ValueKind);

        // Rule 2: agreed again with other hours re-plans a New task with no time; one with time keeps its plan
        await Change("connector:aws", t => t.ActualHours = 0.5m);
        made = await Add(Item("Taken back", "Connector", takes: LineId(made, "AWS")), Item("Agreed", "Connector", "AWS", hours: 8),
            Item("Taken back", "Platform", takes: LineId(made, "Snow Atlas")), Item("Agreed", "Platform", "Snow Atlas", hours: 7));
        Assert.Equal((1m, 7m), ((await By("connector:aws")).EstimatedHours, (await By("platform:snow atlas")).EstimatedHours));
        // A hand-edited plan stays when something else changes
        await Change("connector:jira", t => t.EstimatedHours = 2.5m);
        await Add(Item("Agreed", "Other", "Training", hours: 2));
        Assert.Equal((2.5m, 2m), ((await By("connector:jira")).EstimatedHours, (await By("other:training")).EstimatedHours));

        // Rule 5: time can go in before signing, and doesn't lock the SOW. Every change is audited with before and after
        await Change("connector:aws", t => t.ActualHours = 2);
        Assert.False((await By("connector:aws")).PlanFixed);
        var audit = (await db.AuditLogs.AsNoTracking().Where(a => a.Action == "TaskUpdated").OrderByDescending(a => a.OccurredAt).FirstAsync()).DiffJson!;
        Assert.Matches("\"from\": ?0.5", audit);
        Assert.Matches("\"to\": ?2", audit);

        // Rule 3: once locked, a SOW task's plan is fixed; a task added by hand stays editable
        await Add(new Line(SamSowLine.Signed, null, null, null, null, today, alex.Id, null));
        await Change("platform:snow atlas", t => t.BookedDate = "2027-03-04");
        Assert.True((await By("platform:snow atlas")).PlanFixed);
        Assert.Equal(ProjectTime.PlanIsFixed, (await Assert.ThrowsAsync<SowRefusedException>(() => Change("platform:snow atlas", t => t.EstimatedHours = 9))).Message);
        db.ChangeTracker.Clear();
        var hand = await repo.CreateTaskAsync(new ConsultancyTask { ProjectId = project.Id, TaskName = "Workshop", EstimatedHours = 1 }, lead.Email);
        hand.EstimatedHours = 3;
        Assert.Equal((false, 3m), ((await repo.UpdateTaskAsync(hand.Id, hand, lead.Email))!.PlanFixed, (await repo.UpdateTaskAsync(hand.Id, hand, lead.Email))!.EstimatedHours));

        // Rule 4
        Assert.Equal(ProjectTime.TakenFirst, (await Assert.ThrowsAsync<SowRefusedException>(() => Change("platform:snow atlas", t => t.Status = "Completed"))).Message);
        db.ChangeTracker.Clear();

        // Rules 6-9: two finished tasks that ran over make the rest likely to
        await Change("platform:snow atlas", t => (t.Status, t.ActualHours) = ("Completed", 14));
        await Change("connector:aws", t => (t.Status, t.ActualHours) = ("Completed", 2));
        var listed = (await repo.GetProjectsAsync()).Single(p => p.Id == project.Id);
        Assert.Equal((16m, 2m, "AtRisk"), (listed.Time!.Used, listed.Time.Pace, listed.Time.State));
        Assert.Equal(listed.Time.Budget - 16, listed.Time.Remaining);

        // The customer sees the total only: no task the SOW made prints its hours in a generated document
        var document = await new DocumentDataResolver().ResolveAsync(db, new DocumentResolveRequest { AccountId = account.Id, DocumentId = Guid.NewGuid() });
        var printed = document.GetCollection("tasks").ToDictionary(r => r.Get("Document_Task"), r => r.Get("Document_TaskVersion"));
        Assert.Equal(("Standard", "Standard", "3h"), (printed["Set up Snow Atlas"], printed["Set up AWS connector"], printed["Workshop"]));

        // A new version keeps each line's hours
        var next = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await sow.NewVersion(id, default)).Value, JsonSerializerOptions.Web);
        var copied = next.GetProperty("lines").EnumerateArray().Where(l => l.GetProperty("version").GetInt32() == 2)
            .ToDictionary(l => l.GetProperty("itemType").GetString() + l.GetProperty("item").GetString(), l => l.GetProperty("hours").ValueKind == JsonValueKind.Null ? (decimal?)null : l.GetProperty("hours").GetDecimal());
        Assert.Equal([7m, 8m, 0m, 3m, 2m], new[] { "PlatformSnow Atlas", "ConnectorAWS", "ConnectorJira", "Extenders", "OtherTraining" }.Select(k => copied[k]!.Value));
        Assert.True(next.GetProperty("totalHours").GetDecimal() > 0);

        // Rule 11: worked out on read, and the name stays
        Assert.Equal((false, false), (listed.ConsultantNeedsReplacing, listed.CjtNeedsReplacing));
        await db.Users.Where(u => u.Id == lead.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false));
        await db.Users.Where(u => u.Id == cjt.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.TeamName, "Delivery"));
        listed = (await repo.GetProjectsAsync()).Single(p => p.Id == project.Id);
        Assert.Equal((true, "Left", "Lee Lead"), (listed.ConsultantNeedsReplacing, listed.ConsultantReplaceReason, listed.Consultant));
        Assert.Equal((true, "Moved team", "Cam Journey"), (listed.CjtNeedsReplacing, listed.CjtReplaceReason, listed.Cjt));
    }
}
