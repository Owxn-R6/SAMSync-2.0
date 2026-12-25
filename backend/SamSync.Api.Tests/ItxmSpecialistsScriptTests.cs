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
/// Issue #535: db/108 makes ITXM Specialist a typed name, copies each customer's old user or list name into it without losing
/// any, and lists the names in use for the type-ahead. Runs where SAMSYNC_TEST_PG names a throwaway server (CI does).
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class ItxmSpecialistsScriptTests
{
    private static string Server => TestEnvironment.Postgres;
    private const string List = "SELECT coalesce(string_agg(name, '|' ORDER BY name_key), '') FROM samsync.itxm_specialists";
    private const string Names = "SELECT string_agg(coalesce(p.itxm_specialist, '-'), '|' ORDER BY a.n) FROM samsync.account_profiles p JOIN shared.accounts a ON a.id = p.account_id";

    [Fact]
    public async Task Backfill_copies_the_user_else_the_old_list_name_and_a_rerun_keeps_a_cleared_name_cleared()
    {
        await WithDatabase(async connection =>
        {
            await Execute(connection, """
                INSERT INTO shared.users (id, full_name) VALUES ('00000000-0000-0000-0000-0000000000a1', 'Uma User');
                INSERT INTO samsync.lookup_catalog (id, display_name) VALUES ('00000000-0000-0000-0000-0000000000b1', 'Lou  List');
                INSERT INTO shared.accounts (id, n, archived_at) SELECT ('00000000-0000-0000-0000-00000000000' || i)::uuid, i, CASE WHEN i = 4 THEN now() END
                  FROM generate_series(1, 5) i;
                INSERT INTO samsync.account_profiles (account_id, itxm_specialist_user_id, itxm_specialist_lookup_id) VALUES
                  ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-0000000000a1', '00000000-0000-0000-0000-0000000000b1'),
                  ('00000000-0000-0000-0000-000000000002', NULL, '00000000-0000-0000-0000-0000000000b1'),
                  ('00000000-0000-0000-0000-000000000003', NULL, NULL),
                  ('00000000-0000-0000-0000-000000000004', '00000000-0000-0000-0000-0000000000a1', NULL),
                  ('00000000-0000-0000-0000-000000000005', '00000000-0000-0000-0000-0000000000a1', NULL);
                """);
            var script = await Script();
            await Execute(connection, script);

            // The user wins over the list, as the apps showed it; an archived customer keeps its name but doesn't list it
            Assert.Equal("Uma User|Lou List|-|Uma User|Uma User", await Scalar(connection, Names));
            Assert.Equal("Lou List|Uma User", await Scalar(connection, List));

            // Sync clears the old columns with the name, so running the script again doesn't bring it back
            await Execute(connection, "UPDATE samsync.account_profiles SET itxm_specialist = NULL, itxm_specialist_user_id = NULL, itxm_specialist_lookup_id = NULL WHERE account_id = '00000000-0000-0000-0000-000000000005'");
            await Execute(connection, script);
            Assert.Equal("Uma User|Lou List|-|Uma User|-", await Scalar(connection, Names));
        });
    }

    [Fact]
    public async Task Writes_tidy_the_name_use_the_listed_spelling_and_unused_names_drop_off()
    {
        await WithDatabase(async connection =>
        {
            await Execute(connection, await Script());
            await Execute(connection, """
                INSERT INTO shared.accounts (id, n) SELECT ('00000000-0000-0000-0000-00000000000' || i)::uuid, i FROM generate_series(1, 3) i;
                INSERT INTO samsync.account_profiles (account_id, itxm_specialist) VALUES ('00000000-0000-0000-0000-000000000001', 'Dana Free');
                INSERT INTO samsync.account_profiles (account_id, itxm_specialist) VALUES ('00000000-0000-0000-0000-000000000002', '  dana   FREE ');
                INSERT INTO samsync.account_profiles (account_id, itxm_specialist) VALUES ('00000000-0000-0000-0000-000000000003', '  ');
                """);
            Assert.Equal("Dana Free|Dana Free|-", await Scalar(connection, Names));

            // Only the case of a customer's own name changing is kept, so a spelling can be put right
            await Execute(connection, "UPDATE samsync.account_profiles SET itxm_specialist = 'DANA FREE' WHERE account_id = '00000000-0000-0000-0000-000000000002'");
            Assert.Equal("Dana Free|DANA FREE|-", await Scalar(connection, Names));

            await Execute(connection, "UPDATE samsync.account_profiles SET itxm_specialist = 'Pat Kim' WHERE itxm_specialist ILIKE 'dana free'");
            Assert.Equal("Pat Kim", await Scalar(connection, List));
            await Execute(connection, "UPDATE shared.accounts SET archived_at = now()");
            Assert.Equal("", await Scalar(connection, List));
        });
    }

    // The account page shows the spelling db/108 stored, the old user goes, and the list feeds the type-ahead
    [Fact]
    public async Task Saving_an_account_stores_the_name_and_clears_the_old_user()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            await Execute(connection, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "099_account_managers.sql")));
            await Execute(connection, await Script());
            var user = new SharedUser { Id = Guid.NewGuid(), FullName = "Uma User", Email = "uma@example.test" };
            var other = Guid.NewGuid();
            db.AddRange(user, new SharedAccount { Id = other, Name = "Other", IsActive = true });
            await db.SaveChangesAsync();
            db.Add(new SamAccountProfile { AccountId = other, ItxmSpecialist = "Dana Free" });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            var created = await repo.CreateAccountAsync(new Account { Name = "Acme", ItxmSpecialist = " dana  FREE" }, "nobody@example.test");
            Assert.Equal("Dana Free", created.ItxmSpecialist);

            await Execute(connection, $"UPDATE samsync.account_profiles SET itxm_specialist_user_id = '{user.Id}' WHERE account_id = '{created.Id}'");
            db.ChangeTracker.Clear();   // a new request, as in the app
            created.ItxmSpecialist = "Not A User";
            Assert.Equal("Not A User", (await repo.UpdateAccountAsync(created.Id, created, "nobody@example.test"))!.ItxmSpecialist);
            Assert.Equal("-", await Scalar(connection, $"SELECT coalesce(itxm_specialist_user_id::text, '-') FROM samsync.account_profiles WHERE account_id = '{created.Id}'"));
            Assert.Equal(["Dana Free", "Not A User"], await repo.GetItxmSpecialistsAsync());
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    private static async Task WithDatabase(Func<string, Task> test)
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA shared; CREATE SCHEMA samsync;
                CREATE FUNCTION shared.tidy_account_manager(p text) RETURNS text LANGUAGE sql IMMUTABLE
                    AS $$ SELECT NULLIF(btrim(regexp_replace(p, '\s+', ' ', 'g')), '') $$;
                CREATE TABLE shared.users (id uuid PRIMARY KEY, full_name text NOT NULL);
                CREATE TABLE samsync.lookup_catalog (id uuid PRIMARY KEY, display_name text NOT NULL);
                CREATE TABLE shared.accounts (id uuid PRIMARY KEY, n int NOT NULL, archived_at timestamptz);
                CREATE TABLE samsync.account_profiles (account_id uuid PRIMARY KEY REFERENCES shared.accounts(id),
                    itxm_specialist_user_id uuid, itxm_specialist_lookup_id uuid, archived_at timestamptz);
                """);
            await test(connection);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    private static Task<string> Script() => File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "108_itxm_specialists.sql"));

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
