extern alias automation;
using System.Text.Json;
using automation::SamSync.Automation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #21: db/069's platform.record_orbit_servicenow_request, shared with SAMSync since db/070, (one request per problem until its case has closed, names turned
/// into ServiceNow ids only when there is exactly one match, never sendable) and who may touch the automatic raising settings.
/// Runs against the tables the db scripts make, where SAMSYNC_TEST_PG names a throwaway server (CI does); without it this passes
/// having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class OrbitServiceNowRequestScriptTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");
    private const string AlphaId = "a0000000000000000000000000000001", GroupId = "b0000000000000000000000000000001", PersonId = "c0000000000000000000000000000001",
        ContactId = "d0000000000000000000000000000001", CaseId = "e0000000000000000000000000000001";

    [Fact]
    public Task A_problem_gets_a_new_request_only_once_its_sent_case_has_closed() => WithDatabase(async db =>
    {
        const string Count = "SELECT count(*) FROM platform.outbound_sync_jobs";
        var first = await Raise(db, "Alpha Ltd", """{"short_description": "Broken"}""");

        // Unsent: the same one, with the latest words
        Assert.Equal(first, await Raise(db, "Alpha Ltd", """{"short_description": "Still broken"}"""));
        Assert.Equal("NotSent|Still broken", await Scalar(db, "SELECT status || '|' || (payload_json->>'short_description') FROM platform.outbound_sync_jobs"));
        // Another problem, or the same one at another customer, is its own request
        Assert.NotEqual(first, await Raise(db, "Alpha Ltd", "{}", "connector|Other"));
        Assert.NotEqual(first, await Raise(db, "Beta Ltd", "{}"));
        Assert.Equal("3", await Scalar(db, Count));

        // Being sent, or sent and its case not brought in yet: left alone
        foreach (var state in new[] { "status = 'Processing'", $"status = 'Succeeded', external_id = '{CaseId}'" })
        {
            await Execute(db, $"UPDATE platform.outbound_sync_jobs SET {state} WHERE id = '{first}'");
            Assert.Equal(first, await Raise(db, "Alpha Ltd", """{"short_description": "Changed"}"""));
        }
        // Its case is open
        await Execute(db, $"INSERT INTO shared.cases (case_number, servicenow_case_id) VALUES ('CS1', '{CaseId}')");
        Assert.Equal(first, await Raise(db, "Alpha Ltd", """{"short_description": "Changed"}"""));
        Assert.Equal("Still broken", await Scalar(db, $"SELECT payload_json->>'short_description' FROM platform.outbound_sync_jobs WHERE id = '{first}'"));
        Assert.Equal("3", await Scalar(db, Count));

        // Its case has closed and the problem is back: one new request, and only one
        await Execute(db, "UPDATE shared.cases SET is_active = false, state = 'Closed'");
        var second = await Raise(db, "Alpha Ltd", """{"short_description": "Back"}""");
        Assert.NotEqual(first, second);
        Assert.Equal(second, await Raise(db, "Alpha Ltd", """{"short_description": "Back again"}"""));
        Assert.Equal("4", await Scalar(db, Count));
        Assert.Equal("NotSent|Back again", await Scalar(db, $"SELECT status || '|' || (payload_json->>'short_description') FROM platform.outbound_sync_jobs WHERE id = '{second}'"));

        // And again after that one closes, found by its case number this time
        await Execute(db, $"UPDATE platform.outbound_sync_jobs SET status = 'Succeeded', external_id = 'CS2' WHERE id = '{second}'; INSERT INTO shared.cases (case_number, is_active) VALUES ('CS2', false)");
        Assert.NotEqual(second, await Raise(db, "Alpha Ltd", "{}"));
        Assert.Equal("5|3", await Scalar(db, "SELECT count(*) || '|' || count(*) FILTER (WHERE status = 'NotSent') FROM platform.outbound_sync_jobs"));
    });

    [Fact]
    public Task Names_become_ServiceNow_ids_only_when_exactly_one_matches() => WithDatabase(async db =>
    {
        const string Payload = "SELECT payload_json FROM platform.outbound_sync_jobs WHERE id = ";
        async Task<string> Field(string id, string name) => await Scalar(db, $"SELECT payload_json->>'{name}' FROM platform.outbound_sync_jobs WHERE id = '{id}'");

        // Small differences in capitals and spaces don't matter. The name is kept beside the id
        var id = await Raise(db, "Alpha Ltd", """{"assignment_group": "asset team: sam technical ", "assigned_to": "Pat Jones", "contact": "Chris Smith"}""");
        Assert.Equal((AlphaId, "Alpha Ltd"), (await Field(id, "account"), await Field(id, "account_name")));
        Assert.Equal((GroupId, "asset team: sam technical"), (await Field(id, "assignment_group"), await Field(id, "assignment_group_name")));
        Assert.Equal((PersonId, "Pat Jones"), (await Field(id, "assigned_to"), await Field(id, "assigned_to_name")));
        Assert.Equal((ContactId, "Chris Smith"), (await Field(id, "contact"), await Field(id, "contact_name")));
        Assert.Equal("", await Field(id, "not_matched"));
        Assert.Equal("true", await Scalar(db, $"SELECT bool_and(jsonb_typeof(value) = 'string')::text FROM jsonb_each(({Payload}'{id}'))"));

        // Two people with one name, somebody else's contact, and a group nobody has used: the names stay and are listed
        id = await Raise(db, "Alpha Ltd", """{"assignment_group": "SAM Technical", "assigned_to": "Lee Brown", "contact": "Robin Beta"}""");
        Assert.Equal(("SAM Technical", "Lee Brown", "Robin Beta"), (await Field(id, "assignment_group"), await Field(id, "assigned_to"), await Field(id, "contact")));
        Assert.Equal("assignment_group, assigned_to, contact", await Field(id, "not_matched"));

        // A person with no cases yet is found through their SAMSync sign-in
        id = await Raise(db, "Alpha Ltd", """{"assigned_to": "New Starter"}""");
        Assert.Equal("c0000000000000000000000000000009", await Field(id, "assigned_to"));
        // With no group picked, the one the cases are filtered to is used, and matched the same way
        Assert.Equal(GroupId, await Field(id, "assignment_group"));
        // No contact picked isn't something to match
        Assert.Equal("", await Field(id, "not_matched"));

        // An id is left as it is
        id = await Raise(db, "Alpha Ltd", $$"""{"assigned_to": "{{PersonId}}"}""");
        Assert.Equal((PersonId, ""), (await Field(id, "assigned_to"), await Field(id, "assigned_to_name")));

        // No ServiceNow account, and two customers with one name: no account is picked, and no contact either
        Assert.Equal("account", await Field(await Raise(db, "Beta Ltd", "{}"), "not_matched"));
        id = await Raise(db, "Twin Ltd", """{"contact": "Tim Twin"}""");
        Assert.Equal(("Twin Ltd", "Tim Twin", "account, contact"), (await Field(id, "account"), await Field(id, "contact"), await Field(id, "not_matched")));
    });

    [Fact]
    public Task ORBIT_can_ask_and_read_the_settings_but_not_change_them() => WithDatabase(async db =>
    {
        const string AsOrbit = "SET ROLE role_orbit_api; ";
        await Execute(db, "INSERT INTO platform.servicenow_auto_raise (connection_id) SELECT id FROM shared.platform_connections");
        Assert.Equal("false|true|{}|false|6|2|2|10", await Scalar(db, AsOrbit + """
            SELECT is_on || '|' || all_customers || '|' || account_ids::text || '|' || include_amber || '|' || cardinality(kinds) || '|' || readings_before_raising
                   || '|' || max_per_customer_per_day || '|' || max_per_day FROM platform.servicenow_auto_raise
            """));
        Assert.NotEqual("", await Scalar(db, AsOrbit + "SELECT platform.record_orbit_servicenow_request('Alpha Ltd', 'agents|older', '{}')"));
        foreach (var sql in new[] { "UPDATE platform.servicenow_auto_raise SET is_on = true, switched_on_at = now()", "DELETE FROM platform.servicenow_auto_raise", "UPDATE platform.outbound_sync_jobs SET status = 'Pending'" })
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => Execute(db, AsOrbit + sql))).SqlState);

        // The limits hold in the database too, and it can't be on without a date to count new problems from
        foreach (var wrong in new[] { "is_on = true", "max_per_day = 51", "max_per_customer_per_day = 0", "readings_before_raising = 0", "kinds = ARRAY['housekeeping']" })
            Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => Execute(db, "UPDATE platform.servicenow_auto_raise SET " + wrong))).SqlState);
    });

    // Issue #292: a rule's "Raise or update a ServiceNow case" goes on the same not sent list, and nothing is ever sent (#21)
    [Fact]
    public Task An_automation_rule_case_request_goes_on_the_not_sent_list_and_stays_unsent() => WithDatabase(async db =>
    {
        // The engine's own role may ask, as 'automation'
        var direct = await Scalar(db, "SET ROLE role_auto_engine; SELECT platform.record_servicenow_case_request('automation', 'Beta Ltd', 'rule|direct', '{}')");
        Assert.Equal("NotSent|platform.automation_rules", await Scalar(db, $"SELECT status || '|' || entity_table FROM platform.outbound_sync_jobs WHERE id = '{direct}'"));

        await using var ctx = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(db).Options);
        var alpha = await ctx.Accounts.SingleAsync(a => a.Name == "Alpha Ltd");
        var rule = new PlatformAutomationRule { Id = Guid.NewGuid(), Name = "P1 cases" };
        async Task<string> Run(string title)
        {
            using var action = JsonDocument.Parse($$"""{"type":"servicenow_case","title":"{{title}}","message":"Please look","priority":"P1"}""");
            return (await RuleActions.RunAsync(ctx, null!, rule, action.RootElement, new RuleSubject("Account", alpha.Id), dryRun: false, CancellationToken.None)).Summary;
        }

        Assert.Contains("Nothing was sent", await Run("Licences short"));
        // Firing again for the same record updates the unsent request rather than adding one
        await Run("Licences still short");
        var jobId = (await ctx.AuditLogs.Where(a => a.Action == "ServiceNowCaseRequested").Select(a => a.EntityId).Distinct().ToListAsync()).Single();
        var job = await ctx.OutboundSyncJobs.AsNoTracking().SingleAsync(j => j.Id == jobId && j.SourceApp == "automation" && j.EntityTable == "platform.automation_rules");
        Assert.Equal("NotSent", job.Status);
        Assert.Null(job.ExternalId);
        using var payload = JsonDocument.Parse(job.PayloadJson);
        Assert.Equal(("Licences still short", "1", AlphaId), (payload.RootElement.GetProperty("short_description").GetString(),
            payload.RootElement.GetProperty("priority").GetString(), payload.RootElement.GetProperty("account").GetString()));
        Assert.Equal(2, await ctx.AuditLogs.CountAsync(a => a.Action == "ServiceNowCaseRequested" && a.EntityId == job.Id && a.SourceApp == "automation"));
        Assert.Equal("0", await Scalar(db, "SELECT count(*) FROM platform.outbound_sync_jobs WHERE status <> 'NotSent'"));
    });

    private static Task<string> Raise(string db, string customer, string fields, string issue = "connector|CRM")
        => Scalar(db, $"SELECT platform.record_orbit_servicenow_request('{customer}', '{issue}', '{fields}')");

    private static async Task WithDatabase(Func<string, Task> test)
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            // The same scripts, in the same order, as db/apply-db.ps1 runs on a live database. 070 twice: it is safe to run again, and
            // leaves ORBIT's function handing over to the one it shares with SAMSync (issue #434), so these check that one
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            var scripts = Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
                .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f)))
                .Order(StringComparer.Ordinal).ToList();
            scripts.Add(scripts.Single(f => Path.GetFileName(f) == "070_servicenow_case_requests_shared.sql"));
            // and 080 after it, which adds automation rules to the shared function (issue #292)
            scripts.Add(scripts.Single(f => Path.GetFileName(f) == "080_rule_servicenow_case_requests.sql"));
            foreach (var script in scripts) await Execute(connection, await File.ReadAllTextAsync(script));

            await Execute(connection, $$$"""
                INSERT INTO shared.accounts (name, servicenow_account_id) VALUES ('Alpha Ltd', '{{{AlphaId}}}'), ('Beta Ltd', NULL),
                    ('Twin Ltd', 'a0000000000000000000000000000002'), ('Twin Ltd', 'a0000000000000000000000000000003');
                INSERT INTO shared.contacts (account_id, full_name, servicenow_contact_id)
                    SELECT a.id, c.full_name, c.sn FROM (VALUES ('Alpha Ltd', 'Chris Smith', '{{{ContactId}}}'), ('Beta Ltd', 'Chris Smith', 'd0000000000000000000000000000002'),
                        ('Beta Ltd', 'Robin Beta', 'd0000000000000000000000000000003')) c(customer, full_name, sn) JOIN shared.accounts a ON a.name = c.customer;
                INSERT INTO shared.users (full_name, email, servicenow_user_id) VALUES ('New Starter', 'new@example.test', 'c0000000000000000000000000000009');
                INSERT INTO shared.platform_connections (platform_type, connection_name, auth_mode) VALUES ('ServiceNow', 'ServiceNow', 'None');
                INSERT INTO shared.connection_datasets (connection_id, dataset_key, display_name, target_schema, target_table, filter_config_json)
                    SELECT id, 'cases', 'Cases', 'shared', 'cases', '{"query": "active=true^assignment_group.name=Asset Team: SAM Technical"}' FROM shared.platform_connections;
                INSERT INTO shared.connector_records (connection_id, platform_type, dataset_key, external_id, payload_sha256, payload_json)
                    SELECT c.id, 'ServiceNow', 'cases', p.n::text, '', jsonb_build_object(
                        'assignment_group', jsonb_build_object('value', '{{{GroupId}}}', 'display_value', 'Asset Team: SAM Technical'),
                        'assigned_to', jsonb_build_object('value', p.id, 'display_value', p.name))
                    FROM shared.platform_connections c CROSS JOIN (VALUES (1, '{{{PersonId}}}', 'Pat Jones'), (2, '{{{PersonId}}}', 'Pat Jones'),
                        (3, 'c0000000000000000000000000000002', 'Lee Brown'), (4, 'c0000000000000000000000000000003', 'Lee Brown'), (5, '', '')) p(n, id, name);
                """);
            await test(connection);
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
        return value is DBNull or null ? "" : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!;
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
