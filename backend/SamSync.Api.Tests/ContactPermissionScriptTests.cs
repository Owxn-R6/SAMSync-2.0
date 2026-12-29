using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #726: db/162 rewrites permission spellings, leaves the rest and can run again. Needs SAMSYNC_TEST_PG.</summary>
[Collection("Real PostgreSQL")]
public sealed class ContactPermissionScriptTests
{
    [Fact]
    public async Task Script_162_normalises_variants_keeps_unknown_values_and_runs_twice()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Pooling = false }.ConnectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name}", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString);
            await connection.OpenAsync();
            var notices = new List<string>();
            connection.Notice += (_, e) => notices.Add(e.Notice.MessageText);
            async Task<object?> Run(string sql)
            {
                await using var cmd = new NpgsqlCommand(sql, connection);
                return await cmd.ExecuteScalarAsync();
            }

            await Run("""
                CREATE SCHEMA shared;
                CREATE TABLE shared.contacts (n int PRIMARY KEY, account_permission text);
                INSERT INTO shared.contacts VALUES (1, 'viewer  with reports '), (2, 'SystemAdministrator'), (3, 'User'), (4, 'Owner'), (5, NULL);
                """);
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "db", "162_contact_permission_spellings.sql"))) root = root.Parent;
            var script = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "db", "162_contact_permission_spellings.sql"));

            await Run(script);
            await Run(script);

            Assert.Equal("Viewer with reports|System Administrator|User|Owner|-",
                await Run("SELECT string_agg(coalesce(account_permission, '-'), '|' ORDER BY n) FROM shared.contacts"));
            Assert.Equal(
                ["Contact permissions: 2 normalised, 1 unknown left as they are, 1 with none.",
                 "Contact permissions: 0 normalised, 1 unknown left as they are, 1 with none."], notices);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
