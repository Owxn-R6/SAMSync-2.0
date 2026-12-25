using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #178: db/111 records when a renewal's notice was served and when a project was completed, on every write path,
/// and the lists the timeline reads carry those dates. Runs where SAMSYNC_TEST_PG names a throwaway server (CI does);
/// without it the test fails and says how to start one.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class TimelineDatesScriptTests
{
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task Triggers_set_keep_and_clear_the_dates_whatever_an_app_sends()
    {
        await WithDatabase(async connection =>
        {
            await Execute(connection, """
                CREATE SCHEMA shared; CREATE SCHEMA samsync;
                CREATE TABLE shared.account_renewals (n int PRIMARY KEY, is_notice_served boolean NOT NULL, note text);
                CREATE TABLE samsync.consultancy_projects (n int PRIMARY KEY, status_code text NOT NULL, description text);
                """);
            var script = await Script();
            await Execute(connection, script);
            await Execute(connection, script);

            const string Renewal = "SELECT CASE WHEN notice_served_at IS NULL THEN 'none' WHEN notice_served_at = '2001-01-01' THEN 'sent' ELSE 'set' END FROM shared.account_renewals WHERE n = 1";
            const string Project = "SELECT CASE WHEN completed_at IS NULL THEN 'none' WHEN completed_at = '2001-01-01' THEN 'sent' ELSE 'set' END FROM samsync.consultancy_projects WHERE n = 1";

            // An app's own value is replaced, on insert and update
            await Execute(connection, "INSERT INTO shared.account_renewals VALUES (1, false, null, '2001-01-01')");
            await Execute(connection, "INSERT INTO samsync.consultancy_projects VALUES (1, 'New', null, '2001-01-01')");
            Assert.Equal("none", await Scalar(connection, Renewal));
            Assert.Equal("none", await Scalar(connection, Project));

            await Execute(connection, "UPDATE shared.account_renewals SET is_notice_served = true WHERE n = 1");
            await Execute(connection, "UPDATE samsync.consultancy_projects SET status_code = 'Completed' WHERE n = 1");
            Assert.Equal("set", await Scalar(connection, Renewal));
            Assert.Equal("set", await Scalar(connection, Project));

            // Later saves keep the first date, even if they send another
            var served = await Scalar(connection, "SELECT notice_served_at::text FROM shared.account_renewals WHERE n = 1");
            var done = await Scalar(connection, "SELECT completed_at::text FROM samsync.consultancy_projects WHERE n = 1");
            await Execute(connection, "UPDATE shared.account_renewals SET note = 'x', notice_served_at = '2001-01-01' WHERE n = 1");
            await Execute(connection, "UPDATE samsync.consultancy_projects SET description = 'x', completed_at = '2001-01-01' WHERE n = 1");
            Assert.Equal(served, await Scalar(connection, "SELECT notice_served_at::text FROM shared.account_renewals WHERE n = 1"));
            Assert.Equal(done, await Scalar(connection, "SELECT completed_at::text FROM samsync.consultancy_projects WHERE n = 1"));

            // Undone: no date
            await Execute(connection, "UPDATE shared.account_renewals SET is_notice_served = false WHERE n = 1");
            await Execute(connection, "UPDATE samsync.consultancy_projects SET status_code = 'In Progress' WHERE n = 1");
            Assert.Equal("none", await Scalar(connection, Renewal));
            Assert.Equal("none", await Scalar(connection, Project));

            // Created already served or completed: dated when created
            await Execute(connection, "INSERT INTO shared.account_renewals (n, is_notice_served) VALUES (2, true)");
            await Execute(connection, "INSERT INTO samsync.consultancy_projects (n, status_code) VALUES (2, 'Completed')");
            Assert.Equal("1", await Scalar(connection, "SELECT count(*) FROM shared.account_renewals WHERE n = 2 AND notice_served_at IS NOT NULL"));
            Assert.Equal("1", await Scalar(connection, "SELECT count(*) FROM samsync.consultancy_projects WHERE n = 2 AND completed_at IS NOT NULL"));
        });
    }

    [Fact]
    public async Task Renewal_and_project_lists_carry_the_dates()
    {
        await WithDatabase(async connection =>
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            await Execute(connection, await Script());
            var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Acme", IsActive = true };
            db.Accounts.Add(account);
            var renewal = new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = account.Id, StartDate = new(2026, 1, 1), EndDate = new(2027, 1, 1) };
            var project = new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = account.Id, ProjectName = "Upgrade" };
            db.AccountRenewals.Add(renewal);
            db.ConsultancyProjects.Add(project);
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            Assert.Equal("", (await repo.GetRenewalsAsync(account.Id.ToString())).Single().NoticeServedAt);
            Assert.Equal("", (await repo.GetProjectsAsync()).Single().CompletedAt);

            renewal.IsNoticeServed = true;
            project.StatusCode = "Completed";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$", (await repo.GetRenewalsAsync(account.Id.ToString())).Single().NoticeServedAt);
            Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$", (await repo.GetProjectsAsync()).Single().CompletedAt);
        });
    }

    private static async Task WithDatabase(Func<string, Task> test)
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await test(connection);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    private static Task<string> Script() => File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "111_timeline_dates.sql"));

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string> Scalar(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        var value = await cmd.ExecuteScalarAsync();
        return value is DBNull or null ? "" : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
