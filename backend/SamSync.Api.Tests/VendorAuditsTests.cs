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

/// <summary>Issue #555: vendor audit cases with key dates; pounds for finance roles only; may start a playbook; audited; Sync only.</summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class VendorAuditsTests
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 0,
    };

    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);

    private static VendorAuditsController As(PlatformDbContext db, string email, string role) => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.Role, role)], "test")) },
        },
    };

    private static VendorAuditsController.AuditInput Input(string publisher = "Oracle", string status = "Notified", decimal? exposure = null, decimal? settled = null,
        DateOnly? notice = null, VendorAuditsController.MilestoneInput[]? milestones = null, Guid? playbookId = null)
        => new(publisher, "Made-up Auditors LLP", notice ?? new DateOnly(2026, 11, 2), "Database and middleware", status, exposure, settled, milestones ?? [], playbookId);

    [Fact]
    public Task Audits_work_in_memory()
        => Scenario(new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"audits-{Guid.NewGuid():N}").Options), null);

    [Fact]
    public async Task Audits_work_on_real_postgres_script_137_runs_twice_and_the_orbit_view_counts_open_ones()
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
            await Execute(connection, "DROP TABLE samsync.vendor_audit_milestones; DROP TABLE samsync.vendor_audits");
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "137_vendor_audits.sql"));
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
        var (contoso, fabrikam) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" });
        var playbook = new Playbook(Guid.NewGuid(), "Audit defence", [new("Gather the entitlements", 3, "SamSupport")]);
        db.Users.AddRange(cjt, admin);
        db.Accounts.AddRange(contoso, fabrikam);
        db.AppSettings.Add(new SharedAppSetting { Key = Playbook.Key, Value = JsonSerializer.Serialize(new[] { playbook }, JsonSerializerOptions.Web) });
        await db.SaveChangesAsync();
        var api = As(db, cjt.Email, Roles.Cjt);
        var consultant = As(db, "con@example.test", Roles.Consultant);

        Assert.Equal(404, Status(await api.Get(Guid.NewGuid(), default)));
        Assert.Equal(0, Body(await api.Get(contoso.Id, default)).GetProperty("audits").GetArrayLength());

        // Validated
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input(" "), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input(status: "Panic"), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input(exposure: -1), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input() with { NoticeDate = null }, default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input(milestones: [new(null, "No date", null, null)]), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input(milestones: [new(Guid.NewGuid(), "Someone else's", today, null)]), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, Input(playbookId: Guid.NewGuid()), default)));

        // Created with key dates and a playbook started from it
        var created = Body(await api.Create(contoso.Id, Input(exposure: 250000m, playbookId: playbook.Id, milestones:
            [new(null, "Data returned", today.AddDays(-2), null), new(null, "Kick-off call", today.AddDays(-10), today.AddDays(-10)), new(null, "Draft findings", today.AddDays(30), null)]), default));
        Assert.Contains("Started the playbook \"Audit defence\"", created.GetProperty("playbook").GetString());
        Assert.Equal(1, await db.AccountPlaybooks.CountAsync(r => r.AccountId == contoso.Id));
        var audit = Assert.Single(created.GetProperty("detail").GetProperty("audits").EnumerateArray());
        var id = audit.GetProperty("id").GetGuid();
        Assert.Equal((250000m, 1, today.AddDays(-2).ToString("yyyy-MM-dd")),
            (audit.GetProperty("exposureValue").GetDecimal(), audit.GetProperty("overdue").GetInt32(), audit.GetProperty("nextDue").GetString()));
        Assert.Equal(["Kick-off call", "Data returned", "Draft findings"], audit.GetProperty("milestones").EnumerateArray().Select(m => m.GetProperty("title").GetString()!));

        // A consultant sees the audit but not the pounds, and saving keeps the pounds as they were
        var seen = Body(await consultant.Get(contoso.Id, default)).GetProperty("audits")[0];
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("exposureValue").ValueKind);
        var keep = seen.GetProperty("milestones").EnumerateArray()
            .Select(m => new VendorAuditsController.MilestoneInput(m.GetProperty("id").GetGuid(), m.GetProperty("title").GetString(), DateOnly.Parse(m.GetProperty("dueDate").GetString()!), null))
            .Take(2).ToArray();   // drops "Draft findings" and reopens "Kick-off call"
        var dataRow = await db.VendorAuditMilestones.AsNoTracking().SingleAsync(m => m.Title == "Data returned");
        Assert.Equal(200, Status(await consultant.Update(contoso.Id, id, Input(status: "DataCollection", exposure: 1m, milestones: keep), default)));
        var saved = await db.VendorAudits.AsNoTracking().SingleAsync(v => v.Id == id);
        Assert.Equal(("DataCollection", 250000m), (saved.Status, saved.ExposureValue));
        Assert.Equal(["Data returned", "Kick-off call"], (await db.VendorAuditMilestones.AsNoTracking().Where(m => m.AuditId == id).OrderBy(m => m.Title).ToListAsync()).Select(m => m.Title));
        Assert.Contains(await db.VendorAuditMilestones.AsNoTracking().Where(m => m.AuditId == id).ToListAsync(), m => m.Id == dataRow.Id);

        // Settled by finance; another account's audit isn't reachable through this one
        var settled = Body(await api.Update(contoso.Id, id, Input(status: "Closed", exposure: 250000m, settled: 40000m, milestones: keep), default));
        Assert.Equal(40000m, settled.GetProperty("audits")[0].GetProperty("settledValue").GetDecimal());
        Assert.Equal(404, Status(await api.Update(fabrikam.Id, id, Input(), default)));
        Body(await api.Create(fabrikam.Id, Input("Microsoft", milestones: [new(null, "Scripts run", today.AddDays(5), null)]), default));
        Body(await api.Create(contoso.Id, Input("IBM"), default));

        // ORBIT reads only the open count
        if (connection is not null)
        {
            await using var conn = new NpgsqlConnection(connection);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"SELECT open_audits FROM samsync.vendor_audit_open_counts WHERE account_id = '{contoso.Id}'", conn);
            Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
        }

        // Portfolio: open audits only, soonest key date first, then those with none
        var open = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await api.Open(default)).Value, JsonSerializerOptions.Web);
        Assert.Equal(["Fabrikam", "Contoso"], open.EnumerateArray().Select(a => a.GetProperty("accountName").GetString()!));
        Assert.Equal("IBM", open[1].GetProperty("audit").GetProperty("publisher").GetString());

        // Only delete rights delete
        Assert.Equal(204, Status(await As(db, admin.Email, Roles.Admin).Delete(contoso.Id, id, default)));
        Assert.Equal(404, Status(await api.Update(contoso.Id, id, Input(), default)));

        // Every change is audited with who made it; nothing was queued for ServiceNow
        var audit2 = await db.AuditLogs.AsNoTracking().Where(a => a.EntityTable == "vendor_audits").ToListAsync();
        foreach (var action in new[] { "VendorAuditCreated", "VendorAuditUpdated", "VendorAuditDeleted" })
            Assert.Contains(action, audit2.Select(a => a.Action));
        Assert.Contains(audit2, a => a.Action == "VendorAuditUpdated" && a.ActorUserId == cjt.Id && a.DiffJson!.Replace(" ", "").Contains("\"settledValue\":40000"));
        Assert.Contains(audit2, a => a.Action == "VendorAuditDeleted" && a.ActorUserId == admin.Id);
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
