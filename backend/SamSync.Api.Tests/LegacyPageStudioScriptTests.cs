using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Code audit item 12: db/062 copies any legacy samsync.* Page Studio row missing from shared.*, keeps the shared.* version when
/// both exist, then drops the legacy tables. Runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it this passes
/// having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class LegacyPageStudioScriptTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Script_062_copies_missing_rows_keeps_shared_edits_and_drops_the_legacy_tables()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            foreach (var setup in new[] { "001_schemas_and_roles.sql", "008_api_clients_and_pages.sql" })
            {
                await Execute(connection, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", setup)));
            }
            // shared.* Page Studio tables as db/011 makes them (011 itself needs the whole platform schema)
            await Execute(connection, """
                CREATE TABLE shared.page_overrides (
                    app_key text NOT NULL, route_path text NOT NULL, title text NOT NULL DEFAULT '', description text NOT NULL DEFAULT '',
                    custom_html text NOT NULL DEFAULT '', updated_by text NOT NULL DEFAULT '', updated_at timestamptz NOT NULL DEFAULT now(),
                    PRIMARY KEY (app_key, route_path));
                CREATE TABLE shared.custom_pages (
                    app_key text NOT NULL, slug text NOT NULL, title text NOT NULL, description text NOT NULL DEFAULT '',
                    html_content text NOT NULL DEFAULT '', updated_by text NOT NULL DEFAULT '', updated_at timestamptz NOT NULL DEFAULT now(),
                    PRIMARY KEY (app_key, slug));
                INSERT INTO samsync.page_overrides (route_path, title) VALUES ('/accounts', 'Legacy accounts'), ('/cases', 'Only in legacy');
                INSERT INTO shared.page_overrides (app_key, route_path, title) VALUES ('samsync', '/accounts', 'Edited in Admin'), ('orbit', '/cases', 'ORBIT page');
                INSERT INTO samsync.custom_pages (slug, title) VALUES ('help', 'Help');
                """);
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "062_drop_legacy_page_studio_tables.sql"));

            await Execute(connection, script);

            Assert.Equal("Edited in Admin|Only in legacy", await Scalar(connection, "SELECT string_agg(title, '|' ORDER BY route_path) FROM shared.page_overrides WHERE app_key = 'samsync'"));
            Assert.Equal("ORBIT page", await Scalar(connection, "SELECT title FROM shared.page_overrides WHERE app_key = 'orbit'"));
            Assert.Equal("Help", await Scalar(connection, "SELECT title FROM shared.custom_pages WHERE app_key = 'samsync' AND slug = 'help'"));
            Assert.Equal("", await Scalar(connection, "SELECT to_regclass('samsync.page_overrides')::text"));
            Assert.Equal("", await Scalar(connection, "SELECT to_regclass('samsync.custom_pages')::text"));

            await Execute(connection, script);
            Assert.Equal("3", await Scalar(connection, "SELECT count(*) FROM shared.page_overrides"));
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
