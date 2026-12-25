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

/// <summary>Issue #552: an account's contracted hours, time entered against them, who may change what, and the balance.</summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class ContractHoursTests
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 0,
    };

    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);

    private static ContractHoursController As(PlatformDbContext db, string email, string role, bool apiClient = false)
    {
        var claims = new List<Claim> { new(ClaimTypes.Email, email), new(ClaimTypes.Role, role) };
        if (apiClient) claims.Add(new(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient));
        return new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } },
        };
    }

    [Theory]
    [InlineData("2026-01-31", 1, "2026-12-25", "2026-11-30", "2026-12-31")]   // the 31st stays the 31st where the month has one
    [InlineData("2026-01-01", 3, "2026-12-25", "2026-10-01", "2027-01-01")]
    [InlineData("2026-04-01", 12, "2026-03-31", "2026-04-01", "2027-04-01")]  // before it starts: the first period
    [InlineData("2025-07-01", 12, "2026-07-01", "2026-07-01", "2027-07-01")]  // the first day belongs to the new period
    [InlineData("2026-06-15", 6, "2026-12-14", "2026-06-15", "2026-12-15")]
    public void Periods_count_from_the_contracts_start(string start, int months, string day, string periodStart, string periodEnd)
    {
        var contract = new SamContractHours { PeriodStart = DateOnly.Parse(start), PeriodMonths = months };
        Assert.Equal((DateOnly.Parse(periodStart), DateOnly.Parse(periodEnd)), ContractHours.PeriodOf(contract, DateOnly.Parse(day)));
    }

    [Fact]
    public Task Contract_hours_and_time_entries_in_memory()
        => Scenario(new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"hours-{Guid.NewGuid():N}").Options));

    [Fact]
    public async Task Contract_hours_work_on_real_postgres_and_script_134_runs_twice()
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
            // The script's own tables, not the ones EnsureCreated made from the model
            await Execute(connection, "DROP TABLE samsync.time_entries; DROP TABLE samsync.contract_hours");
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "134_contract_hours.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            var accountId = await Scenario(db);

            // The database itself refuses nonsense hours
            var e = await Assert.ThrowsAsync<PostgresException>(() => Execute(connection,
                $"INSERT INTO samsync.time_entries (account_id, user_id, entry_date, hours) SELECT '{accountId}', id, current_date, 25 FROM shared.users LIMIT 1"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, e.SqlState);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task<Guid> Scenario(PlatformDbContext db)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var consultant = new SharedUser { Id = Guid.NewGuid(), FullName = "Connie Consultant", Email = "consultant@example.test", IsActive = true };
        var other = new SharedUser { Id = Guid.NewGuid(), FullName = "Otto Other", Email = "other@example.test", IsActive = true };
        var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Lee Lead", Email = "lead@example.test", IsActive = true };
        var cjt = new SharedUser { Id = Guid.NewGuid(), FullName = "Casey Cjt", Email = "cjt@example.test", IsActive = true };
        var contoso = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var fabrikam = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" };
        var project = new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = contoso.Id, ProjectName = "Healthcheck", EstimatedHours = 10 };
        var elsewhere = new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = fabrikam.Id, ProjectName = "Theirs" };
        var run = new SamAccountPlaybook { Id = Guid.NewGuid(), AccountId = contoso.Id, PlaybookId = Guid.NewGuid(), PlaybookName = "At-risk" };
        db.AddRange(consultant, other, lead, cjt, contoso, fabrikam);
        await db.SaveChangesAsync();
        db.AddRange(project, elsewhere, run);
        await db.SaveChangesAsync();
        var task = new SamConsultancyTask { Id = Guid.NewGuid(), ProjectId = project.Id, TaskName = "Workshop" };
        var playbookTask = new SamConsultancyTask { Id = Guid.NewGuid(), PlaybookRunId = run.Id, TaskName = "Call the customer" };
        var theirTask = new SamConsultancyTask { Id = Guid.NewGuid(), ProjectId = elsewhere.Id, TaskName = "Not ours" };
        db.AddRange(task, playbookTask, theirTask);
        await db.SaveChangesAsync();

        var me = As(db, consultant.Email, Roles.Consultant);
        var boss = As(db, lead.Email, Roles.Lead);
        ContractHoursController.EntryInput Entry(decimal hours, Guid? taskId = null, Guid? projectId = null, Guid? userId = null, DateOnly? date = null)
            => new(date ?? today, hours, " on site ", projectId, taskId, userId);

        // No contract yet: time can still be entered, and there's no balance
        var empty = Body(await me.Get(contoso.Id, default));
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("balance").ValueKind);
        Assert.True(empty.GetProperty("canEnter").GetBoolean());
        Assert.False(empty.GetProperty("canManage").GetBoolean());
        Assert.Equal(404, Status(await me.Get(Guid.NewGuid(), default)));

        // Only Admin and Lead set the contract (the policy keeps the others out; the input is checked here)
        Assert.Equal(400, Status(await boss.SetContract(contoso.Id, new(0, 3, today), default)));
        Assert.Equal(400, Status(await boss.SetContract(contoso.Id, new(40, 2, today), default)));
        var set = Body(await boss.SetContract(contoso.Id, new(40, 3, today.AddDays(-10)), default));
        Assert.True(set.GetProperty("canManage").GetBoolean());
        Assert.Equal(40, set.GetProperty("balance").GetProperty("remaining").GetDecimal());

        // A task's project comes with it; a playbook task (no project) is the account's too
        var added = Body(await me.AddEntry(contoso.Id, Entry(6, task.Id), default));
        var mine = Assert.Single(added.GetProperty("entries").EnumerateArray());
        Assert.Equal(("Healthcheck", "Workshop", "on site", true), (mine.GetProperty("projectName").GetString(), mine.GetProperty("taskName").GetString(), mine.GetProperty("note").GetString(), mine.GetProperty("canEdit").GetBoolean()));
        Assert.Equal(200, Status(await me.AddEntry(contoso.Id, Entry(1.5m, playbookTask.Id), default)));
        Assert.Equal(400, Status(await me.AddEntry(contoso.Id, Entry(1, theirTask.Id), default)));
        Assert.Equal(400, Status(await me.AddEntry(contoso.Id, Entry(1, projectId: elsewhere.Id), default)));
        Assert.Equal(400, Status(await me.AddEntry(contoso.Id, Entry(1, task.Id, projectId: Guid.NewGuid()), default)));
        Assert.Equal(400, Status(await me.AddEntry(contoso.Id, Entry(0), default)));
        Assert.Equal(400, Status(await me.AddEntry(contoso.Id, Entry(24.5m), default)));
        Assert.Equal(400, Status(await me.AddEntry(contoso.Id, Entry(1, date: today.AddDays(5)), default)));
        // Only Admin and Lead enter time for someone else; an API client can't enter any
        Assert.Equal(403, Status(await me.AddEntry(contoso.Id, Entry(1, userId: other.Id), default)));
        Assert.Equal(403, Status(await As(db, consultant.Email, Roles.Consultant, apiClient: true).AddEntry(contoso.Id, Entry(1), default)));
        var forOther = Body(await boss.AddEntry(contoso.Id, Entry(2, userId: other.Id), default));
        var otherId = forOther.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("userName").GetString() == "Otto Other").GetProperty("id").GetGuid();

        // 6 + 1.5 + 2 of 40 used; the burn-down starts at 40 and ends on today's balance
        var detail = Body(await me.Get(contoso.Id, default));
        var balance = detail.GetProperty("balance");
        Assert.Equal((9.5m, 30.5m, 76.3m), (balance.GetProperty("used").GetDecimal(), balance.GetProperty("remaining").GetDecimal(), balance.GetProperty("remainingPercent").GetDecimal()));
        var burndown = detail.GetProperty("burndown").EnumerateArray().Select(p => p.GetProperty("remaining").GetDecimal()).ToList();
        Assert.Equal(40, burndown[0]);
        Assert.Equal(30.5m, burndown[^1]);
        var healthcheck = detail.GetProperty("projects").EnumerateArray().Single();
        Assert.Equal((10, 6m), (healthcheck.GetProperty("estimatedHours").GetInt32(), healthcheck.GetProperty("loggedHours").GetDecimal()));
        Assert.Equal(2, detail.GetProperty("tasks").GetArrayLength());
        Assert.False(detail.GetProperty("entries").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == otherId).GetProperty("canEdit").GetBoolean());

        // Someone else's entry: not mine to change or remove, a Lead's to change; CJT edits their own (removing is kept from them by policy)
        Assert.Equal(403, Status(await me.UpdateEntry(contoso.Id, otherId, Entry(3), default)));
        Assert.Equal(403, Status(await me.RemoveEntry(contoso.Id, otherId, default)));
        Assert.Equal(403, Status(await As(db, cjt.Email, Roles.Cjt).UpdateEntry(contoso.Id, otherId, Entry(3), default)));
        Assert.Equal(200, Status(await boss.UpdateEntry(contoso.Id, otherId, Entry(3), default)));
        Assert.Equal(other.Id, (await db.TimeEntries.AsNoTracking().SingleAsync(t => t.Id == otherId)).UserId);
        Assert.Equal(404, Status(await boss.UpdateEntry(fabrikam.Id, otherId, Entry(3), default)));
        Assert.Equal(200, Status(await boss.RemoveEntry(contoso.Id, otherId, default)));
        Assert.Equal(404, Status(await boss.RemoveEntry(contoso.Id, otherId, default)));
        Assert.Equal(7.5m, Body(await me.Get(contoso.Id, default)).GetProperty("balance").GetProperty("used").GetDecimal());

        // An ended contract goes; the time stays
        Assert.Equal(JsonValueKind.Null, Body(await boss.RemoveContract(contoso.Id, default)).GetProperty("balance").ValueKind);
        Assert.Equal(2, await db.TimeEntries.CountAsync(t => t.AccountId == contoso.Id && t.ArchivedAt == null));

        foreach (var action in new[] { "ContractHoursSet", "TimeEntryAdded", "TimeEntryUpdated", "TimeEntryRemoved", "ContractHoursRemoved" })
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == action), action);
        Assert.Equal(3, await db.AuditLogs.CountAsync(a => a.Action == "TimeEntryAdded"));
        return contoso.Id;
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
