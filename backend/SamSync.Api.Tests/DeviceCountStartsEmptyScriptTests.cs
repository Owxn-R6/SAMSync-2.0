using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #435: db/072 lets a new account's device count start empty, and leaves existing values alone; db/073 clears the old 1000 default.
/// Runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it this passes having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class DeviceCountStartsEmptyScriptTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Script_072_drops_the_default_and_keeps_existing_counts()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA samsync;
                CREATE TABLE samsync.account_profiles (n int PRIMARY KEY, device_count int NOT NULL DEFAULT 0);
                INSERT INTO samsync.account_profiles VALUES (1, 850), (2, 0);
                """);
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "072_device_count_starts_empty.sql"));

            await Execute(connection, script);
            await Execute(connection, script);
            await Execute(connection, "INSERT INTO samsync.account_profiles (n) VALUES (3)");

            Assert.Equal("850|0|", await Scalar(connection, "SELECT string_agg(coalesce(device_count::text, ''), '|' ORDER BY n) FROM samsync.account_profiles"));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    // Owner decision (23 Dec): db/073 clears the old form's 1000 default where nobody or nothing set it, and only there
    [Fact]
    public async Task Script_073_clears_the_old_1000_default_only_where_it_was_never_set()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA shared;
                CREATE SCHEMA samsync;
                CREATE TABLE shared.products (id uuid PRIMARY KEY);
                CREATE TABLE shared.account_products (id uuid PRIMARY KEY, account_id uuid NOT NULL, archived_at timestamptz);
                CREATE TABLE shared.account_renewals (id uuid PRIMARY KEY);
                CREATE TABLE shared.renewal_products (renewal_id uuid, account_product_id uuid);
                CREATE TABLE samsync.account_profiles (n int PRIMARY KEY, device_count int, updated_at timestamptz NOT NULL DEFAULT now());
                INSERT INTO samsync.account_profiles (n, device_count) VALUES (1, 1000), (2, 999), (3, NULL);
                """);
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "073_snow_atlas_licences.sql"));

            await Execute(connection, script);
            // After it: a 1000 from Snow Atlas, and a 1000 typed by hand (it has a set date), are kept by a second run
            await Execute(connection, """
                INSERT INTO samsync.account_profiles (n, device_count, device_count_source, device_count_set_at) VALUES (4, 1000, 'SnowAtlas', now()), (5, 1000, NULL, now());
                """);
            await Execute(connection, script);

            Assert.Equal("|999||1000|1000", await Scalar(connection, "SELECT string_agg(coalesce(device_count::text, ''), '|' ORDER BY n) FROM samsync.account_profiles"));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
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
