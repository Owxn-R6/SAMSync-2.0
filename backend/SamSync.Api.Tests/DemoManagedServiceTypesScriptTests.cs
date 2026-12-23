using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #264: db/067 maps the demo seed's retired Managed Service Types to current ones, in a demo database only.
/// Runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it this passes having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class DemoManagedServiceTypesScriptTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Theory]
    [InlineData("samsync_demo_test", "Tier 1|Tier 2|QBR|Other|")]
    [InlineData("samsync_test", "Managed Atlas|Hosted SLM|QBR|Other|")]
    public async Task Script_067_maps_retired_types_only_in_a_demo_database(string prefix, string expected)
    {
        if (Server is null) return;
        var name = $"{prefix}_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA samsync;
                CREATE TABLE samsync.account_profiles (n int PRIMARY KEY, managed_service_type text);
                INSERT INTO samsync.account_profiles VALUES (1, 'Managed Atlas'), (2, 'Hosted SLM'), (3, 'QBR'), (4, 'Other'), (5, NULL);
                """);
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "067_demo_managed_service_types.sql"));

            await Execute(connection, script);
            await Execute(connection, script);

            Assert.Equal(expected, await Scalar(connection, "SELECT string_agg(coalesce(managed_service_type, ''), '|' ORDER BY n) FROM samsync.account_profiles"));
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
