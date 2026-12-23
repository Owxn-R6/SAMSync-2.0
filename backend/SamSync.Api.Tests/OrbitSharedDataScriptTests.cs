using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #24: db/056 copies ORBIT's customers and their people into the shared tables, and db/058 takes ORBIT's own copy out only
/// when all of it matches. Runs against the tables the db scripts make, where SAMSYNC_TEST_PG names a throwaway server (CI does);
/// without it this passes having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class OrbitSharedDataScriptTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Script_056_copies_into_empty_fields_once_and_058_only_drops_orbits_copy_when_everything_matches()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            // The real tables, as the db scripts make them, with their defaults. 016 adds the people lists, 019 retirement
            foreach (var script in new[] { "001_schemas_and_roles.sql", "002_init_40_tables.sql", "016_account_people_lists.sql", "019_account_retirement.sql" })
            {
                await Execute(connection, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", script)));
            }
            await Execute(connection, """
                INSERT INTO shared.users (full_name, email, app_role) VALUES ('Cara Jones', 'cara@example.test', 'CJT');
                INSERT INTO samsync.lookup_catalog (category, code, display_name) VALUES ('IntelligenceAnalyst', 'ian', 'Ian Analyst');
                INSERT INTO shared.accounts (name) VALUES ('Alpha Ltd'), ('Twin Ltd'), ('Twin Ltd');
                INSERT INTO orbit.configurations (config_key, value_json) VALUES ('orbit.workspace', '{"save": 7, "work": {"data": {
                    "cust": {"Gamma Ltd": {"am": "Gina AM", "sn": {"sys": "abc123"}}},
                    "am": {"Alpha Ltd": "Alan AM", "Twin Ltd": "X"},
                    "svc": {"Alpha Ltd": {"intel": true, "intelName": "Ian Analyst", "cjt": true, "cjtName": "Cara Jones"}},
                    "rules": {"Alpha Ltd": {"t": 1}}}}}');
                """);
            var copy = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "056_orbit_onto_shared_data.sql"));
            var drop = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "058_drop_orbit_own_customer_tables.sql"));
            const string Everything = "SELECT md5(string_agg(t, ',' ORDER BY t)) FROM (SELECT a::text AS t FROM shared.accounts a UNION ALL SELECT p::text FROM samsync.account_profiles p) x";
            const string Saved = "SELECT value_json::text FROM orbit.configurations WHERE config_key = 'orbit.workspace'";

            await Execute(connection, copy);
            var once = await Scalar(connection, Everything);
            Assert.Equal("Alan AM|true", await Scalar(connection, "SELECT account_manager || '|' || (account_manager_set_locally_at IS NOT NULL) FROM shared.accounts WHERE name = 'Alpha Ltd'"));
            Assert.Equal("abc123|Gina AM", await Scalar(connection, "SELECT servicenow_account_id || '|' || account_manager FROM shared.accounts WHERE name = 'Gamma Ltd'"));
            Assert.Equal("true|Ian Analyst|Cara Jones", await Scalar(connection, """
                SELECT p.is_managed_service || '|' || l.display_name || '|' || u.full_name FROM samsync.account_profiles p JOIN shared.accounts a ON a.id = p.account_id
                JOIN samsync.lookup_catalog l ON l.id = p.intel_analyst_lookup_id JOIN shared.users u ON u.id = p.cjt_contact_user_id WHERE a.name = 'Alpha Ltd'
                """));
            Assert.Equal("0", await Scalar(connection, "SELECT count(*) FROM shared.accounts WHERE name = 'Twin Ltd' AND account_manager IS NOT NULL"));
            await Execute(connection, copy);
            Assert.Equal(once, await Scalar(connection, Everything));

            // Twin Ltd matches two customers, so ORBIT's copy stays
            var held = await Scalar(connection, Saved);
            await Execute(connection, drop);
            Assert.Equal(held, await Scalar(connection, Saved));

            await Execute(connection, "UPDATE shared.accounts SET archived_at = now() WHERE id = (SELECT min(id::text)::uuid FROM shared.accounts WHERE name = 'Twin Ltd'); UPDATE shared.accounts SET account_manager = 'X' WHERE name = 'Twin Ltd' AND archived_at IS NULL");
            await Execute(connection, drop);
            var after = await Scalar(connection, Saved);
            Assert.DoesNotContain("Gamma Ltd", after);
            Assert.DoesNotContain("\"am\"", after);
            Assert.DoesNotContain("\"svc\"", after);
            Assert.Contains("\"rules\"", after);
            Assert.Equal("8", await Scalar(connection, "SELECT value_json->>'save' FROM orbit.configurations WHERE config_key = 'orbit.workspace'"));
            await Execute(connection, drop);
            Assert.Equal(after, await Scalar(connection, Saved));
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
        return Convert.ToString(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
