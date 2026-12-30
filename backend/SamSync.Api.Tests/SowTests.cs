using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;
using Line = SamSync.Api.Controllers.SowController.LineInput;

namespace SamSync.Api.Tests;

/// <summary>What a customer agreed to, and a history nobody can change (db/141).</summary>
public sealed class SowTests
{
    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, StatusCodeResult s => s.StatusCode, _ => 0 };
    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);
    private static string Error(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<ObjectResult>(r).Value, JsonSerializerOptions.Web).GetProperty("error").GetString()!;

    private static SowController As(SamSyncDbContext db, string? email) => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(email is null ? [] : [new Claim(ClaimTypes.Email, email)], "test")) },
        },
    };

    [Fact]
    public void There_is_no_way_to_change_or_delete_a_line_and_only_people_who_run_projects_add_one()
    {
        var actions = typeof(SowController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => (Http: m.GetCustomAttribute<HttpMethodAttribute>(), m.GetCustomAttribute<AuthorizeAttribute>()?.Policy)).Where(a => a.Http is not null).ToList();
        // Lines, a new version and a Lead's override: all add, none changes or deletes
        Assert.Equal([("GET", AuthorizationPolicies.ConsultancyRead), ("POST", AuthorizationPolicies.ConsultancyWrite), ("POST", AuthorizationPolicies.ConsultancyWrite), ("POST", AuthorizationPolicies.ConsultancyWrite)],
            actions.SelectMany(a => a.Http!.HttpMethods.Select(m => (m, a.Policy!))).Order().ToArray());
    }

    [Fact]
    public Task Sow_works_in_memory()
        => Scenario(new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"sow-{Guid.NewGuid():N}").Options), null);

    [Fact]
    public async Task Sow_works_on_real_postgres_script_141_runs_twice_and_nobody_can_change_the_history()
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
            await Execute(connection, "DROP TABLE samsync.sow_lines");
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "141_sow_lines.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            var later = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "168_sow_led_projects.sql"));
            await Execute(connection, later);
            await Execute(connection, later);
            // The lines of db/170; its other tables are already as the model made them
            await Execute(connection, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "170_project_time.sql")));
            await Scenario(db, connection);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Scenario(SamSyncDbContext db, string? connection)
    {
        var today = LondonClock.Today();
        var (signed, later) = (today.AddDays(-200), today.AddDays(-100));
        var ada = new SharedUser { Id = Guid.NewGuid(), FullName = "Ada Consultant", Email = "ada@example.test" };
        var (contoso, fabrikam) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" });
        db.Users.Add(ada);
        db.Accounts.AddRange(contoso, fabrikam);
        await db.SaveChangesAsync();
        var (alex, other) = (new SharedContact { Id = Guid.NewGuid(), AccountId = contoso.Id, FullName = "Alex Doe", AccountPermission = "User" }, new SharedContact { Id = Guid.NewGuid(), AccountId = fabrikam.Id, FullName = "Fab Contact", AccountPermission = "User" });
        var (project, gone) = (new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = contoso.Id, ProjectName = "Install" }, new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = contoso.Id, ProjectName = "Old", ArchivedAt = DateTimeOffset.UtcNow });
        db.Contacts.AddRange(alex, other);
        db.ConsultancyProjects.AddRange(project, gone);
        await db.SaveChangesAsync();
        var api = As(db, ada.Email);
        Task<IActionResult> Add(params Line[] lines) => api.Add(project.Id, new SowController.AddInput(lines), default);
        Line Signed(DateOnly? on = null, Guid? who = null) => new(SamSowLine.Signed, null, null, null, null, on ?? signed, who ?? alex.Id, null);
        Line L(string kind, string type, string? item = null, int? quantity = null, DateOnly? on = null, string? why = null, Guid? who = null) => new(kind, type, item, quantity, why, on ?? signed, who ?? alex.Id, null);

        Assert.Equal((404, 404, 404), (Status(await api.Get(Guid.NewGuid(), default)), Status(await api.Get(gone.Id, default)), Status(await api.Add(gone.Id, new SowController.AddInput([Signed()]), default))));
        Assert.Equal(0, Body(await api.Get(project.Id, default)).GetProperty("lines").GetArrayLength());

        // It starts with a signature, by one of this customer's contacts, on a day that has been
        Assert.Contains("Start with when it was signed", Error(await Add(L("Agreed", "Devices", quantity: 100))));
        Assert.Contains("this customer's contacts", Error(await Add(Signed(who: other.Id))));
        Assert.Contains("contacts agreed it", Error(await Add(Signed() with { AgreedByContactId = null })));
        Assert.Contains("today or earlier", Error(await Add(Signed(today.AddDays(1)))));
        Assert.Equal((400, 400), (Status(await Add()), Status(await Add(Enumerable.Repeat(Signed(), 101).ToArray()))));
        // All or nothing: one bad line and none of them are kept
        Assert.Contains("Say how many devices", Error(await Add(Signed(), L("Agreed", "Devices"))));
        Assert.Equal(0, await db.SowLines.CountAsync());
        // Nobody unknown, and no app or key, can write in it
        foreach (var email in new[] { null, "stranger@example.test" })
            Assert.Equal(403, Status(await As(db, email).Add(project.Id, new SowController.AddInput([Signed()]), default)));

        var made = Body(await Add(Signed(), L("Agreed", "Devices", "ignored", 1200), L("Agreed", "Extenders", quantity: 1), L("Agreed", "Connector", " Microsoft 365 "), L("Agreed", "Connector", "AWS"), L("Not included", "Other", "Oracle scanning")));
        var lines = made.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(["Signed", "Agreed", "Agreed", "Agreed", "Agreed", "Not included"], lines.Select(l => l.GetProperty("kind").GetString()));
        Assert.Equal(["", "", "", "AWS", "Microsoft 365", "Oracle scanning"], lines.Select(l => l.GetProperty("item").GetString()));
        Assert.All(lines, l => Assert.Equal(("Alex Doe", "Ada Consultant", false), (l.GetProperty("agreedBy").GetString(), l.GetProperty("recordedBy").GetString(), l.GetProperty("takenBack").GetBoolean())));

        // What can't be said
        Assert.Contains("already been signed", Error(await Add(Signed())));
        Assert.Contains("already in this SOW", Error(await Add(L("Added", "Connector", "aws", on: later))));
        Assert.Contains("already in this SOW", Error(await Add(L("Agreed", "Devices", quantity: 5))));
        Assert.Contains("before the SOW was signed", Error(await Add(L("Added", "Connector", "Jira", on: signed.AddDays(-1)))));
        Assert.Contains("why it was left out", Error(await Add(L("Left out", "Connector", "AWS", on: later))));
        Assert.Contains("Only something in the SOW", Error(await Add(L("Left out", "Connector", "Jira", on: later, why: "x"))));
        Assert.Contains("Give it a name", Error(await Add(L("Added", "Connector", " ", on: later))));
        Assert.Contains("above zero", Error(await Add(L("Added", "Devices", quantity: 0, on: later))));
        Assert.Contains("500 characters", Error(await Add(L("Left out", "Connector", "AWS", on: later, why: new string('x', 501)))));
        Assert.Contains("Say what happened", Error(await Add(L("Deleted", "Connector", "AWS"))));
        Assert.Contains("Say what it is", Error(await Add(L("Added", "Server", "X", on: later))));

        // What happened next
        Body(await Add(L("Left out", "Connector", "aws", on: later, why: "They asked to leave it for later"), L("Added", "Devices", quantity: 50, on: later)));
        var after = Body(await Add(new Line(SamSowLine.SignedOff, null, null, null, null, today, alex.Id, null)));
        Assert.Equal(9, after.GetProperty("lines").GetArrayLength());
        Assert.Contains("already been signed off", Error(await Add(new Line(SamSowLine.SignedOff, null, null, null, null, today, alex.Id, null))));

        // A mistake is taken back, with a reason. Both lines stay
        var wrong = after.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("kind").GetString() == "Added").GetProperty("id").GetGuid();
        var first = after.GetProperty("lines").EnumerateArray().First().GetProperty("id").GetGuid();
        Line Back(Guid id, string why = "Typed on the wrong project") => new(SamSowLine.TakenBack, null, null, null, why, today, null, id);
        Assert.Contains("Say why", Error(await Add(Back(wrong, " "))));
        Assert.Contains("the other lines first", Error(await Add(Back(first))));
        var fixedUp = Body(await Add(Back(wrong))).GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal((10, true), (fixedUp.Count, fixedUp.Single(l => l.GetProperty("id").GetGuid() == wrong).GetProperty("takenBack").GetBoolean()));
        Assert.Contains("already taken back", Error(await Add(Back(wrong))));
        Assert.Contains("already taken back", Error(await Add(Back(fixedUp.Single(l => l.GetProperty("kind").GetString() == "Taken back").GetProperty("id").GetGuid()))));
        Assert.Equal(200, Status(await Add(L("Added", "Devices", quantity: 60, on: later))));

        // Somebody who left is still named, and somebody whose details were removed is not
        alex.ArchivedAt = DateTimeOffset.UtcNow;
        alex.FullName = Retention.RemovedContact;
        await db.SaveChangesAsync();
        var last = Body(await api.Get(project.Id, default));
        Assert.Equal(0, last.GetProperty("contacts").GetArrayLength());
        Assert.Equal(Retention.RemovedContact, last.GetProperty("lines").EnumerateArray().First().GetProperty("agreedBy").GetString());
        Assert.Equal(await db.SowLines.CountAsync(), await db.AuditLogs.CountAsync(a => a.Action == "SowLineAdded" && a.ActorUserId == ada.Id));

        if (connection is null) return;
        // The database refuses it too, even to its owner, and sets the time itself
        foreach (var sql in new[] { "UPDATE samsync.sow_lines SET reason = 'x'", "DELETE FROM samsync.sow_lines", "TRUNCATE samsync.sow_lines", "TRUNCATE samsync.sow_lines CASCADE", $"DELETE FROM samsync.consultancy_projects WHERE id = '{project.Id}'" })
            Assert.StartsWith("23", (await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, sql))).SqlState);
        var id = Guid.NewGuid();
        await Execute(connection, $"INSERT INTO samsync.sow_lines (id, project_id, kind, item_type, item, happened_on, recorded_at, recorded_by_user_id) VALUES ('{id}', '{project.Id}', 'Not included', 'Other', 'x', '2026-01-01', '2020-01-01', '{ada.Id}')");
        Assert.True(await db.SowLines.AsNoTracking().Where(l => l.Id == id).Select(l => l.RecordedAt).SingleAsync() > DateTimeOffset.UtcNow.AddMinutes(-10));
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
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
