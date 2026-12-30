using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// What a consultant writes on a project, and Customer Journey reads in ORBIT: when it finishes, what it's waiting on, the
/// day it was finished and its notes (db/118_customer_journey.sql).
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class CustomerJourneyProjectTests
{
    private const string Actor = "lead@example.test";
    private static string Server => TestEnvironment.Postgres;

    [Theory]
    [InlineData("", true)]
    [InlineData("2027-01-14", true)]
    [InlineData("2027-02-30", false)]
    [InlineData("14/01/2027", false)]
    [InlineData("soon", false)]
    public void The_finish_day_is_a_real_day_or_empty(string day, bool allowed) =>
        Assert.Equal(!allowed, AccountFieldOptions.ValidateProject(new ConsultancyProject { ProjectName = "Install", DueDate = day }, existing: null).ContainsKey(nameof(ConsultancyProject.DueDate)));

    [Theory]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void What_it_is_waiting_on_is_short(int letters, bool allowed) =>
        Assert.Equal(!allowed, AccountFieldOptions.ValidateProject(new ConsultancyProject { ProjectName = "Install", WaitingOn = new string('a', letters) }, existing: null).ContainsKey(nameof(ConsultancyProject.WaitingOn)));

    [Fact]
    public async Task A_project_keeps_its_finish_day_what_it_waits_on_the_day_it_was_finished_and_only_its_own_notes()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            var scripts = Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
                .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f)))
                .Order(StringComparer.Ordinal).ToList();
            // Customer Journey's script says it's safe to run twice
            foreach (var script in scripts.Append(scripts.Single(f => f.EndsWith("118_customer_journey.sql", StringComparison.Ordinal))))
            {
                await Execute(connection, await File.ReadAllTextAsync(script));
            }

            await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            var (lead, accountId) = (new SharedUser { Id = Guid.NewGuid(), FullName = "Lee Lead", Email = Actor }, Guid.NewGuid());
            db.AddRange(lead, new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            var project = await repo.CreateProjectAsync(new ConsultancyProject
            {
                AccountId = accountId.ToString(), ProjectName = "Install", DueDate = "2027-01-14", WaitingOn = "  a list of servers ",
            }, Actor);
            Assert.Equal(("2027-01-14", "a list of servers"), (project.DueDate, project.WaitingOn));
            Assert.Null(await CompletedAt());
            // This is about the days: a project from before SOWs drove tasks
            await Execute(connection, "UPDATE samsync.consultancy_projects SET sow_required = false");
            db.ChangeTracker.Clear();

            // Nothing holding it up any more, and no finish day. Then it's finished, and a later edit doesn't move that day
            project.DueDate = project.WaitingOn = "";
            project.Status = "Completed";
            project = (await repo.UpdateProjectAsync(project.Id, project, Actor))!;
            Assert.Equal(("", ""), (project.DueDate, project.WaitingOn));
            var finished = await CompletedAt();
            Assert.NotNull(finished);
            project.Description = "Went well";
            await repo.UpdateProjectAsync(project.Id, project, Actor);
            Assert.Equal(finished, await CompletedAt());
            // Opened again: it isn't finished
            project.Status = "In Progress";
            await repo.UpdateProjectAsync(project.Id, project, Actor);
            Assert.Null(await CompletedAt());

            // ORBIT reads the notes on projects, and never the ones on customers
            await Execute(connection, $"""
                INSERT INTO shared.timeline_notes (id, entity_type, entity_id, body, author_user_id) VALUES
                    (gen_random_uuid(), 'Project', '{project.Id}', 'Agents are on', '{lead.Id}'),
                    (gen_random_uuid(), 'Account', '{accountId}', 'Not for ORBIT', '{lead.Id}')
                """);
            Assert.Equal("Agents are on by Lee Lead", await Scalar("SELECT string_agg(body || ' by ' || written_by, '; ') FROM samsync.project_notes"));

            Task<object?> CompletedAt() => Scalar("SELECT completed_at FROM samsync.consultancy_projects");
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }

        async Task<object?> Scalar(string sql)
        {
            await using var conn = new NpgsqlConnection(connection);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(sql, conn);
            return await cmd.ExecuteScalarAsync() is { } value and not DBNull ? value : null;
        }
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
