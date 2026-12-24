using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #489: db/099 keeps shared.account_managers in step with the customers on every write path, merges case and spacing
/// variants, and lets an admin merge two spellings. Runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it
/// the test fails and says how to start one.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class AccountManagersScriptTests
{
    private static string Server => TestEnvironment.Postgres;
    private const string List = "SELECT coalesce(string_agg(name, '|' ORDER BY name_key), '') FROM shared.account_managers";
    private const string Customers = "SELECT string_agg(coalesce(account_manager, '-'), '|' ORDER BY n) FROM shared.accounts";

    [Fact]
    public async Task Backfill_keeps_the_most_used_spelling_and_tidies_every_customer()
    {
        await WithDatabase(async connection =>
        {
            await Execute(connection, """
                INSERT INTO shared.accounts (n, account_manager, archived_at) VALUES
                  (1, 'Jane Doe', NULL), (2, ' jane   doe ', NULL), (3, 'Jane Doe', NULL), (4, '', NULL),
                  (5, 'Old Name', now()), (6, NULL, NULL);
                """);
            var script = await Script();
            await Execute(connection, script);
            await Execute(connection, script);

            // An archived customer's name is tidied but not listed: the list only shows names in use
            Assert.Equal("Jane Doe", await Scalar(connection, List));
            Assert.Equal("Jane Doe|Jane Doe|Jane Doe|-|Old Name|-", await Scalar(connection, Customers));
        });
    }

    [Fact]
    public async Task Writes_add_new_names_merge_variants_and_remove_unused_names()
    {
        await WithDatabase(async connection =>
        {
            await Execute(connection, await Script());
            await Execute(connection, "INSERT INTO shared.accounts (n, account_manager) VALUES (1, 'Jane Doe'), (2, 'Sam Lee')");
            Assert.Equal("Jane Doe|Sam Lee", await Scalar(connection, List));

            // A case and spacing variant takes the listed spelling
            await Execute(connection, "INSERT INTO shared.accounts (n, account_manager) VALUES (3, '  JANE  doe')");
            Assert.Equal("Jane Doe|Sam Lee|Jane Doe", await Scalar(connection, Customers));

            // The last customer with a name moves on: the name goes
            await Execute(connection, "UPDATE shared.accounts SET account_manager = 'Pat Kim' WHERE n = 2");
            Assert.Equal("Jane Doe|Pat Kim", await Scalar(connection, List));

            // Archiving, deleting and clearing count as no longer used; un-archiving brings it back
            await Execute(connection, "UPDATE shared.accounts SET archived_at = now() WHERE n = 2");
            Assert.Equal("Jane Doe", await Scalar(connection, List));
            await Execute(connection, "UPDATE shared.accounts SET archived_at = NULL WHERE n = 2");
            Assert.Equal("Jane Doe|Pat Kim", await Scalar(connection, List));
            await Execute(connection, "DELETE FROM shared.accounts WHERE n = 2");
            await Execute(connection, "UPDATE shared.accounts SET account_manager = '' WHERE n = 1");
            Assert.Equal("Jane Doe", await Scalar(connection, List));
            await Execute(connection, "UPDATE shared.accounts SET account_manager = NULL WHERE n = 3");
            Assert.Equal("", await Scalar(connection, List));
        });
    }

    [Fact]
    public async Task Merge_moves_every_customer_to_the_chosen_spelling_as_a_hand_edit()
    {
        await WithDatabase(async connection =>
        {
            await Execute(connection, await Script());
            await Execute(connection, """
                INSERT INTO shared.accounts (n, account_manager) VALUES (1, 'Jon Smith'), (2, 'John Smith'), (3, 'jon smith'), (4, 'Sam Lee');
                """);

            Assert.Equal("2", await Scalar(connection, "SELECT shared.merge_account_managers(' jon  SMITH', 'John Smith', NULL)"));
            Assert.Equal("John Smith|John Smith|John Smith|Sam Lee", await Scalar(connection, Customers));
            Assert.Equal("John Smith|Sam Lee", await Scalar(connection, List));
            Assert.Equal("1|3", await Scalar(connection,
                "SELECT string_agg(n::text, '|' ORDER BY n) FROM shared.accounts WHERE account_manager_set_locally_at IS NOT NULL"));

            // The same name in other letters fixes how it's written
            Assert.Equal("3", await Scalar(connection, "SELECT shared.merge_account_managers('John Smith', 'JOHN SMITH', NULL)"));
            Assert.Equal("JOHN SMITH|Sam Lee", await Scalar(connection, List));
            await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, "SELECT shared.merge_account_managers('Sam Lee', '  ', NULL)"));
        });
    }

    // The account page shows the spelling db/099 stored, not what was typed
    [Fact]
    public async Task Saving_an_account_returns_the_stored_spelling()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(
                new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            await Execute(connection, await Script());
            db.Accounts.Add(new SamSyncOrbit.SharedData.Entities.SharedAccount { Id = Guid.NewGuid(), Name = "Other", AccountManager = "Jane Doe", IsActive = true });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            var created = await repo.CreateAccountAsync(new Account { Name = "Acme", AccountManager = "  jane   DOE " }, "nobody@example.test");
            Assert.Equal("Jane Doe", created.AccountManager);

            created.AccountManager = "sam  lee";
            Assert.Equal("sam lee", (await repo.UpdateAccountAsync(created.Id, created, "nobody@example.test"))!.AccountManager);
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
                CREATE SCHEMA shared;
                CREATE TABLE shared.accounts (n int PRIMARY KEY, account_manager text, archived_at timestamptz,
                    account_manager_set_locally_at timestamptz, updated_at timestamptz NOT NULL DEFAULT now(), updated_by_user_id uuid);
                """);
            await test(connection);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    private static Task<string> Script() => File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "099_account_managers.sql"));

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
