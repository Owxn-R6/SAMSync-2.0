using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #435: db/072 lets a new account's device count start empty, and leaves existing values alone.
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
