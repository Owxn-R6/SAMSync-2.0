using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #486: db/098 adds "Can be assigned to" (on for everyone) and moves typed names onto user ids where they match one
/// person, exactly or else ignoring case. Names that match nobody, or more than one person, are kept. Runs where SAMSYNC_TEST_PG
/// names a throwaway server (CI does); without it the test fails and says how to start one.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class PeopleLookupScriptTests
{
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task Script_098_links_names_that_match_one_user_and_keeps_the_rest()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA shared; CREATE SCHEMA samsync;
                CREATE TABLE shared.users (id uuid PRIMARY KEY, full_name text NOT NULL, is_active boolean NOT NULL DEFAULT true, archived_at timestamptz);
                CREATE TABLE samsync.lookup_catalog (id uuid PRIMARY KEY, category text, display_name text NOT NULL);
                CREATE TABLE samsync.account_profiles (n int PRIMARY KEY,
                    sam_support_user_id uuid, sam_support_lookup_id uuid, intel_analyst_user_id uuid, intel_analyst_lookup_id uuid,
                    l3_escalation_user_id uuid, l3_escalation_lookup_id uuid, itxm_specialist_user_id uuid, itxm_specialist_lookup_id uuid);
                CREATE TABLE samsync.account_activities (n int PRIMARY KEY, follow_up_owner text);
                INSERT INTO shared.users VALUES
                    ('00000000-0000-0000-0000-00000000000a', 'Ann Lee', true, NULL),
                    ('00000000-0000-0000-0000-00000000000b', 'Bob Day', false, NULL),          -- retired: still matched, old records keep him
                    ('00000000-0000-0000-0000-00000000000c', 'Cat Fox', true, NULL),
                    ('00000000-0000-0000-0000-00000000000d', 'cat fox', true, NULL),           -- two people, ignoring case
                    ('00000000-0000-0000-0000-00000000000e', 'Dan Gone', true, now());         -- deleted: never matched
                INSERT INTO samsync.lookup_catalog VALUES
                    ('10000000-0000-0000-0000-000000000001', 'IntelligenceAnalyst', 'Ann Lee'),
                    ('10000000-0000-0000-0000-000000000002', 'IntelligenceAnalyst', ' bob DAY '),
                    ('10000000-0000-0000-0000-000000000003', 'IntelligenceAnalyst', 'CAT FOX'),
                    ('10000000-0000-0000-0000-000000000004', 'ItxmSpecialist', 'Dan Gone'),
                    ('10000000-0000-0000-0000-000000000005', 'ItxmSpecialist', 'Cat Fox');
                INSERT INTO samsync.account_profiles (n, sam_support_lookup_id, intel_analyst_lookup_id, l3_escalation_lookup_id, itxm_specialist_lookup_id) VALUES
                    (1, '10000000-0000-0000-0000-000000000001', '10000000-0000-0000-0000-000000000002', '10000000-0000-0000-0000-000000000003', '10000000-0000-0000-0000-000000000004'),
                    (2, NULL, NULL, NULL, '10000000-0000-0000-0000-000000000005');
                INSERT INTO samsync.account_activities VALUES (1, 'ann lee'), (2, 'Someone Else'), (3, NULL), (4, 'Cat Fox');
                """);
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "098_people_lookup.sql"));

            await Execute(connection, script);
            await Execute(connection, script);

            const string Profiles = """
                SELECT string_agg(concat_ws('/', right(coalesce(sam_support_user_id::text, '-'), 1), right(coalesce(sam_support_lookup_id::text, '-'), 1),
                    right(coalesce(intel_analyst_user_id::text, '-'), 1), right(coalesce(intel_analyst_lookup_id::text, '-'), 1),
                    right(coalesce(l3_escalation_user_id::text, '-'), 1), right(coalesce(l3_escalation_lookup_id::text, '-'), 1),
                    right(coalesce(itxm_specialist_user_id::text, '-'), 1), right(coalesce(itxm_specialist_lookup_id::text, '-'), 1)), ' ' ORDER BY n)
                FROM samsync.account_profiles
                """;
            // Exact (Ann), ignoring case and spaces (Bob, retired), ambiguous (CAT FOX, kept), deleted user (kept), exact beats a case-only twin (Cat Fox)
            Assert.Equal("a/-/b/-/-/3/-/4 -/-/-/-/-/-/c/-", await Scalar(connection, Profiles));
            Assert.Equal("a|ann lee,-|Someone Else,-|,c|Cat Fox", await Scalar(connection,
                "SELECT string_agg(right(coalesce(follow_up_owner_user_id::text, '-'), 1) || '|' || coalesce(follow_up_owner, ''), ',' ORDER BY n) FROM samsync.account_activities"));
            Assert.Equal("5", await Scalar(connection, "SELECT count(*) FROM shared.users WHERE can_be_assigned"));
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
