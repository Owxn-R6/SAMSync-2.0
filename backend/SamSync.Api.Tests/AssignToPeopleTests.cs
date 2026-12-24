using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #486: people are assigned from the users table, and only users who can be assigned to are accepted. Names kept
/// from before (no matching user) stay while sent back unchanged. The real-PostgreSQL tests need SAMSYNC_TEST_PG.
/// </summary>
public sealed class AssignToPeopleTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string Server => TestEnvironment.Postgres;

    private static readonly AppUser[] Users =
    [
        new() { Id = "u1", FullName = "Ana Lyst", Email = "ana@example.test" },
        new() { Id = "u2", FullName = "Bo Rider", Email = "bo@example.test", IsAssignable = false },
        new() { Id = "u3", FullName = "Cy Twin", Email = "cy1@example.test" },
        new() { Id = "u4", FullName = "cy twin", Email = "cy2@example.test" },
        new() { Id = "u5", FullName = "Di Gone", Email = "di@example.test", IsActive = false },
    ];

    private static (string? Id, string? Error) Resolve(string? id, string? name, string? existingId = null, string? existingName = null)
    {
        var error = Assignees.Resolve(Users, "Owner", ref id, name, existingId, existingName);
        return (id, error);
    }

    [Fact]
    public void Only_active_assignable_users_are_accepted_by_id()
    {
        Assert.Equal(("u1", null), Resolve("u1", null));
        Assert.NotNull(Resolve("u2", null).Error);      // can't be assigned to
        Assert.NotNull(Resolve("u5", null).Error);      // not active
        Assert.NotNull(Resolve("nobody", null).Error);
        Assert.Equal(("u2", null), Resolve("u2", "Bo Rider", "u2", "Bo Rider")); // sent back unchanged
    }

    [Fact]
    public void A_name_alone_finds_one_user_exactly_then_ignoring_case_and_spaces()
    {
        Assert.Equal(("u1", null), Resolve(null, "  ana   LYST "));
        Assert.Equal(("u1", null), Resolve("", "ana@example.test"));
        Assert.Equal(("u3", null), Resolve(null, "Cy Twin"));          // exact wins over the case-only twin
        Assert.Contains("more than one", Resolve(null, "CY TWIN").Error);
        Assert.Contains("nobody called", Resolve(null, "Ana Lyts").Error);
        Assert.NotNull(Resolve(null, "Bo Rider").Error);
        Assert.Equal((string.Empty, null), Resolve("", " "));          // clears
        Assert.Equal((null, null), Resolve("", "Old Name", null, "Old Name")); // an older name with no user stays
    }

    [Fact]
    public async Task The_api_takes_users_for_account_people_and_keeps_older_names()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = isolated.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");
        Account Fresh() => client.GetFromJsonAsync<List<Account>>("/api/accounts").Result!.Single(a => a.Id == "acc-001");

        var a = Fresh();
        Assert.Equal(("Samira Patel", "usr-003"), (a.SamSupportOwner, a.SamSupportOwnerUserId));
        Assert.Equal(("Hannah Wright", null), (a.IntelligenceAnalyst, a.IntelligenceAnalystUserId)); // a name from before, no user

        a.ItxmSpecialistUserId = "usr-004";
        a.L3Escalation = "jordan  blake"; // a name alone, as an import sends it
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);
        var saved = Fresh();
        Assert.Equal(("Jordan Blake", "usr-004"), (saved.ItxmSpecialist, saved.ItxmSpecialistUserId));
        Assert.Equal(("Jordan Blake", "usr-004"), (saved.L3Escalation, saved.L3EscalationUserId));
        Assert.Equal("Hannah Wright", saved.IntelligenceAnalyst);

        a = Fresh(); a.IntelligenceAnalyst = "Someone Made Up";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);
        a = Fresh(); a.SamSupportOwnerUserId = "not-a-user";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);

        // Once someone can't be assigned to, nobody new can pick them, but where they are already set they stay
        isolated.Services.GetRequiredService<InMemoryStore>().Users.Single(u => u.Id == "usr-004").IsAssignable = false;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-001", Fresh())).StatusCode);
        a = Fresh(); a.SamSupportOwnerUserId = "usr-004";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);

        a = Fresh(); (a.ItxmSpecialistUserId, a.ItxmSpecialist) = ("", "");
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-001", a)).StatusCode);
        Assert.Equal(string.Empty, Fresh().ItxmSpecialist);
    }

    [Fact]
    public async Task Postgres_saves_every_person_field_as_a_user()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var (ana, bo) = (Guid.NewGuid(), Guid.NewGuid());
            db.Users.AddRange(new SharedUser { Id = ana, FullName = "Ana Lyst", Email = "ana@example.test" },
                new SharedUser { Id = bo, FullName = "Bo Rider", Email = "bo@example.test" });
            var oldName = new SamLookupItem { Id = Guid.NewGuid(), Category = "ItxmSpecialist", Code = "p_old", DisplayName = "Old Name" };
            db.LookupCatalog.Add(oldName);
            var accountId = Guid.NewGuid();
            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso" });
            await db.SaveChangesAsync();
            db.AccountProfiles.Add(new SamAccountProfile { AccountId = accountId, ItxmSpecialistLookupId = oldName.Id });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            // Account people: a user replaces nothing it shouldn't; the older list name stays while unchanged (null)
            var account = (await repo.GetAccountsAsync()).Single();
            Assert.Equal(("Old Name", null), (account.ItxmSpecialist, account.ItxmSpecialistUserId));
            account.SamSupportOwnerUserId = ana.ToString();
            await repo.UpdateAccountAsync(account.Id, account, "x@example.test");
            db.ChangeTracker.Clear();
            account = (await repo.GetAccountsAsync()).Single();
            Assert.Equal(("Ana Lyst", ana.ToString(), "Old Name"), (account.SamSupportOwner, account.SamSupportOwnerUserId, account.ItxmSpecialist));
            account.ItxmSpecialistUserId = bo.ToString();
            await repo.UpdateAccountAsync(account.Id, account, "x@example.test");
            db.ChangeTracker.Clear();
            var profile = await db.AccountProfiles.SingleAsync();
            Assert.Equal((bo, (Guid?)null), (profile.ItxmSpecialistUserId!.Value, profile.ItxmSpecialistLookupId));

            // Project consultant and owner, then a task, a case, a document's consultant and a follow-up owner
            var project = await repo.CreateProjectAsync(new ConsultancyProject
            {
                ProjectName = "P", AccountId = accountId.ToString(), ConsultantUserId = bo.ToString(), OwnerUserId = ana.ToString(),
            }, "x@example.test");
            db.ChangeTracker.Clear();
            var shown = (await repo.GetProjectsAsync()).Single();
            Assert.Equal(("Bo Rider", "Ana Lyst"), (shown.Consultant, shown.OwnerName));
            shown.OwnerUserId = "";
            await repo.UpdateProjectAsync(project.Id, shown, "x@example.test");
            db.ChangeTracker.Clear();
            Assert.Equal((string.Empty, null), ((await repo.GetProjectsAsync()).Single().OwnerName, (await repo.GetProjectsAsync()).Single().OwnerUserId));

            var task = await repo.CreateTaskAsync(new ConsultancyTask { TaskName = "T", ProjectId = project.Id, AssignedUserId = ana.ToString() }, "x@example.test");
            var shownTask = (await repo.GetTasksAsync()).Single();
            Assert.Equal(("Ana Lyst", ana.ToString()), (shownTask.AssignedTo, shownTask.AssignedUserId));
            shownTask.AssignedUserId = null; // unchanged
            await repo.UpdateTaskAsync(task.Id, shownTask, "x@example.test");
            db.ChangeTracker.Clear();
            Assert.Equal("Ana Lyst", (await repo.GetTasksAsync()).Single().AssignedTo);

            var supportCase = await repo.CreateCaseAsync(new SupportCase { ShortDescription = "c", AssignedUserId = bo.ToString() }, "x@example.test");
            db.ChangeTracker.Clear();
            var shownCase = (await repo.GetCasesAsync()).Single();
            Assert.Equal(("Bo Rider", bo.ToString()), (shownCase.AssignedUser, shownCase.AssignedUserId));
            shownCase.AssignedUserId = "";
            await repo.UpdateCaseAsync(supportCase.Id, shownCase, "x@example.test");
            db.ChangeTracker.Clear();
            Assert.Null((await repo.GetCasesAsync()).Single().AssignedUserId);

            var activity = await repo.CreateActivityAsync(new AccountActivity
            {
                AccountId = accountId.ToString(), Type = "Call", Date = "2026-12-01", Summary = "s", FollowUpOwnerUserId = ana.ToString(),
            }, "x@example.test");
            db.ChangeTracker.Clear();
            var shownActivity = (await repo.GetActivityAsync(activity!.Id))!;
            Assert.Equal(("Ana Lyst", ana.ToString()), (shownActivity.FollowUpOwner, shownActivity.FollowUpOwnerUserId));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    [Fact]
    public async Task Script_091_moves_matching_names_to_users_and_keeps_the_rest()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA shared; CREATE SCHEMA samsync;
                CREATE TABLE shared.users (id uuid PRIMARY KEY, full_name text NOT NULL, is_active boolean NOT NULL DEFAULT true, archived_at timestamptz);
                CREATE TABLE samsync.consultancy_projects (id uuid PRIMARY KEY);
                CREATE TABLE samsync.lookup_catalog (id uuid PRIMARY KEY, category text, code text, display_name text);
                CREATE TABLE samsync.account_profiles (n int PRIMARY KEY,
                  sam_support_user_id uuid, sam_support_lookup_id uuid, intel_analyst_user_id uuid, intel_analyst_lookup_id uuid,
                  l3_escalation_user_id uuid, l3_escalation_lookup_id uuid, itxm_specialist_user_id uuid, itxm_specialist_lookup_id uuid);
                CREATE TABLE samsync.account_activities (n int PRIMARY KEY, follow_up_owner text);
                INSERT INTO shared.users VALUES
                  ('00000000-0000-0000-0000-00000000000a', 'Ana Lyst', true, NULL),
                  ('00000000-0000-0000-0000-00000000000b', 'Cy Twin', true, NULL),
                  ('00000000-0000-0000-0000-00000000000c', 'Cy  twin', true, NULL),
                  ('00000000-0000-0000-0000-00000000000d', 'Di Gone', false, NULL),
                  ('00000000-0000-0000-0000-00000000000e', 'Ed Linked', true, NULL);
                INSERT INTO samsync.lookup_catalog VALUES
                  ('10000000-0000-0000-0000-000000000001', 'IntelligenceAnalyst', 'p_1', 'ana  LYST'),
                  ('10000000-0000-0000-0000-000000000002', 'IntelligenceAnalyst', 'p_2', 'cy twin'),
                  ('10000000-0000-0000-0000-000000000003', 'ItxmSpecialist', 'p_3', 'Di Gone'),
                  ('10000000-0000-0000-0000-000000000004', 'ItxmSpecialist', 'user_00000000-0000-0000-0000-00000000000e', 'Renamed Since'),
                  ('10000000-0000-0000-0000-000000000005', 'ItxmSpecialist', 'p_5', 'Nobody Here');
                INSERT INTO samsync.account_profiles (n, sam_support_lookup_id, intel_analyst_lookup_id, itxm_specialist_lookup_id) VALUES
                  (1, '10000000-0000-0000-0000-000000000001', '10000000-0000-0000-0000-000000000002', '10000000-0000-0000-0000-000000000004'),
                  (2, NULL, NULL, '10000000-0000-0000-0000-000000000003'),
                  (3, NULL, NULL, '10000000-0000-0000-0000-000000000005');
                INSERT INTO samsync.account_activities VALUES (1, 'Ana Lyst'), (2, 'Somebody Else');
                """);
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "091_assign_to_users.sql"));
            await Execute(connection, script);
            await Execute(connection, script);

            // Ana by name ignoring case and spaces, Ed by db/016's user_ code. The twins, an inactive user and a stranger stay
            // as list names (L), to be listed on the Data quality page.
            static string Field(string f) => $"coalesce(right({f}_user_id::text, 1), CASE WHEN {f}_lookup_id IS NULL THEN '' ELSE 'L' END)";
            Assert.Equal("1:a,L,,e 2:,,,L 3:,,,L", await Scalar(connection, $"""
                SELECT string_agg(n || ':' || concat_ws(',', {Field("sam_support")}, {Field("intel_analyst")}, {Field("l3_escalation")},
                       {Field("itxm_specialist")}), ' ' ORDER BY n) FROM samsync.account_profiles
                """));
            Assert.Equal("1:a: 2::Somebody Else", await Scalar(connection, """
                SELECT string_agg(n || ':' || coalesce(right(follow_up_owner_user_id::text, 1), '') || ':' || coalesce(follow_up_owner, ''), ' ' ORDER BY n)
                  FROM samsync.account_activities
                """));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string> Scalar(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (await cmd.ExecuteScalarAsync())?.ToString() ?? string.Empty;
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "db"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
