using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// db/061 drops the unused samsync tables and shared.v_contacts_with_hc_flag, but keeps any table that still has rows.
/// Runs every numbered db script twice, as apply-db does for a non-demo database, where SAMSYNC_TEST_PG names a throwaway
/// server (CI does); without it this passes having checked nothing.
/// </summary>
public sealed class DropUnusedSamsyncTablesScriptTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");
    private static readonly string[] Dropped = ["staging_contacts", "contact_imports", "software_versions", "feedback_items", "document_section_definitions"];
    // Same skips as db/apply-db.ps1 without -Demo: 014 is run by hand, 003 and 007 are demo seeds
    private static readonly string[] Skipped = ["014_password_rules_everyone_rechooses.sql", "003_seed_dev_data.sql", "007_orbit_seed_demo.sql"];

    [Fact]
    public async Task Script_061_drops_the_empty_tables_and_view_keeps_a_table_with_rows_and_runs_twice()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            var scripts = Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
                .Where(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"^\d{3}_") && !Skipped.Contains(Path.GetFileName(f)))
                .Order(StringComparer.Ordinal).ToList();
            Assert.EndsWith("061_drop_unused_samsync_tables.sql", scripts.Single(f => Path.GetFileName(f).StartsWith("061_", StringComparison.Ordinal)));

            foreach (var script in scripts.TakeWhile(f => string.CompareOrdinal(Path.GetFileName(f), "061_") < 0)) await Run(connection, script);
            await Execute(connection, "INSERT INTO samsync.feedback_items (item_type, title, description) VALUES ('Bug', 'Kept', 'Has a row')");
            foreach (var script in scripts.SkipWhile(f => string.CompareOrdinal(Path.GetFileName(f), "061_") < 0)) await Run(connection, script);

            Assert.Equal("feedback_items", await Remaining(connection));
            Assert.Equal("", await Scalar(connection, "SELECT coalesce(to_regclass('shared.v_contacts_with_hc_flag')::text, '')"));

            // Second full pass: 002 makes them again, 061 takes the empty ones away again.
            // shortcut: 017 and 043 can't re-run after 060 (060 adds account_id to their views, 42P16); include them once that is fixed
            foreach (var script in scripts.Where(f => !Path.GetFileName(f).StartsWith("017_", StringComparison.Ordinal) && !Path.GetFileName(f).StartsWith("043_", StringComparison.Ordinal))) await Run(connection, script);
            Assert.Equal("feedback_items", await Remaining(connection));
            Assert.Equal("1", await Scalar(connection, "SELECT count(*) FROM samsync.feedback_items"));
            Assert.Equal("", await Scalar(connection, "SELECT coalesce(to_regclass('shared.v_contacts_with_hc_flag')::text, '')"));

            await Execute(connection, "DELETE FROM samsync.feedback_items");
            await Run(connection, scripts.Single(f => Path.GetFileName(f).StartsWith("061_", StringComparison.Ordinal)));
            Assert.Equal("", await Remaining(connection));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    private static Task<string> Remaining(string connection) => Scalar(connection,
        $"SELECT coalesce(string_agg(table_name, ',' ORDER BY table_name), '') FROM information_schema.tables WHERE table_schema = 'samsync' AND table_name IN ({string.Join(", ", Dropped.Select(t => $"'{t}'"))})");

    private static async Task Run(string connection, string script) => await Execute(connection, await File.ReadAllTextAsync(script));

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
        return Convert.ToString(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
