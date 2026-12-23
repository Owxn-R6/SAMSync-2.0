using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #439: db/074 backfills "Raised via" from what is already stored, in CaseOrigin.ForServiceNow's order, and leaves
/// Unknown when the data can't tell. Runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it this passes having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class CaseRaisedViaScriptTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Script_074_backfills_raised_via_without_guessing()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            // Every script before 074, as db/apply-db.ps1 runs them (DbScriptsSchemaTests' list)
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            var db = Path.Combine(RepositoryRoot(), "db");
            foreach (var script in Directory.GetFiles(db, "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f)) && string.CompareOrdinal(Path.GetFileName(f), "074") < 0)
                         .Order(StringComparer.Ordinal))
            {
                await Execute(connection, await File.ReadAllTextAsync(script));
            }

            await Execute(connection, """
                INSERT INTO shared.users (id, email, full_name, servicenow_user_id) VALUES ('00000000-0000-0000-0000-0000000000a1', 'our.person@example.com', 'Our Person', 'sn-usr-1');
                INSERT INTO shared.accounts (id, name) VALUES ('00000000-0000-0000-0000-0000000000d1', 'Test Co');
                INSERT INTO shared.contacts (id, account_id, full_name, servicenow_contact_id) VALUES ('00000000-0000-0000-0000-0000000000b1', '00000000-0000-0000-0000-0000000000d1', 'Cus Tomer', 'sn-contact-1');
                INSERT INTO shared.platform_connections (id, platform_type, connection_name, auth_mode) VALUES ('00000000-0000-0000-0000-0000000000c1', 'ServiceNow', 'SN', 'OAuthClientCredentials');
                INSERT INTO shared.cases (id, case_source, case_number, servicenow_case_id, servicenow_opened_by_id, vendor_case_ref, is_vendor_case) VALUES
                    ('00000000-0000-0000-0000-000000000001', 'Flexera',    'F-1',  NULL,      NULL,           'F-1', true),
                    ('00000000-0000-0000-0000-000000000002', 'Internal',   'S-1',  NULL,      NULL,           NULL, false),
                    ('00000000-0000-0000-0000-000000000003', 'ServiceNow', 'S-2',  'sys-s2',  'sn-usr-1',     NULL, false),
                    ('00000000-0000-0000-0000-000000000004', 'ServiceNow', 'O-1',  'sys-o1',  'sn-usr-1',     NULL, false),
                    ('00000000-0000-0000-0000-000000000005', 'ServiceNow', 'O-2',  'sys-o2',  NULL,           NULL, false),
                    ('00000000-0000-0000-0000-000000000006', 'ServiceNow', 'T-1',  'sys-t1',  'sn-usr-1',     NULL, false),
                    ('00000000-0000-0000-0000-000000000007', 'ServiceNow', 'C-1',  'sys-c1',  'sn-contact-1', NULL, false),
                    ('00000000-0000-0000-0000-000000000008', 'ServiceNow', 'U-1',  'sys-u1',  'sn-nobody',    NULL, false);
                -- S-2: SAMSync made it, then the ServiceNow sync found it by number
                INSERT INTO shared.audit_log (source_app, action, entity_schema, entity_table, entity_id) VALUES ('samsync', 'CaseCreated', 'shared', 'cases', '00000000-0000-0000-0000-000000000003');
                INSERT INTO platform.outbound_sync_jobs (connection_id, source_app, entity_table, entity_id, operation, external_id, idempotency_key, payload_json, status)
                    VALUES ('00000000-0000-0000-0000-0000000000c1', 'orbit', 'orbit.case_requests', gen_random_uuid(), 'Create', 'O-1', 'k1', '{}', 'Succeeded');
                INSERT INTO shared.connector_records (connection_id, platform_type, dataset_key, external_id, payload_json, payload_sha256)
                    VALUES ('00000000-0000-0000-0000-0000000000c1', 'ServiceNow', 'cases', 'sys-o2', '{"correlation_id":{"value":"ORBIT|disk","display_value":"ORBIT|disk"}}', 'x');
                INSERT INTO shared.connection_datasets (connection_id, dataset_key, display_name, target_schema, target_table, selected_fields_json) VALUES ('00000000-0000-0000-0000-0000000000c1', 'cases', 'Cases', 'shared', 'cases', '["sys_id","opened_by"]');
                """);

            var script074 = await File.ReadAllTextAsync(Path.Combine(db, "074_case_raised_via.sql"));
            await Execute(connection, script074);
            await Execute(connection, script074);

            Assert.Equal("Vendor|SAMSync|SAMSync|ORBIT|ORBIT|ServiceNowTeam|ServiceNowCustomer|Unknown",
                await Scalar(connection, "SELECT string_agg(raised_via, '|' ORDER BY id) FROM shared.cases"));
            Assert.Equal("[\"sys_id\", \"opened_by\", \"contact_type\"]",
                await Scalar(connection, "SELECT selected_fields_json::text FROM shared.connection_datasets"));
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
