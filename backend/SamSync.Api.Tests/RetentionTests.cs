extern alias automation;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSyncOrbit.SharedData;
using Xunit;
using RetentionJob = automation::SamSync.Automation.RetentionJob;

namespace SamSync.Api.Tests;

/// <summary>Issue #580: only Admins (people, never API clients) export or anonymise people's data or set a legal hold.</summary>
public sealed class PersonalDataPermissionTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Only_an_admin_person_may_export_anonymise_or_hold()
    {
        async Task<bool> Can(params Claim[] claims) => (await factory.Services.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(new(new ClaimsIdentity(claims, "test")), AuthorizationPolicies.PersonalDataManage)).Succeeded;
        foreach (var role in Roles.All) Assert.Equal(role == Roles.Admin, await Can(new Claim(ClaimTypes.Role, role)));
        Assert.False(await Can(new Claim(ClaimTypes.Role, Roles.Admin), new Claim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient),
            new Claim(ApiClientAuthService.ScopeClaim, "accounts:write")));

        var methods = typeof(PersonalDataController).GetMethods().Where(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), true).Length > 0).ToList();
        Assert.Equal(5, methods.Count);
        Assert.All(methods, m => Assert.Empty(m.GetCustomAttributes(typeof(AllowAnonymousAttribute), true)));
        Assert.Equal(AuthorizationPolicies.PersonalDataManage, ((AuthorizeAttribute)typeof(PersonalDataController).GetCustomAttributes(typeof(AuthorizeAttribute), false).Single()).Policy);
    }
}

/// <summary>A database built by the db scripts, copied for each test (fast) and dropped at the end.</summary>
public sealed class ScriptedDatabase : IAsyncLifetime
{
    private readonly string _template = $"retention_tmpl_{Guid.NewGuid():N}";
    private readonly List<string> _made = [];
    private string Server => TestEnvironment.Postgres;
    private string On(string name) => new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;

    public async Task InitializeAsync()
    {
        await Sql.Exec(Server, $"CREATE DATABASE {_template}");
        var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
        foreach (var script in Directory.GetFiles(Path.Combine(Sql.Root(), "db"), "*.sql")
                     .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f))).Order(StringComparer.Ordinal))
            await Sql.Exec(On(_template), await File.ReadAllTextAsync(script));
    }

    public async Task<string> NewAsync()
    {
        var name = $"retention_test_{Guid.NewGuid():N}";
        await Sql.Exec(Server, $"CREATE DATABASE {name} TEMPLATE {_template}");
        _made.Add(name);
        return On(name);
    }

    public async Task DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        foreach (var name in _made.Append(_template)) await Sql.Exec(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
    }
}

internal static class Sql
{
    public static async Task Exec(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<object?> Scalar(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        var v = await cmd.ExecuteScalarAsync();
        return v is DBNull ? null : v;
    }

    public static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}

/// <summary>
/// Issue #580: the retention schedule and the anonymisers on real PostgreSQL (db/140 and every script before it). Where
/// SAMSYNC_TEST_PG isn't set the tests fail and say how to start a server.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class RetentionTests(ScriptedDatabase databases) : IClassFixture<ScriptedDatabase>
{
    private static readonly Guid Account = Guid.NewGuid(), Held = Guid.NewGuid(), Left = Guid.NewGuid(), Other = Guid.NewGuid();
    private static readonly Guid OldContact = Guid.NewGuid(), ActiveContact = Guid.NewGuid(), HeldContact = Guid.NewGuid(), LeftContact = Guid.NewGuid(), Twin = Guid.NewGuid();
    private static readonly Guid Answer = Guid.NewGuid(), Activity = Guid.NewGuid(), Meeting = Guid.NewGuid(), Case = Guid.NewGuid(), OpenCase = Guid.NewGuid();
    private static readonly Guid Staff = Guid.NewGuid(), Admin = Guid.NewGuid(), Request = Guid.NewGuid(), Entry = Guid.NewGuid();
    private static readonly Guid OldAudit = Guid.NewGuid(), AncientAudit = Guid.NewGuid(), Batch = Guid.NewGuid(), Link = Guid.NewGuid(), Connection = Guid.NewGuid();
    private const string Email = "pat.person@customer.example";

    private static SamSyncDbContext Open(string c) => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(c).Options);

    private static async Task SeedAsync(string c) => await Sql.Exec(c, $$"""
        INSERT INTO shared.accounts (id, name) VALUES ('{{Account}}', 'Contoso'), ('{{Other}}', 'Fabrikam');
        INSERT INTO shared.accounts (id, name, legal_hold) VALUES ('{{Held}}', 'Held Co', true);
        INSERT INTO shared.accounts (id, name, retired_at) VALUES ('{{Left}}', 'Gone Co', now() - interval '7 years');
        INSERT INTO shared.users (id, full_name, email, app_role, is_active) VALUES ('{{Admin}}', 'Ada Admin', 'admin@example.test', 'Admin', true);
        INSERT INTO shared.users (id, full_name, email, app_role, is_active, archived_at, updated_at, entra_oid)
            VALUES ('{{Staff}}', 'Sam Staff', 'sam.staff@example.test', 'Consultant', false, now() - interval '2 years', now() - interval '2 years', gen_random_uuid());
        INSERT INTO shared.local_credentials (user_id, password_hash) VALUES ('{{Staff}}', 'hash');
        INSERT INTO shared.user_preferences (user_id) VALUES ('{{Staff}}');
        INSERT INTO shared.password_links (user_id, token_hash, purpose, expires_at) VALUES ('{{Staff}}', 'a', 'reset', now() + interval '1 day');
        INSERT INTO shared.password_links (id, user_id, token_hash, purpose, expires_at) VALUES ('{{Link}}', '{{Admin}}', 'b', 'invite', now() - interval '40 days');
        INSERT INTO shared.access_requests (id, full_name, email, status, reviewed_at) VALUES ('{{Request}}', 'Ann Asker', 'ann@example.test', 'Declined', now() - interval '100 days');
        INSERT INTO shared.access_requests (full_name, email) VALUES ('Still Waiting', 'wait@example.test');

        INSERT INTO shared.contacts (id, account_id, full_name, email, job_role, archived_at)
            VALUES ('{{OldContact}}', '{{Account}}', 'Pat Person', '{{Email}}', 'CIO', now() - interval '3 years');
        INSERT INTO shared.contacts (id, account_id, full_name, email) VALUES ('{{ActiveContact}}', '{{Account}}', 'Alex Active', 'alex@customer.example');
        INSERT INTO shared.contacts (id, account_id, full_name, email) VALUES ('{{Twin}}', '{{Other}}', 'Pat at Fabrikam', '{{Email}}');
        INSERT INTO shared.contacts (id, account_id, full_name, email, archived_at) VALUES ('{{HeldContact}}', '{{Held}}', 'Hal Held', 'hal@held.example', now() - interval '3 years');
        INSERT INTO shared.contacts (id, account_id, full_name, email) VALUES ('{{LeftContact}}', '{{Left}}', 'Lee Left', 'lee@gone.example');
        INSERT INTO shared.contact_suppressions (email, contact_id, source, channel, note) VALUES ('{{Email}}', '{{OldContact}}', 'Staff', 'Phone', 'Pat rang');
        INSERT INTO shared.platform_connections (id, platform_type, connection_name, auth_mode) VALUES ('{{Connection}}', 'ServiceNow', 'SN', 'Basic');
        INSERT INTO shared.connector_records (connection_id, platform_type, dataset_key, external_id, payload_sha256, payload_json, canonical_entity_table, canonical_entity_id)
            VALUES ('{{Connection}}', 'ServiceNow', 'contacts', 'sn1', 'abc', '{"name":"Pat Person"}', 'shared.contacts', '{{OldContact}}');

        INSERT INTO shared.contact_survey_responses (id, contact_id, survey_type, score, comment, responded_on)
            VALUES ('{{Answer}}', '{{ActiveContact}}', 'NPS', 9, 'Alex says hi', current_date - 1200),
                   (gen_random_uuid(), '{{ActiveContact}}', 'NPS', 10, 'recent', current_date - 10);

        INSERT INTO samsync.account_activities (id, account_id, activity_type, activity_date, attendees, summary, outcome, follow_up_owner)
            VALUES ('{{Activity}}', '{{Account}}', 'Meeting', current_date - 2300, 'Pat Person, Alex Active', 'Talked to Pat', 'Renewed', 'Sam Staff'),
                   (gen_random_uuid(), '{{Account}}', 'Call', current_date - 5, 'Pat Person', 'Recent call', 'Ok', NULL);
        INSERT INTO samsync.activity_contacts (activity_id, contact_id) VALUES ('{{Activity}}', '{{ActiveContact}}');
        INSERT INTO samsync.calendar_events (id, account_id, title, event_type, scheduled_date, attendees, notes, join_url)
            VALUES ('{{Meeting}}', '{{Account}}', 'QBR', 'QBR', current_date - 2300, 'alex@customer.example', 'Bring Alex', 'https://meet.example/x');

        INSERT INTO shared.cases (id, account_id, contact_id, case_source, state, is_active, priority, category, short_description, description, close_notes, closed_at, opened_at)
            VALUES ('{{Case}}', '{{Account}}', '{{ActiveContact}}', 'Internal', 'Closed', false, '2', 'Licensing', 'Alex cannot log in', 'Call Alex on 0123', 'Fixed for Alex', now() - interval '7 years', now() - interval '7 years 1 day'),
                   ('{{OpenCase}}', '{{Account}}', '{{ActiveContact}}', 'Internal', 'Open', true, '3', 'Other', 'Open one', 'Still open', NULL, NULL, now());
        INSERT INTO shared.case_summaries (case_id, status) VALUES ('{{Case}}', 'Ready');
        INSERT INTO samsync.case_vectors (case_id, model, text_hash, vector) VALUES ('{{Case}}', 'm', 'h', '{1,0}');
        INSERT INTO shared.timeline_notes (entity_type, entity_id, body, attachments_json)
            VALUES ('Case', '{{Case}}', 'Spoke to Alex', '[{"fileName":"alex.png","dataUrl":"data:x"}]');

        INSERT INTO orbit.account_metrics_daily (account_id, metric_date, source_platform)
            SELECT '{{Account}}', d::date, 'SnowAtlas' FROM generate_series(date_trunc('month', current_date - 600), date_trunc('month', current_date - 600) + interval '9 days', interval '1 day') d;
        INSERT INTO orbit.account_metrics_daily (account_id, metric_date, source_platform) VALUES ('{{Account}}', current_date - 1, 'SnowAtlas');
        INSERT INTO samsync.time_entries (id, account_id, user_id, entry_date, hours, note) VALUES ('{{Entry}}', '{{Account}}', '{{Staff}}', current_date - 2300, 3.5, 'Helped Alex');

        INSERT INTO shared.audit_log (id, source_app, action, entity_schema, entity_table, entity_id, diff_json, occurred_at)
            VALUES ('{{OldAudit}}', 'samsync', 'ContactUpdated', 'shared', 'contacts', '{{ActiveContact}}', '{"email":"alex@customer.example"}', now() - interval '3 years'),
                   ('{{AncientAudit}}', 'samsync', 'ContactUpdated', 'shared', 'contacts', '{{ActiveContact}}', '{ }', now() - interval '8 years');
        INSERT INTO shared.audit_log (source_app, action, entity_schema, entity_table, diff_json, occurred_at)
            VALUES ('samsync', 'MailingListExported', 'shared', 'contacts', '{"actorEmail":"a@b.example","data":{"contactIds":["{{OldContact}}"],"filter":{"search":"pat"} } }', now() - interval '3 years');
        INSERT INTO platform.bulk_import_batches (id, record_type, file_name, changes_json, applied_at) VALUES ('{{Batch}}', 'contacts', 'people.csv', '[{"name":"Pat"}]', now() - interval '40 days');
        """);

    private static Dictionary<string, RetentionRule> AllOn() => Retention.DataSets.ToDictionary(d => d.Key, d => new RetentionRule(true, d.DefaultDays));

    private static async Task SaveRulesAsync(string c, Dictionary<string, RetentionRule> rules)
    {
        await using var db = Open(c);
        db.AppSettings.Add(new() { Key = Retention.SettingsKey, Value = JsonSerializer.Serialize(rules, JsonSerializerOptions.Web) });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Every_switch_starts_off_with_the_agreed_periods_and_the_job_then_changes_nothing()
    {
        var defaults = Retention.ParseSettings(null);
        Assert.All(defaults.Values, r => Assert.False(r.Enabled));
        Assert.Equal(new Dictionary<string, int>
        {
            ["contacts_inactive"] = 730, ["contacts_left"] = 2190, ["survey_answers"] = 1095, ["activities"] = 2190, ["meetings"] = 2190, ["cases"] = 2190,
            ["readings"] = 395, ["staff"] = 365, ["access_requests"] = 90, ["time_entry_notes"] = 2190, ["audit_details"] = 730, ["audit_delete"] = 2555,
            ["import_batches"] = 30, ["password_links"] = 30,
        }, defaults.ToDictionary(r => r.Key, r => r.Value.Days));
        Assert.All(Retention.ParseSettings("{\"staff\":{\"enabled\":true,\"days\":1}}").Values, r => Assert.False(r.Enabled));   // out of range: back to off

        var c = await databases.NewAsync();
        await SeedAsync(c);
        await using var db = Open(c);
        var (summary, _) = await RetentionJob.RunAsync(db, null, DateTimeOffset.UtcNow, default);
        Assert.Contains("\"switchedOn\":0", JsonSerializer.Serialize(summary, JsonSerializerOptions.Web));
        Assert.Equal("Pat Person", await Sql.Scalar(c, $"SELECT full_name FROM shared.contacts WHERE id = '{OldContact}'"));
        Assert.Equal(1L, await Sql.Scalar(c, "SELECT count(*) FROM shared.audit_log WHERE action = 'RetentionRun'"));
        Assert.Equal("succeeded", await Sql.Scalar(c, $"SELECT last_status FROM platform.scheduled_job_state WHERE job_key = '{Retention.JobKey}'"));
    }

    [Fact]
    public async Task The_preview_counts_every_data_set_and_changes_nothing()
    {
        var c = await databases.NewAsync();
        await SeedAsync(c);
        var before = await Sql.Scalar(c, "SELECT md5(string_agg(t::text, '|' ORDER BY t::text)) FROM (SELECT row_to_json(x)::text t FROM shared.contacts x UNION ALL SELECT row_to_json(a)::text FROM shared.audit_log a UNION ALL SELECT row_to_json(m)::text FROM orbit.account_metrics_daily m) q");
        await using var db = Open(c);
        var counts = await Retention.RunAsync(db, Retention.ParseSettings(null), dryRun: true, DateTimeOffset.UtcNow, default);   // all off: still counted
        Assert.Equal(new Dictionary<string, int>
        {
            ["contacts_inactive"] = 1, ["contacts_left"] = 1, ["survey_answers"] = 1, ["activities"] = 1, ["meetings"] = 1, ["cases"] = 1,
            ["readings"] = 9, ["staff"] = 1, ["access_requests"] = 1, ["time_entry_notes"] = 1, ["audit_details"] = 2, ["audit_delete"] = 1,
            ["import_batches"] = 1, ["password_links"] = 1,
        }, counts);
        Assert.Equal(before, await Sql.Scalar(c, "SELECT md5(string_agg(t::text, '|' ORDER BY t::text)) FROM (SELECT row_to_json(x)::text t FROM shared.contacts x UNION ALL SELECT row_to_json(a)::text FROM shared.audit_log a UNION ALL SELECT row_to_json(m)::text FROM orbit.account_metrics_daily m) q"));
    }

    [Fact]
    public async Task Each_data_set_loses_what_identifies_people_keeps_its_stats_and_a_second_run_changes_nothing()
    {
        var c = await databases.NewAsync();
        await SeedAsync(c);
        await SaveRulesAsync(c, AllOn());
        await using (var db = Open(c)) await RetentionJob.RunAsync(db, null, DateTimeOffset.UtcNow, default);
        async Task<object?> Q(string sql) => await Sql.Scalar(c, sql);

        // Contacts: the row and its account stay, named "Removed contact"; the opt-out is a hash that still blocks the address
        Assert.Equal($"Removed contact|{Account}|true", await Q($"SELECT concat_ws('|', full_name, email, job_role, snow_portal_username, account_id::text, (anonymised_at IS NOT NULL AND archived_at IS NOT NULL)::text) FROM shared.contacts WHERE id = '{OldContact}'"));
        Assert.Equal(Retention.HashEmail(Email), await Q("SELECT string_agg(email, ',') FROM shared.contact_suppressions"));
        Assert.Null(await Q("SELECT note FROM shared.contact_suppressions"));
        Assert.Equal("{}", await Q($"SELECT payload_json::text FROM shared.connector_records WHERE canonical_entity_id = '{OldContact}'"));
        Assert.Equal("Removed contact", await Q($"SELECT full_name FROM shared.contacts WHERE id = '{LeftContact}'"));   // customer left 7 years ago
        Assert.Equal("Hal Held", await Q($"SELECT full_name FROM shared.contacts WHERE id = '{HeldContact}'"));          // legal hold
        Assert.Equal("Alex Active", await Q($"SELECT full_name FROM shared.contacts WHERE id = '{ActiveContact}'"));
        // Pat's twin address on another account is still blocked from mailing lists through the hash
        await using var lists = Open(c);
        var (_, excluded) = await MailingListController.BuildAsync(lists, new MailingListController.ListFilter("Fabrikam"), default);
        Assert.Equal(MailingListController.Unsubscribed, Assert.Single(excluded).Reason);

        // Survey answer: score, type, day and account stay; comment and contact go. The ORBIT summary still counts the recent one
        Assert.Equal($"9|NPS|{Account}", await Q($"SELECT concat_ws('|', score, survey_type, account_id, contact_id, comment) FROM shared.contact_survey_responses WHERE id = '{Answer}'"));
        Assert.Equal("recent", await Q($"SELECT comment FROM shared.contact_survey_responses WHERE id <> '{Answer}'"));

        // Activity: type, date, account and outcome stay; attendees, links, follow-up owner and summary go. The recent one is untouched
        Assert.Equal($"Meeting|Renewed||{Retention.Removed}", await Q($"SELECT concat_ws('|', activity_type, outcome, attendees, summary, follow_up_owner) FROM samsync.account_activities WHERE id = '{Activity}'"));
        Assert.Equal(0L, await Q("SELECT count(*) FROM samsync.activity_contacts"));
        Assert.Equal("Recent call", await Q($"SELECT summary FROM samsync.account_activities WHERE id <> '{Activity}'"));
        Assert.Equal("QBR|QBR|||", await Q($"SELECT concat_ws('|', title, event_type, attendees, notes, coalesce(join_url, '')) FROM samsync.calendar_events WHERE id = '{Meeting}'"));

        // Case: number, priority, category, status and account stay; free text, comment, attachment, summary and contact go
        Assert.Equal($"2|Licensing|Closed|{Account}|{Retention.Removed}|{Retention.Removed}|{Retention.Removed}",
            await Q($"SELECT concat_ws('|', priority, category, state, account_id, contact_id, short_description, description, close_notes) FROM shared.cases WHERE id = '{Case}'"));
        Assert.Equal(0L, await Q("SELECT count(*) FROM shared.case_summaries"));
        Assert.Equal(0L, await Q("SELECT count(*) FROM samsync.case_vectors"));
        Assert.Equal($"{Retention.Removed}|[]", await Q("SELECT body || '|' || attachments_json::text FROM shared.timeline_notes"));
        Assert.Equal("Still open", await Q($"SELECT description FROM shared.cases WHERE id = '{OpenCase}'"));

        // Readings: the old month thinned to its last day; yesterday's kept
        Assert.Equal(2L, await Q("SELECT count(*) FROM orbit.account_metrics_daily"));

        // Staff: id stays as "Former staff member"; sign-in, links, preferences and sessions go. The active Admin is untouched
        Assert.Equal($"Former staff member|former-staff-{Staff}@removed.invalid|1", await Q($"SELECT concat_ws('|', full_name, email, entra_oid, session_version) FROM shared.users WHERE id = '{Staff}'"));
        Assert.Equal(0L, await Q($"SELECT (SELECT count(*) FROM shared.local_credentials) + (SELECT count(*) FROM shared.user_preferences) + (SELECT count(*) FROM shared.password_links WHERE user_id = '{Staff}')"));
        Assert.Equal("Ada Admin", await Q($"SELECT full_name FROM shared.users WHERE id = '{Admin}'"));

        // Deleted: the decided access request (not the pending one), the import undo data, the expired link, the 8-year-old audit row
        Assert.Equal("Still Waiting", await Q("SELECT string_agg(full_name, ',') FROM shared.access_requests"));
        Assert.Equal(0L, await Q($"SELECT (SELECT count(*) FROM platform.bulk_import_batches) + (SELECT count(*) FROM shared.password_links WHERE id = '{Link}') + (SELECT count(*) FROM shared.audit_log WHERE id = '{AncientAudit}')"));

        // Time entry: hours kept, note cleared. Audit: who/what/when/which kept, details stripped; the mailing list keeps only its contact ids
        Assert.Equal(true, await Q($"SELECT hours = 3.5 AND note IS NULL FROM samsync.time_entries WHERE id = '{Entry}'"));
        Assert.Equal($"ContactUpdated|{ActiveContact}|{{}}", await Q($"SELECT concat_ws('|', action, entity_id, diff_json::text) FROM shared.audit_log WHERE id = '{OldAudit}'"));
        Assert.Equal($"{{\"data\": {{\"contactIds\": [\"{OldContact}\"]}}}}", await Q("SELECT diff_json::text FROM shared.audit_log WHERE action = 'MailingListExported'"));

        // The run's own audit row holds counts only, never a name or address
        var audit = (string)(await Q("SELECT diff_json::text FROM shared.audit_log WHERE action = 'RetentionRun'"))!;
        Assert.Contains("\"contacts_inactive\": 1", audit);
        foreach (var personal in new[] { "Pat", "Alex", "@" }) Assert.DoesNotContain(personal, audit);

        // Idempotent: nothing left to change
        await using var again = Open(c);
        Assert.All(await Retention.RunAsync(again, AllOn(), dryRun: true, DateTimeOffset.UtcNow, default), kv => Assert.True(kv.Value == 0, $"{kv.Key}: {kv.Value}"));
    }

    private static PersonalDataController Api(SamSyncDbContext db) => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, "admin@example.test"), new Claim(ClaimTypes.Role, Roles.Admin)], "test")) },
        },
    };

    private static int Status(IActionResult r) => r is ObjectResult o ? o.StatusCode ?? 200 : r is FileContentResult ? 200 : 0;

    [Fact]
    public async Task An_admin_exports_and_anonymises_a_contact_or_a_whole_account_but_never_under_legal_hold()
    {
        var c = await databases.NewAsync();
        await SeedAsync(c);
        await using var db = Open(c);
        var api = Api(db);

        // A reason is required; export holds what we know; the audit row holds the reason, not the person
        Assert.Equal(400, Status(await api.ExportContact(ActiveContact, new(" "), default)));
        var file = Assert.IsType<FileContentResult>(await api.ExportContact(ActiveContact, new("Subject access request"), default));
        var export = JsonDocument.Parse(file.FileContents).RootElement;
        Assert.Equal("Alex Active", export.GetProperty("contact").GetProperty("full_name").GetString());
        Assert.Equal(2, export.GetProperty("surveyAnswers").GetArrayLength());
        Assert.Equal(404, Status(await api.ExportContact(Guid.NewGuid(), new("x"), default)));

        // Legal hold blocks the manual actions too
        Assert.Equal(409, Status(await api.AnonymiseContact(HeldContact, new("Asked"), default)));
        Assert.Equal(409, Status(await api.AnonymiseAccount(Held, new("Left"), default)));

        Assert.Equal(200, Status(await api.AnonymiseContact(ActiveContact, new("They asked to be forgotten"), default)));
        Assert.Equal(200, Status(await api.AnonymiseContact(ActiveContact, new("Again"), default)));   // idempotent
        Assert.Equal("Removed contact", await Sql.Scalar(c, $"SELECT full_name FROM shared.contacts WHERE id = '{ActiveContact}'"));
        Assert.Equal("Pat Person, Removed contact", await Sql.Scalar(c, $"SELECT attendees FROM samsync.account_activities WHERE id = '{Activity}'"));
        Assert.Equal("Removed contact", await Sql.Scalar(c, $"SELECT attendees FROM samsync.calendar_events WHERE id = '{Meeting}'"));
        Assert.Equal(0L, await Sql.Scalar(c, $"SELECT count(*) FROM shared.contact_survey_responses WHERE contact_id IS NOT NULL OR comment IS NOT NULL"));
        // Their answers still count in ORBIT's survey summary, under the account
        Assert.Equal(1, await Sql.Scalar(c, $"SELECT nps_responses FROM shared.account_survey_summary WHERE account_id = '{Account}'"));

        // The whole account: people data goes, the account and its numbers stay
        var counts = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await api.AnonymiseAccount(Account, new("Customer left and asked for deletion"), default)).Value, JsonSerializerOptions.Web);
        Assert.Equal(1, counts.GetProperty("counts").GetProperty("contacts").GetInt32());   // Pat; Alex was done already
        Assert.Equal(2, counts.GetProperty("counts").GetProperty("cases").GetInt32());
        Assert.Equal(0L, await Sql.Scalar(c, $"SELECT count(*) FROM shared.contacts WHERE account_id = '{Account}' AND anonymised_at IS NULL"));
        Assert.Equal(2L, await Sql.Scalar(c, $"SELECT count(*) FROM shared.cases WHERE account_id = '{Account}' AND description = '{Retention.Removed}'"));
        Assert.Equal(11L, await Sql.Scalar(c, $"SELECT count(*) FROM orbit.account_metrics_daily WHERE account_id = '{Account}'"));

        // Taking the hold off (with a reason) lets the action run
        Assert.Equal(400, Status(await api.SetLegalHold(Held, new(false, ""), default)));
        Assert.Equal(200, Status(await api.SetLegalHold(Held, new(false, "Case settled"), default)));
        Assert.Equal(200, Status(await api.AnonymiseContact(HeldContact, new("Asked"), default)));

        var audits = (string)(await Sql.Scalar(c, "SELECT string_agg(action || ' ' || diff_json::text, E'\\n') FROM shared.audit_log WHERE action IN ('PersonalDataExported','ContactAnonymised','AccountPeopleDataAnonymised','LegalHoldChanged')"))!;
        Assert.Contains("They asked to be forgotten", audits);
        foreach (var personal in new[] { "Alex", "Pat", "customer.example" }) Assert.DoesNotContain(personal, audits);
    }

    [Fact]
    public async Task Each_app_login_can_run_its_part()
    {
        var c = await databases.NewAsync();
        await SeedAsync(c);
        string As(string login) => new NpgsqlConnectionStringBuilder(c) { Options = $"-c role={login}" }.ConnectionString;

        await using (var db = Open(As("app_samsync_api")))
        {
            Assert.NotNull(await Retention.ExportContactAsync(db, ActiveContact, default));
            await Retention.AnonymiseContactsAsync(db, [ActiveContact], default);
            await Retention.AnonymiseAccountAsync(db, Account, default);
        }
        await using (var db = Open(As("app_admin_api")))
        {
            await Retention.RunAsync(db, AllOn(), dryRun: true, DateTimeOffset.UtcNow, default);
            Assert.NotNull(await Retention.ExportUserAsync(db, Staff, default));
            await Retention.AnonymiseUsersAsync(db, [Staff], default);
        }
        await SaveRulesAsync(c, AllOn());
        await using (var db = Open(As("app_auto_engine")))
            await RetentionJob.RunAsync(db, null, DateTimeOffset.UtcNow, default);
        Assert.Equal("succeeded", await Sql.Scalar(c, $"SELECT last_status FROM platform.scheduled_job_state WHERE job_key = '{Retention.JobKey}'"));
    }
}
