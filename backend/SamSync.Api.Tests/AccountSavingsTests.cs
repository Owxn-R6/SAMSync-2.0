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

/// <summary>Issue #550: the savings ledger totals.</summary>
public sealed class SavingsTotalsTests
{
    [Fact]
    public void Dropped_and_deleted_count_for_nothing_and_this_year_starts_on_1_January()
    {
        var today = new DateOnly(2027, 3, 1);
        SamAccountSaving S(string status, decimal? potential, decimal? realised = null, DateOnly? on = null, string kind = "HardSaving", bool deleted = false)
            => new() { Status = status, PotentialValue = potential, RealisedValue = realised, RealisedOn = on, Kind = kind, ArchivedAt = deleted ? DateTimeOffset.UtcNow : null };
        var totals = AccountSavingsController.TotalsOf(
        [
            S("Identified", 1000),
            S("InProgress", 500, 100, new DateOnly(2027, 1, 1)),
            S("Realised", 2000, 1800, new DateOnly(2026, 12, 31), "CostAvoidance"),
            S("Realised", null, 50, new DateOnly(2027, 2, 1)),
            S("Dropped", 9999, 9999, new DateOnly(2027, 2, 1)),
            S("Identified", 7777, deleted: true),
        ], today);
        Assert.Equal(new AccountSavingsController.Totals(3500, 1950, 150, 150, 1800, 4), totals);
        Assert.Equal(new AccountSavingsController.Totals(0, 0, 0, 0, 0, 0), AccountSavingsController.TotalsOf([], today));
    }
}

[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class AccountSavingsTests
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        ForbidResult => 403,
        _ => 0,
    };

    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);

    private static AccountSavingsController As(PlatformDbContext db, string email, string role) => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.Role, role)], "test")) },
        },
    };

    private static AccountSavingsController.SavingInput Input(string title, string status = "Identified", decimal? potential = null, decimal? realised = null,
        DateOnly? on = null, Guid? owner = null, string kind = "HardSaving")
        => new(title, "Microsoft", "SQL Server", kind, status, potential, realised, on, owner, "From the licence position");

    [Fact]
    public Task Ledger_works_in_memory()
        => Scenario(new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"savings-{Guid.NewGuid():N}").Options), null);

    [Fact]
    public async Task Ledger_works_on_real_postgres_script_133_runs_twice_and_the_orbit_view_matches()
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
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "133_account_savings.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            await Scenario(db, connection);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Scenario(PlatformDbContext db, string? connection)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var cjt = new SharedUser { Id = Guid.NewGuid(), FullName = "Casey Cjt", Email = "cjt@example.test" };
        var admin = new SharedUser { Id = Guid.NewGuid(), FullName = "Ada Admin", Email = "admin@example.test" };
        var unassignable = new SharedUser { Id = Guid.NewGuid(), FullName = "Nora Notme", Email = "nora@example.test", CanBeAssigned = false };
        var (contoso, fabrikam) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" });
        db.Users.AddRange(cjt, admin, unassignable);
        db.Accounts.AddRange(contoso, fabrikam);
        await db.SaveChangesAsync();
        var api = As(db, cjt.Email, Roles.Cjt);
        var consultant = As(db, "con@example.test", Roles.Consultant);

        // Money is finance data: a consultant can't see or change any of it
        Assert.Equal(403, Status(await consultant.Get(contoso.Id, default)));
        Assert.Equal(403, Status(await consultant.Summary(default)));
        Assert.Equal(403, Status(await consultant.Create(contoso.Id, Input("Sneaky"), default)));
        Assert.Equal(404, Status(await api.Get(Guid.NewGuid(), default)));
        Assert.Equal(0, Body(await api.Get(contoso.Id, default)).GetProperty("totals").GetProperty("count").GetInt32());

        // Validated
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input(" "), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input("x", status: "Maybe"), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input("x", kind: "Vibes"), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input("x", potential: -1), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input("x", status: "Realised"), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input("x", realised: 10), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input("x", owner: unassignable.Id), default)));

        // Identified, then realised; a cost avoidance from last year; a dropped one counts for nothing
        var created = Body(await api.Create(contoso.Id, Input("Remove unused SQL cores", potential: 12000.50m, owner: cjt.Id), default));
        var id = Assert.Single(created.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal("Casey Cjt", created.GetProperty("items")[0].GetProperty("ownerName").GetString());
        var realised = Body(await api.Update(contoso.Id, id, Input("Remove unused SQL cores", "Realised", 12000.50m, 9000m, today, cjt.Id), default));
        Assert.Equal(9000m, realised.GetProperty("totals").GetProperty("realisedThisYear").GetDecimal());
        Body(await api.Create(contoso.Id, Input("Avoided true-up", "Realised", 5000m, 5000m, new DateOnly(today.Year - 1, 6, 1), kind: "CostAvoidance"), default));
        var dropped = Body(await api.Create(contoso.Id, Input("Downgrade editions", "Dropped", 3000m), default));
        var totals = dropped.GetProperty("totals");
        Assert.Equal((17000.50m, 14000m, 9000m, 9000m, 5000m, 2),
            (totals.GetProperty("potential").GetDecimal(), totals.GetProperty("realised").GetDecimal(), totals.GetProperty("realisedThisYear").GetDecimal(),
             totals.GetProperty("hardSavingRealised").GetDecimal(), totals.GetProperty("costAvoidanceRealised").GetDecimal(), totals.GetProperty("count").GetInt32()));
        Body(await api.Create(fabrikam.Id, Input("Adobe reharvest", potential: 800m), default));

        // ORBIT reads the same totals from the view
        if (connection is not null)
        {
            await using var conn = new NpgsqlConnection(connection);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"SELECT potential, realised, realised_this_year FROM samsync.account_savings_totals WHERE account_id = '{contoso.Id}'", conn);
            await using var row = await cmd.ExecuteReaderAsync();
            Assert.True(await row.ReadAsync());
            Assert.Equal((17000.50m, 14000m, 9000m), (row.GetDecimal(0), row.GetDecimal(1), row.GetDecimal(2)));
        }

        // Another account's saving isn't reachable through this one; only finance roles delete (the policy also keeps CJT out)
        Assert.Equal(404, Status(await api.Update(fabrikam.Id, id, Input("x"), default)));
        Assert.Equal(403, Status(await consultant.Delete(contoso.Id, id, default)));
        Assert.Equal(204, Status(await As(db, admin.Email, Roles.Admin).Delete(contoso.Id, id, default)));
        Assert.Equal(404, Status(await api.Update(contoso.Id, id, Input("x"), default)));

        // Portfolio: every customer, most realised first
        var summary = Body(await api.Summary(default));
        Assert.Equal(5800m, summary.GetProperty("totals").GetProperty("potential").GetDecimal());
        Assert.Equal(5000m, summary.GetProperty("totals").GetProperty("realised").GetDecimal());
        Assert.Equal(["Contoso", "Fabrikam"], summary.GetProperty("accounts").EnumerateArray().Select(a => a.GetProperty("accountName").GetString()!).ToArray());

        // Every change is audited with who made it; nothing was sent anywhere
        var audit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityTable == "account_savings").ToListAsync();
        foreach (var action in new[] { "AccountSavingCreated", "AccountSavingUpdated", "AccountSavingDeleted" })
            Assert.Contains(action, audit.Select(a => a.Action));
        Assert.Contains(audit, a => a.Action == "AccountSavingUpdated" && a.ActorUserId == cjt.Id && a.DiffJson!.Replace(" ", "").Contains("\"realisedValue\":9000"));
        Assert.Contains(audit, a => a.Action == "AccountSavingDeleted" && a.ActorUserId == admin.Id);
        Assert.Equal(0, await db.OutboxEvents.CountAsync());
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
