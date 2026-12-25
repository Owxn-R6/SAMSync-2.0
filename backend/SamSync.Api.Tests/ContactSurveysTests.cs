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

/// <summary>Issue #553: the account's NPS and CSAT from its contacts' answers.</summary>
public sealed class SurveySummaryTests
{
    [Fact]
    public void Nps_is_promoters_minus_detractors_over_the_last_12_months_and_deleted_answers_count_for_nothing()
    {
        var today = new DateOnly(2027, 3, 1);
        SharedContactSurveyResponse A(string type, int score, int daysAgo = 10, bool deleted = false)
            => new() { SurveyType = type, Score = score, RespondedOn = today.AddDays(-daysAgo), ArchivedAt = deleted ? DateTimeOffset.UtcNow : null };
        var summary = ContactSurveysController.Summarise(
        [
            A("NPS", 10), A("NPS", 9), A("NPS", 8), A("NPS", 6, 1),   // 2 promoters, 1 passive, 1 detractor
            A("NPS", 0, 365), A("NPS", 0, deleted: true),            // a year old, and deleted: neither counts
            A("CSAT", 5), A("CSAT", 4), A("CSAT", 4),
        ], today);
        Assert.Equal(new ContactSurveysController.Summary(4, 2, 1, 25, 3, 4.3m, today.AddDays(-1)), summary);
        Assert.Equal(new ContactSurveysController.Summary(0, 0, 0, null, 0, null, null), ContactSurveysController.Summarise([], today));
        // Halves round away from zero, as Postgres does: 1 detractor and 7 passives is -12.5, so -13
        Assert.Equal(-13, ContactSurveysController.Summarise([A("NPS", 8), A("NPS", 8), A("NPS", 8), A("NPS", 8), A("NPS", 8), A("NPS", 8), A("NPS", 8), A("NPS", 1)], today).Nps);
    }

    [Theory]
    [InlineData("NPS", 0, true)]
    [InlineData("NPS", 10, true)]
    [InlineData("NPS", 11, false)]
    [InlineData("NPS", -1, false)]
    [InlineData("CSAT", 1, true)]
    [InlineData("CSAT", 5, true)]
    [InlineData("CSAT", 0, false)]
    [InlineData("CSAT", 6, false)]
    [InlineData("nps", 5, false)]
    [InlineData(null, 5, false)]
    public void Scores_are_checked_against_their_survey(string? type, int score, bool fine)
        => Assert.Equal(fine, SharedContactSurveyResponse.ScoreError(type, score) is null);
}

[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class ContactSurveysTests
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 0,
    };

    private static JsonElement Body(IActionResult r) => JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(r).Value, JsonSerializerOptions.Web);

    private static ContactSurveysController As(PlatformDbContext db, string email, string role) => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.Role, role)], "test")) },
        },
    };

    [Fact]
    public Task Answers_work_in_memory()
        => Scenario(new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"surveys-{Guid.NewGuid():N}").Options), null);

    [Fact]
    public async Task Answers_work_on_real_postgres_script_138_runs_twice_and_the_orbit_view_matches()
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
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "138_contact_surveys.sql"));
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
        var admin = new SharedUser { Id = Guid.NewGuid(), FullName = "Ada Admin", Email = "admin@example.test" };
        var (contoso, fabrikam) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" });
        var (alex, sam, gone, other) = (
            new SharedContact { Id = Guid.NewGuid(), AccountId = contoso.Id, FullName = "Alex Doe", Email = "Alex@Contoso.example", AccountPermission = "User" },
            new SharedContact { Id = Guid.NewGuid(), AccountId = contoso.Id, FullName = "Sam Roe", AccountPermission = "User" },
            new SharedContact { Id = Guid.NewGuid(), AccountId = contoso.Id, FullName = "Gone Person", AccountPermission = "User", ArchivedAt = DateTimeOffset.UtcNow },
            new SharedContact { Id = Guid.NewGuid(), AccountId = fabrikam.Id, FullName = "Fab Contact", AccountPermission = "User" });
        db.Users.Add(admin);
        db.Accounts.AddRange(contoso, fabrikam);
        db.Contacts.AddRange(alex, sam, gone, other);
        db.ContactSuppressions.Add(new SharedContactSuppression { Email = "alex@contoso.example", Source = "Staff", Channel = "Phone" });
        await db.SaveChangesAsync();
        var api = As(db, admin.Email, Roles.Admin);
        ContactSurveysController.ResponseInput In(Guid contact, string type, int score, DateOnly? on = null, string? comment = null) => new(contact, type, score, comment, on ?? today);

        Assert.Equal(404, Status(await api.Get(Guid.NewGuid(), default)));
        var empty = Body(await api.Get(contoso.Id, default));
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("summary").GetProperty("nps").ValueKind);
        // Only live contacts; the one who opted out of mailings is flagged, so no survey is ever sent to them
        Assert.Equal([("Alex Doe", true), ("Sam Roe", false)],
            empty.GetProperty("contacts").EnumerateArray().Select(c => (c.GetProperty("fullName").GetString(), c.GetProperty("suppressed").GetBoolean())).ToArray());

        // Validated: a contact of this account, a score in range for its survey, a day not in the future
        Assert.Equal(400, Status(await api.Create(contoso.Id, In(other.Id, "NPS", 9), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, In(gone.Id, "NPS", 9), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, In(alex.Id, "NPS", 11), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, In(alex.Id, "CSAT", 0), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, In(alex.Id, "Stars", 3), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, In(alex.Id, "NPS", 9, today.AddDays(1)), default)));
        Assert.Equal(400, Status(await api.Create(contoso.Id, In(alex.Id, "NPS", 9, comment: new string('x', 2001)), default)));

        // Alex: a detractor last year, a promoter now (both count, the old one is outside 12 months); Sam: passive; CSAT 4
        Body(await api.Create(contoso.Id, In(alex.Id, "NPS", 3, today.AddDays(-400)), default));
        Body(await api.Create(contoso.Id, In(alex.Id, "NPS", 10, today.AddDays(-5), "  Really helpful  "), default));
        Body(await api.Create(contoso.Id, In(sam.Id, "NPS", 6, today.AddDays(-2)), default));
        var detail = Body(await api.Create(contoso.Id, In(sam.Id, "CSAT", 4), default));
        var summary = detail.GetProperty("summary");
        Assert.Equal((2, 1, 1, 0, 1, 4.0m), (summary.GetProperty("npsResponses").GetInt32(), summary.GetProperty("promoters").GetInt32(), summary.GetProperty("detractors").GetInt32(),
            summary.GetProperty("nps").GetInt32(), summary.GetProperty("csatResponses").GetInt32(), summary.GetProperty("csatAverage").GetDecimal()));
        var alexRow = detail.GetProperty("contacts").EnumerateArray().Single(c => c.GetProperty("contactId").GetGuid() == alex.Id);
        Assert.Equal(10, alexRow.GetProperty("latestNps").GetProperty("score").GetInt32());
        Assert.Equal(JsonValueKind.Null, alexRow.GetProperty("latestCsat").ValueKind);
        Assert.Equal(4, detail.GetProperty("responses").GetArrayLength());
        Assert.Contains(detail.GetProperty("responses").EnumerateArray(), r => r.GetProperty("comment").GetString() == "Really helpful" && r.GetProperty("source").GetString() == "Manual");
        Body(await api.Create(fabrikam.Id, In(other.Id, "NPS", 0), default));

        // ORBIT reads the same summary from the view, and the database refuses a score out of range on its own
        if (connection is not null)
        {
            await using var conn = new NpgsqlConnection(connection);
            await conn.OpenAsync();
            await using (var cmd = new NpgsqlCommand($"SELECT nps_responses, promoters, detractors, nps, csat_responses, csat_average FROM shared.account_survey_summary WHERE account_id = '{contoso.Id}'", conn))
            await using (var row = await cmd.ExecuteReaderAsync())
            {
                Assert.True(await row.ReadAsync());
                Assert.Equal((2, 1, 1, 0, 1, 4.0m), (row.GetInt32(0), row.GetInt32(1), row.GetInt32(2), row.GetInt32(3), row.GetInt32(4), row.GetDecimal(5)));
            }
        }

        // Another account's answer isn't reachable through this one; deleting archives and is audited
        var samNps = detail.GetProperty("responses").EnumerateArray().First(r => r.GetProperty("contactId").GetGuid() == sam.Id && r.GetProperty("surveyType").GetString() == "NPS").GetProperty("id").GetGuid();
        Assert.Equal(404, Status(await api.Delete(fabrikam.Id, samNps, default)));
        Assert.Equal(204, Status(await api.Delete(contoso.Id, samNps, default)));
        Assert.Equal(404, Status(await api.Delete(contoso.Id, samNps, default)));
        Assert.Equal(100, Body(await api.Get(contoso.Id, default)).GetProperty("summary").GetProperty("nps").GetInt32());

        var audit = await db.AuditLogs.AsNoTracking().Where(a => a.EntityTable == "contact_survey_responses").ToListAsync();
        Assert.Equal(5, audit.Count(a => a.Action == "ContactSurveyResponseCreated" && a.ActorUserId == admin.Id));
        Assert.Contains(audit, a => a.Action == "ContactSurveyResponseDeleted" && a.EntityId == samNps);
        Assert.Equal(0, await db.OutboxEvents.CountAsync());   // nothing sent anywhere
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
