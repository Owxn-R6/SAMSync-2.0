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

/// <summary>Issue #179: the QBR due-date calculation.</summary>
public sealed class QbrDueDateTests
{
    private static readonly DateOnly Jan31 = new(2027, 1, 31);

    [Theory]
    [InlineData("2027-01-15", null, 3, "2027-04-15")]   // a cadence after the last QBR
    [InlineData(null, "2027-01-15", 3, "2027-04-15")]   // no QBR yet: a cadence after it was set
    [InlineData("2027-03-01", "2026-01-01", 1, "2027-04-01")]   // the last QBR wins over the set date
    [InlineData("2027-01-31", null, 1, "2027-02-28")]   // month ends stay real
    [InlineData("2028-01-31", null, 1, "2028-02-29")]   // leap year
    [InlineData("2027-11-30", null, 3, "2028-02-29")]
    [InlineData("2027-01-31", null, 12, "2028-01-31")]
    public void Next_QBR_is_a_cadence_after_the_last_or_the_day_it_was_set(string? last, string? setOn, int months, string due)
        => Assert.Equal(DateOnly.Parse(due), AccountPlans.NextQbrDue(last is null ? null : DateOnly.Parse(last), setOn is null ? null : DateOnly.Parse(setOn), months));

    [Fact]
    public void No_cadence_or_nothing_to_count_from_means_nothing_is_due()
    {
        Assert.Null(AccountPlans.NextQbrDue(Jan31, Jan31, null));
        Assert.Null(AccountPlans.NextQbrDue(null, null, 3));
    }

    [Fact]
    public void Overdue_only_after_the_due_day()
    {
        Assert.False(AccountPlans.IsOverdue(Jan31, Jan31));
        Assert.True(AccountPlans.IsOverdue(Jan31, Jan31.AddDays(1)));
        Assert.False(AccountPlans.IsOverdue(null, Jan31));
    }
}

[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class AccountPlansTests
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 0,
    };

    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);

    private static AccountPlansController As(PlatformDbContext db, string email) => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.Role, Roles.Cjt)], "test")) },
        },
    };

    [Fact]
    public Task Plans_items_and_overdue_work_in_memory()
        => Scenario(new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"plans-{Guid.NewGuid():N}").Options));

    [Fact]
    public async Task Plans_items_and_overdue_work_on_real_postgres_and_script_112_runs_twice()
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
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "112_account_plans.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            await Scenario(db);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Scenario(PlatformDbContext db)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var cjt = new SharedUser { Id = Guid.NewGuid(), FullName = "Casey Cjt", Email = "cjt@example.test" };
        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Olive Owner", Email = "owner@example.test" };
        var unassignable = new SharedUser { Id = Guid.NewGuid(), FullName = "Nora Notme", Email = "nora@example.test", CanBeAssigned = false };
        var (contoso, fabrikam) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" });
        db.Users.AddRange(cjt, owner, unassignable);
        db.Accounts.AddRange(contoso, fabrikam);
        var project = new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = contoso.Id, ProjectName = "Licence optimisation" };
        var otherProject = new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = fabrikam.Id, ProjectName = "Elsewhere" };
        db.ConsultancyProjects.AddRange(project, otherProject);
        await db.SaveChangesAsync();
        var api = As(db, cjt.Email);
        var mine = As(db, owner.Email);

        // No plan yet: an empty one, nothing due
        var empty = Body(await api.Get(contoso.Id, default));
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("nextQbrDue").ValueKind);
        Assert.Equal(404, Status(await api.Get(Guid.NewGuid(), default)));

        // Quarterly with no QBR yet: due a quarter from today. Owners must be assignable
        Assert.Equal(400, Status(await api.UpdatePlan(contoso.Id, new(0, null), default)));
        Assert.Equal(400, Status(await api.UpdatePlan(contoso.Id, new(3, unassignable.Id), default)));
        var plan = Body(await api.UpdatePlan(contoso.Id, new(3, owner.Id), default));
        Assert.Equal(today.AddMonths(3).ToString("yyyy-MM-dd"), plan.GetProperty("nextQbrDue").GetString());
        Assert.Equal("Olive Owner", plan.GetProperty("qbrOwnerName").GetString());

        // A QBR logged five months ago, then a newer ORBIT review pack two months ago, moves the last QBR along
        db.AccountActivities.Add(new SamAccountActivity { Id = Guid.NewGuid(), AccountId = contoso.Id, ActivityType = "QBR", ActivityDate = today.AddMonths(-5), Summary = "Review" });
        await db.SaveChangesAsync();
        plan = Body(await api.Get(contoso.Id, default));
        Assert.Equal(today.AddMonths(-5).AddMonths(3).ToString("yyyy-MM-dd"), plan.GetProperty("nextQbrDue").GetString());
        Assert.True(plan.GetProperty("qbrOverdue").GetBoolean());
        var overdue = Assert.Single(Body(await mine.Overdue(true, default)).EnumerateArray());
        Assert.Equal(("QBR", "Contoso"), (overdue.GetProperty("kind").GetString(), overdue.GetProperty("accountName").GetString()));
        Assert.Empty(Body(await api.Overdue(true, default)).EnumerateArray());

        db.DocumentSnapshots.Add(new DocumentSnapshot
        {
            Id = Guid.NewGuid(), SourceApp = "orbit", AccountId = contoso.Id, Title = "Contoso: technical health review", Status = "Final",
            CreatedAt = new DateTimeOffset(today.AddMonths(-2).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
        });
        await db.SaveChangesAsync();
        plan = Body(await api.Get(contoso.Id, default));
        Assert.Equal(today.AddMonths(-2).ToString("yyyy-MM-dd"), plan.GetProperty("lastQbr").GetString());
        Assert.False(plan.GetProperty("qbrOverdue").GetBoolean());

        // Issue #533: the review pack entry ORBIT logs counts as a QBR; the same type typed in Sync doesn't
        db.AccountActivities.Add(new SamAccountActivity { Id = Guid.NewGuid(), AccountId = contoso.Id, ActivityType = AccountPlans.ReviewPack, SourceApp = "orbit", ActivityDate = today.AddMonths(-1), Summary = "Pack" });
        db.AccountActivities.Add(new SamAccountActivity { Id = Guid.NewGuid(), AccountId = contoso.Id, ActivityType = AccountPlans.ReviewPack, ActivityDate = today.AddDays(-7), Summary = "Typed" });
        await db.SaveChangesAsync();
        Assert.Equal(today.AddMonths(-1).ToString("yyyy-MM-dd"), Body(await api.Get(contoso.Id, default)).GetProperty("lastQbr").GetString());

        // Plan items: validated, owned, reviewed; an opportunity links to a project on the same account only
        Assert.Equal(400, Status(await api.CreateItem(contoso.Id, new("Wish", "x", null, null, null, null), default)));
        Assert.Equal(400, Status(await api.CreateItem(contoso.Id, new("Goal", " ", null, null, null, null), default)));
        Assert.Equal(400, Status(await api.CreateItem(contoso.Id, new("Goal", "Cut spend", null, unassignable.Id, null, null), default)));
        Assert.Equal(400, Status(await api.CreateItem(contoso.Id, new("Opportunity", "Upsell", null, null, null, otherProject.Id), default)));
        var created = Body(await api.CreateItem(contoso.Id, new("Risk", "Budget cut", "Finance is reviewing", owner.Id, today.AddDays(-1), null), default));
        var riskId = Assert.Single(created.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        Body(await api.CreateItem(contoso.Id, new("Opportunity", "Optimisation workshop", null, owner.Id, today.AddDays(30), null), default));
        var opportunity = Body(await api.Get(contoso.Id, default)).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("kind").GetString() == "Opportunity");
        var linked = Body(await api.UpdateItem(contoso.Id, opportunity.GetProperty("id").GetGuid(), new("Opportunity", "Optimisation workshop", null, owner.Id, today.AddDays(30), project.Id), default));
        Assert.Contains(linked.GetProperty("items").EnumerateArray(), i => i.GetProperty("consultancyProjectName").GetString() == "Licence optimisation");

        var review = Assert.Single(Body(await mine.Overdue(true, default)).EnumerateArray());
        Assert.Equal(("Risk", "Budget cut"), (review.GetProperty("kind").GetString(), review.GetProperty("title").GetString()));

        // The owner can no longer be assigned work, but the saved owner may stay
        (await db.Users.SingleAsync(u => u.Id == owner.Id)).CanBeAssigned = false;
        await db.SaveChangesAsync();
        Assert.Equal(200, Status(await api.UpdateItem(contoso.Id, riskId, new("Risk", "Budget cut", "Reviewed", owner.Id, today.AddMonths(1), null), default)));
        Assert.Empty(Body(await mine.Overdue(true, default)).EnumerateArray());
        Assert.Equal(404, Status(await api.UpdateItem(fabrikam.Id, riskId, new("Risk", "x", null, null, null, null), default)));

        Assert.Equal(204, Status(await api.DeleteItem(contoso.Id, riskId, default)));
        Assert.Single(Body(await api.Get(contoso.Id, default)).GetProperty("items").EnumerateArray());

        // Every change is audited by the person who made it; the plan sent nothing anywhere
        var actions = await db.AuditLogs.AsNoTracking().Where(a => a.EntitySchema == "samsync").Select(a => new { a.Action, a.ActorUserId }).ToListAsync();
        Assert.All(actions, a => Assert.Equal(cjt.Id, a.ActorUserId));
        foreach (var action in new[] { "AccountPlanUpdated", "AccountPlanItemCreated", "AccountPlanItemUpdated", "AccountPlanItemDeleted" })
            Assert.Contains(action, actions.Select(a => a.Action));
        Assert.Equal(0, await db.OutboxEvents.CountAsync());
        Assert.Equal(0, await db.OutboundSyncJobs.CountAsync());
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
