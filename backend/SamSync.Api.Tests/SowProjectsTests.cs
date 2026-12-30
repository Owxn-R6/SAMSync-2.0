using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;
using Line = SamSync.Api.Controllers.SowController.LineInput;

namespace SamSync.Api.Tests;

/// <summary>Issues #770-#773: a project's statement of work drives its tasks (SowRules, db/168).</summary>
[Collection("Real PostgreSQL")]
public sealed class SowProjectsTests
{
    private static SamSowLine L(string kind, string type = "", string item = "", int? quantity = null)
        => new() { Id = Guid.NewGuid(), Kind = kind, ItemType = type, Item = item, Quantity = quantity };

    private static readonly SamSowLine[] Everything =
    [
        L("Agreed", "Connector", "Microsoft 365"), L("Agreed", "Extenders", quantity: 2), L("Agreed", "SSO", "Okta"), L("Agreed", "Platform", "Snow Atlas"),
        L("Agreed", "Other", "Training"), L("Agreed", "Devices", quantity: 500), L("Agreed", "Connector", "AWS"), L("Left out", "Connector", "aws"),
    ];
    private const string Build = "Create the statement of work|2;";
    private const string Items = "Set up Snow Atlas|4;Set up single sign-on and user access (Okta)|1;Set up Extender 1|1;Set up Extender 2|1;Set up Microsoft 365 connector|1;Training|1;"
        + "Test Snow Atlas|0.5;Test user access after single sign-on|0.5;Test Extender 1|0.5;Test Extender 2|0.5;Test Microsoft 365 connector|0.5;Create the build sheet|2";

    public static TheoryData<string, SamSowLine[], bool, string> Lists => new()
    {
        { "Implementation", [], false, "Create the statement of work|2" },
        { "Implementation", [L("Not included", "Other", "Oracle")], false, "Create the statement of work|2" },
        { "Implementation", Everything, false, Build + Items },
        { "Implementation", [], true, Build + "Kick-Off & Architecture Design Workshop|4;Core Server / Connector Deployment|8;Discovery & Inventory Source Integration|6;UAT Validation & Knowledge Transfer|4;Production Handover & Closure|2;Create the build sheet|2" },
        { "Scoping", [L("Agreed", "Devices", quantity: 1)], false, Build + "Scoping & Requirements Review|2;Create the build sheet|2" },
        { "Upgrade", [], true, Build + "Pre-Upgrade Snapshot & Compatibility Check|2;Staging Upgrade & Smoke Tests|4;Production Maintenance Window Upgrade|4;Connector & Data Feed Verification|2;Post-Upgrade Sign-Off|2;Create the build sheet|2" },
        { "Implementation", [L("Agreed", "Extenders", quantity: 20), L("Added", "Extenders", quantity: 5)], false, Build + "Set up 25 Extenders|25;Test 25 Extenders|12.5;Create the build sheet|2" },
        { "Implementation", [L("Agreed", "Extenders", quantity: 3), L("Left out", "Extenders", quantity: 2)], false, Build + "Set up Extender 1|1;Test Extender 1|0.5;Create the build sheet|2" },
    };

    [Theory]
    [MemberData(nameof(Lists))]
    public void The_task_list_and_its_order(string workType, SamSowLine[] lines, bool overridden, string expected)
    {
        var tasks = SowRules.Tasks(workType, null, lines, overridden);
        Assert.Equal(expected, string.Join(";", tasks.Select(t => FormattableString.Invariant($"{t.Name}|{t.Hours:0.##}"))));
        Assert.Equal(tasks.Select(t => t.SortOrder).Order(), tasks.Select(t => t.SortOrder));
        Assert.Equal(tasks.Count, tasks.Select(t => t.Key).Distinct().Count());
    }

    [Fact]
    public void An_admin_template_replaces_the_standard_steps()
    {
        var template = new ProjectTemplate(Guid.NewGuid(), "Quick", [new("Contoso step", 3, 7)]);
        Assert.Equal(["Create the statement of work", "Contoso step", "Create the build sheet"], SowRules.Tasks("Upgrade", template, [], true).Select(t => t.Name));
        var twice = template with { Tasks = [new("Contoso step", 3, 7), new("contoso step", 5, 7)] };
        Assert.Equal([3m, 5m], SowRules.Tasks("Upgrade", twice, [], true).Where(t => t.Key.StartsWith("step:")).Select(t => t.Hours));
    }

    private static ClaimsPrincipal User(string email, string role)
        => new(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.Role, role)], "test"));

    private static T Signed<T>(T controller, ClaimsPrincipal user) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
        return controller;
    }

    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 0 };
    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);
    private static string Error(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(r).Value, JsonSerializerOptions.Web).GetProperty("error").GetString()!;
    private static async Task<string> Refused(Func<Task> write) => (await Assert.ThrowsAsync<SowRefusedException>(write)).Message;

    [Fact]
    public async Task The_rules_hold_on_a_database_built_by_the_scripts()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            var scripts = Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
                .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f))).Order(StringComparer.Ordinal).ToList();
            foreach (var script in scripts) await Execute(connection, await File.ReadAllTextAsync(script));
            await Execute(connection, await File.ReadAllTextAsync(scripts.Single(s => Path.GetFileName(s).StartsWith("168_", StringComparison.Ordinal))));
            await Scenario(connection);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Scenario(string connection)
    {
        SamSyncDbContext Open() => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
        await using var db = Open();
        var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Lee Lead", Email = "lead@example.test", TeamName = "SAM Technical", IsActive = true, CanBeAssigned = true };
        var ann = new SharedUser { Id = Guid.NewGuid(), FullName = "Ann Intel", Email = "ann@example.test", TeamName = "SAM Intelligence", IsActive = true, CanBeAssigned = true };
        var noTeam = new SharedUser { Id = Guid.NewGuid(), FullName = "Nat None", Email = "nat@example.test", IsActive = true, CanBeAssigned = true };
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso", IsActive = true };
        var alex = new SharedContact { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "Alex Doe", AccountPermission = "User" };
        db.AddRange(lead, ann, noTeam, account);
        await db.SaveChangesAsync();
        db.Add(alex);
        await db.SaveChangesAsync();

        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);
        var sow = Signed(new SowController(new ServiceCollection().AddSingleton(db).BuildServiceProvider()), User(lead.Email, Roles.Lead));
        var tasksApi = Signed(new TasksController(repo), User(lead.Email, Roles.Lead));
        async Task<List<ConsultancyTask>> Tasks(string projectId) => (await repo.GetTasksAsync()).Where(t => t.ProjectId == projectId).ToList();
        Task<ConsultancyProject> Create(string projectName) => repo.CreateProjectAsync(new ConsultancyProject { AccountId = account.Id.ToString(), ProjectName = projectName, WorkType = "Implementation", ConsultantUserId = lead.Id.ToString() }, lead.Email);
        var today = LondonClock.Today();
        Line Item(string kind, string type, string? item = null, int? quantity = null, string? why = null) => new(kind, type, item, quantity, why, today, alex.Id, null);
        var signature = new Line(SamSowLine.Signed, null, null, null, null, today, alex.Id, null);
        Task<IActionResult> Add(Guid id, params Line[] lines) => sow.Add(id, new SowController.AddInput(lines), default);
        ConsultancyTask By(List<ConsultancyTask> list, string key) => list.Single(t => t.SowKey == key);
        async Task<ConsultancyTask?> Change(ConsultancyTask task, Action<ConsultancyTask> edit)
        {
            var copy = JsonSerializer.Deserialize<ConsultancyTask>(JsonSerializer.Serialize(task))!;
            edit(copy);
            return await repo.UpdateTaskAsync(copy.Id, copy, lead.Email);
        }

        // Rule 1: created as New, with the SOW task alone
        Assert.Contains("starts as New", await Refused(() => repo.CreateProjectAsync(new ConsultancyProject { AccountId = account.Id.ToString(), ProjectName = "No", Status = "In Progress" }, lead.Email)));
        var project = await Create("Rollout");
        var id = Guid.Parse(project.Id);
        Assert.Equal((true, "None"), (project.SowRequired, project.SowState));
        var only = Assert.Single(await Tasks(project.Id));
        Assert.Equal(("sow", 2m, "Lee Lead", 1, "", (string?)null), (only.SowKey, only.EstimatedHours, only.AssignedTo, only.SowVersion, only.BookedDate, only.BlockedReason));

        // Rule 2: nothing else, and the project stays New
        Assert.Equal(SowRules.CreateFirst, await Refused(() => repo.CreateTaskAsync(new ConsultancyTask { ProjectId = project.Id, TaskName = "Early" }, lead.Email)));
        project.Status = "In Progress";
        Assert.Equal(SowRules.CreateBeforeMoving, await Refused(() => repo.UpdateProjectAsync(project.Id, project, lead.Email)));
        project.Status = "New";

        // Rule 3: the lines make the tasks; editing adds and archives, and a task that stays keeps what was typed
        Assert.Equal(SowController.SignNeedsItem, Error(await Add(id, signature)));
        var made = Body(await Add(id, Item("Agreed", "Platform", "Snow Atlas"), Item("Agreed", "Connector", "Microsoft 365"), Item("Agreed", "Connector", "AWS")));
        Assert.Equal((1, "Created", true, false), (made.GetProperty("version").GetInt32(), made.GetProperty("state").GetString(), made.GetProperty("required").GetBoolean(), made.GetProperty("locked").GetBoolean()));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (made.GetProperty("override").ValueKind, made.GetProperty("suggested").ValueKind));
        var list = await Tasks(project.Id);
        Assert.Equal(["sow", "platform:snow atlas", "connector:aws", "connector:microsoft 365", "test:platform:snow atlas", "test:connector:aws", "test:connector:microsoft 365", "build"], list.Select(t => t.SowKey));
        Assert.All(list, t => Assert.Equal("", t.BookedDate));
        await Change(By(list, "connector:microsoft 365"), t => { t.TaskName = "Mine"; t.EstimatedHours = 7.5m; });
        var awsLine = made.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("item").GetString() == "AWS").GetProperty("id").GetGuid();
        Body(await Add(id, new Line(SamSowLine.TakenBack, null, null, null, "Wrong", today, null, awsLine), Item("Agreed", "Extenders", quantity: 1)));
        list = await Tasks(project.Id);
        Assert.Equal(["sow", "platform:snow atlas", "extender:1", "connector:microsoft 365", "test:platform:snow atlas", "test:extender:1", "test:connector:microsoft 365", "build"], list.Select(t => t.SowKey));
        Assert.Equal(("Mine", 7.5m), (By(list, "connector:microsoft 365").TaskName, By(list, "connector:microsoft 365").EstimatedHours));

        // Rule 9: one typed by hand sits before testing
        var hand = await repo.CreateTaskAsync(new ConsultancyTask { ProjectId = project.Id, TaskName = "Workshop", AssignedUserId = lead.Id.ToString() }, lead.Email);
        Assert.Equal(1, hand.SowVersion);
        Assert.Equal("Workshop", (await Tasks(project.Id))[4].TaskName);

        // Rule 10: SAM Technical only
        foreach (var who in new[] { ann.Id, noTeam.Id })
            Assert.Equal(SowRules.WrongTeam, await Refused(() => repo.CreateTaskAsync(new ConsultancyTask { ProjectId = project.Id, TaskName = "x", AssignedUserId = who.ToString() }, lead.Email)));

        // Rule 4: nothing booked or completed until signed, except the SOW task
        var connector = By(await Tasks(project.Id), "connector:microsoft 365");
        Assert.Equal(SowRules.SignFirst, connector.BlockedReason);
        Assert.Equal(SowRules.SignFirst, await Refused(() => Change(connector, t => t.BookedDate = "2027-03-04")));
        Assert.Equal(SowRules.SignFirst, await Refused(() => Change(connector, t => t.Status = "Completed")));
        Assert.Equal("Completed", (await Change(By(await Tasks(project.Id), "sow"), t => (t.Status, t.ActualHours) = ("Completed", 2)))!.Status);
        project.Status = "Completed";
        Assert.Equal(SowRules.SignBeforeCompleting, await Refused(() => repo.UpdateProjectAsync(project.Id, project, lead.Email)));
        project.Status = "In Progress";
        Assert.Equal("Created", (await repo.UpdateProjectAsync(project.Id, project, lead.Email))!.SowState);
        // A task can't be slipped out to be completed somewhere else
        var free = await Create("Elsewhere");
        Assert.Equal(SowRules.CantMove, await Refused(() => Change(connector, t => t.ProjectId = free.Id)));

        // The bulk path: one blocked task and nothing is saved
        var bulk = new BulkTaskRequest([By(await Tasks(project.Id), "sow").Id, connector.Id], null, null, "2027-03-04");
        Assert.Equal(SowRules.SignFirst, await Refused(() => tasksApi.BulkUpdate(bulk, default)));
        db.ChangeTracker.Clear();
        Assert.All(await Tasks(project.Id), t => Assert.Equal("", t.BookedDate));

        // Rule 5: signed, booked, locked. It stays locked when the booking is taken off
        Assert.Equal("Signed", Body(await Add(id, signature)).GetProperty("state").GetString());
        var booked = (await Change(connector, t => t.BookedDate = "2027-03-04"))!;
        await Change(booked, t => t.BookedDate = "");
        Assert.True(Body(await sow.Get(id, default)).GetProperty("locked").GetBoolean());
        var refused = await Add(id, Item("Added", "Connector", "Jira"));
        Assert.Equal((409, SowController.LockedError), (Status(refused), Error(refused)));
        await Change(By(await Tasks(project.Id), "platform:snow atlas"), t => (t.Status, t.ActualHours) = ("Completed", 4));

        // Rule 6: a new version copies the scope, unlocks and flags what isn't done
        var next = Body(await sow.NewVersion(id, default));
        Assert.Equal((2, "Created", false), (next.GetProperty("version").GetInt32(), next.GetProperty("state").GetString(), next.GetProperty("locked").GetBoolean()));
        Assert.Equal(409, Status(await sow.NewVersion(id, default)));
        list = await Tasks(project.Id);
        Assert.Equal([false, false], new[] { "sow", "platform:snow atlas" }.Select(k => By(list, k).OutOfDate));
        Assert.All(list.Where(t => t.Status != "Completed"), t => Assert.True(t.OutOfDate));
        Body(await Add(id, Item("Added", "Connector", "Jira")));
        list = await Tasks(project.Id);
        Assert.Equal((2, false, SowRules.SignFirst), (By(list, "connector:jira").SowVersion, By(list, "connector:jira").OutOfDate, By(list, "connector:jira").BlockedReason));

        // Rule 7: flagged ones wait to be confirmed; a confirmed one carries on while the new version is unsigned
        connector = By(list, "connector:microsoft 365");
        Assert.Equal(SowRules.ConfirmFirst, await Refused(() => Change(connector, t => t.BookedDate = "2027-03-04")));
        var confirmed = Assert.IsType<ConsultancyTask>(Assert.IsType<OkObjectResult>((await tasksApi.Confirm(connector.Id, default)).Result).Value);
        Assert.Equal((false, (string?)null), (confirmed.OutOfDate, confirmed.BlockedReason));
        Assert.Equal("2027-03-04", (await Change(confirmed, t => t.BookedDate = "2027-03-04"))!.BookedDate);
        Assert.False(Body(await sow.Get(id, default)).GetProperty("locked").GetBoolean());

        // Rule 8: a Lead or Admin can override, with a reason; a Consultant can't
        var other = await Create("Override");
        var otherId = Guid.Parse(other.Id);
        var consultant = Signed(new SowController(new ServiceCollection().AddSingleton(db).BuildServiceProvider()), User(lead.Email, Roles.Consultant));
        Assert.Equal(403, Status(await consultant.Override(otherId, new("Because"), default)));
        Assert.Equal(400, Status(await sow.Override(otherId, new(" "), default)));
        var over = Body(await sow.Override(otherId, new("Customer is waiting"), default));
        Assert.Equal(("Customer is waiting", "Lee Lead"), (over.GetProperty("override").GetProperty("reason").GetString(), over.GetProperty("override").GetProperty("by").GetString()));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "SowOverridden" && a.EntityId == otherId));
        list = await Tasks(other.Id);
        const string kickOff = "step:kick-off & architecture design workshop";
        Assert.Equal((7, kickOff), (list.Count, list[1].SowKey));
        await Change(By(list, kickOff), t => t.BookedDate = "2027-03-04");
        await Change(By(list, "build"), t => t.BookedDate = "2027-03-04");
        other.Status = "Completed";
        Assert.Equal("Completed", (await repo.UpdateProjectAsync(other.Id, other, lead.Email))!.Status);
        // With nothing in the SOW there is nothing to lock, so it can still be written down
        Assert.False(Body(await sow.Get(otherId, default)).GetProperty("locked").GetBoolean());
        // Writing it down then: the standard steps go, except the one somebody booked
        Body(await Add(otherId, Item("Agreed", "Platform", "Snow Atlas")));
        Assert.Equal(["sow", kickOff, "platform:snow atlas", "test:platform:snow atlas", "build"], (await Tasks(other.Id)).Select(t => t.SowKey));

        // Not required: no SOW rules, but still only SAM Technical (#772). Somebody already saved on a task stays
        var old = new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = account.Id, ProjectName = "Old" };
        db.Add(old);
        await db.SaveChangesAsync();
        var loose = await repo.CreateTaskAsync(new ConsultancyTask { ProjectId = old.Id.ToString(), TaskName = "Any", BookedDate = "2027-01-04" }, lead.Email);
        Assert.Equal(SowRules.WrongTeam, await Refused(() => Change(loose, t => t.AssignedUserId = ann.Id.ToString())));
        await db.ConsultancyTasks.Where(t => t.Id == Guid.Parse(loose.Id)).ExecuteUpdateAsync(s => s.SetProperty(t => t.AssignedUserId, ann.Id));
        db.ChangeTracker.Clear();
        loose = (await Tasks(old.Id.ToString())).Single();
        Assert.Equal((null, "", (string?)null), (loose.SowVersion, loose.SowKey, loose.BlockedReason));
        Assert.Equal("Completed", (await Change(loose, t => (t.Status, t.ActualHours) = ("Completed", 1)))!.Status);
        // In bulk, one task that would newly go to them refuses the lot
        var second = await repo.CreateTaskAsync(new ConsultancyTask { ProjectId = old.Id.ToString(), TaskName = "Second" }, lead.Email);
        Assert.Equal(SowRules.WrongTeam, await Refused(() => tasksApi.BulkUpdate(new BulkTaskRequest([loose.Id, second.Id], null, ann.Id.ToString(), "2027-02-01"), default)));
        db.ChangeTracker.Clear();
        Assert.Equal([(ann.Id.ToString(), "2027-01-04"), ("", "")], (await Tasks(old.Id.ToString())).Select(t => (t.AssignedUserId, t.BookedDate)));
        Assert.Contains("Start with when it was signed", Error(await Add(old.Id, Item("Agreed", "Connector", "AWS"))));
        Assert.Equal(2, (await Tasks(old.Id.ToString())).Count);
        // The code running before this deploy reads hours as a whole number
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT estimated_hours FROM samsync.consultancy_tasks WHERE sow_key = 'sow' LIMIT 1", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(2, reader.GetInt32(0));
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
