using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #551: starting a playbook on an account, its tasks and progress, and no second copy while one is open.</summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class PlaybooksTests
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 0,
    };

    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);

    private static PlaybooksController As(PlatformDbContext db, string email) => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.Role, Roles.Cjt)], "test")) },
        },
    };

    [Fact]
    public Task Playbooks_start_once_track_progress_and_close_in_memory()
        => Scenario(new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"playbooks-{Guid.NewGuid():N}").Options));

    [Fact]
    public async Task Playbooks_work_on_real_postgres_script_131_runs_twice_and_only_one_run_is_open()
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
            // The script's own table and column, not the ones EnsureCreated made from the model
            await Execute(connection, "ALTER TABLE samsync.consultancy_tasks DROP COLUMN playbook_run_id; DROP TABLE samsync.account_playbooks");
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "131_account_playbooks.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            var accountId = await Scenario(db);

            // The database itself refuses a second open run of the same playbook, so two starts at once can't both win
            var playbookId = await db.AccountPlaybooks.Where(r => r.ClosedAt == null).Select(r => r.PlaybookId).FirstAsync();
            var e = await Assert.ThrowsAsync<PostgresException>(() => Execute(connection,
                $"INSERT INTO samsync.account_playbooks (account_id, playbook_id, playbook_name) VALUES ('{accountId}', '{playbookId}', 'Again')"));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, e.SqlState);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task<Guid> Scenario(PlatformDbContext db)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var cjt = new SharedUser { Id = Guid.NewGuid(), FullName = "Casey Cjt", Email = "cjt@example.test" };
        var support = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Support", Email = "support@example.test" };
        var analyst = new SharedUser { Id = Guid.NewGuid(), FullName = "Ian Intel", Email = "intel@example.test", CanBeAssigned = false };
        var contoso = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var retired = new SharedAccount { Id = Guid.NewGuid(), Name = "Gone Ltd", RetiredAt = DateTimeOffset.UtcNow };
        var lookup = new SamLookupItem { Id = Guid.NewGuid(), Category = "SamSupport", Code = "sam", DisplayName = "Sam Support (Contractor)" };
        db.Users.AddRange(cjt, support, analyst);
        db.Accounts.AddRange(contoso, retired);
        db.LookupCatalog.Add(lookup);
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = contoso.Id, SamSupportLookupId = lookup.Id, CjtContactUserId = cjt.Id, IntelAnalystUserId = analyst.Id });
        var atRisk = new Playbook(Guid.NewGuid(), "At-risk",
            [new("Call the customer", 0, "SamSupport"), new("Review with the CJT", 7, "CjtContact"), new("Check the intelligence", 3, "IntelAnalyst")]);
        db.AppSettings.Add(new SharedAppSetting { Key = Playbook.Key, Value = JsonSerializer.Serialize(new[] { atRisk }, JsonSerializerOptions.Web) });
        await db.SaveChangesAsync();
        var api = As(db, cjt.Email);

        var empty = Body(await api.Get(contoso.Id, default));
        Assert.Equal("At-risk", empty.GetProperty("playbooks")[0].GetProperty("name").GetString());
        Assert.Equal(0, empty.GetProperty("runs").GetArrayLength());
        Assert.Equal(404, Status(await api.Get(Guid.NewGuid(), default)));
        Assert.Equal(400, Status(await api.Start(contoso.Id, new(Guid.NewGuid()), default)));
        Assert.Equal(400, Status(await api.Start(retired.Id, new(atRisk.Id), default)));

        // Each task goes to the account's person for it; one who can't be assigned work falls back to SAM Support
        var started = Body(await api.Start(contoso.Id, new(atRisk.Id), default));
        var run = Assert.Single(started.GetProperty("runs").EnumerateArray());
        Assert.Equal((0, 3, "Casey Cjt"), (run.GetProperty("done").GetInt32(), run.GetProperty("total").GetInt32(), run.GetProperty("startedBy").GetString()));
        var tasks = run.GetProperty("tasks").EnumerateArray().ToList();
        Assert.Equal(["Call the customer: Contoso", "Check the intelligence: Contoso", "Review with the CJT: Contoso"], tasks.Select(t => t.GetProperty("name").GetString()));
        Assert.Equal(["Sam Support", "Sam Support", "Casey Cjt"], tasks.Select(t => t.GetProperty("assignedTo").GetString()));
        Assert.Equal(today.AddDays(7).ToString("yyyy-MM-dd"), tasks[2].GetProperty("dueDate").GetString());
        Assert.Equal(3, await db.ConsultancyTasks.CountAsync(t => t.PlaybookRunId != null && t.ProjectId == null && t.StatusCode == "New"));

        // Not twice while it's open
        Assert.Equal(409, Status(await api.Start(contoso.Id, new(atRisk.Id), default)));
        Assert.Equal(404, Status(await api.SetTask(retired.Id, tasks[0].GetProperty("id").GetGuid(), new(true), default)));

        // Ticking off: done, undone, then all done closes the run, and it can start again
        var ids = tasks.Select(t => t.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(1, Body(await api.SetTask(contoso.Id, ids[0], new(true), default)).GetProperty("runs")[0].GetProperty("done").GetInt32());
        Assert.Equal(0, Body(await api.SetTask(contoso.Id, ids[0], new(false), default)).GetProperty("runs")[0].GetProperty("done").GetInt32());
        JsonElement last = default;
        foreach (var id in ids) last = Body(await api.SetTask(contoso.Id, id, new(true), default));
        Assert.NotEqual(JsonValueKind.Null, last.GetProperty("runs")[0].GetProperty("closedAt").ValueKind);
        var again = Body(await api.Start(contoso.Id, new(atRisk.Id), default)).GetProperty("runs");
        Assert.Equal(2, again.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, again[0].GetProperty("closedAt").ValueKind);

        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "PlaybookStarted" && a.ActorUserId == cjt.Id));
        Assert.Equal(5, await db.AuditLogs.CountAsync(a => a.Action == "TaskUpdated"));
        return contoso.Id;
    }

    [Fact]
    public void Stored_playbooks_that_fail_their_rules_read_as_empty()
    {
        Assert.Empty(Playbook.Parse($$"""[{"id":"{{Guid.NewGuid()}}","name":"Nobody","tasks":[{"name":"Call","dueDays":0,"assignTo":"Owner"}]}]"""));
        Assert.Empty(Playbook.Parse($$"""[{"id":"{{Guid.NewGuid()}}","name":"No tasks","tasks":[]}]"""));
        Assert.Single(Playbook.Parse($$"""[{"id":"{{Guid.NewGuid()}}","name":"Onboarding","tasks":[{"name":"Kick-off","dueDays":0,"assignTo":"L3Escalation"}]}]"""));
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
