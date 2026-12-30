extern alias automation;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Documents;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Messaging;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #37: each app signs in as its own login (db/087), a member of its group role, and no longer as the admin, which ignored
/// grants. Each app's list below is what its code reads and writes, checked against the db scripts on a live and a demo database,
/// and the riskiest paths run as the login itself. A grant an app needs and lacks shows up here, not in production.
/// Runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it the test fails and says how to start one.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class AppLoginGrantsTests
{
    private static string Server => TestEnvironment.Postgres;

    private static readonly Dictionary<string, string> Groups = new()
    {
        ["app_samsync_api"] = "role_samsync_api", ["app_orbit_api"] = "role_orbit_api", ["app_admin_api"] = "role_admin_api",
        ["app_notify_engine"] = "role_notify_engine", ["app_auto_engine"] = "role_auto_engine",
    };

    // Letters are SELECT, INSERT, UPDATE, DELETE on the table, EXECUTE on a function; U(a,b) is UPDATE on those columns only.
    private static readonly (string Object, string Needs)[] AutoEngine =
    [
        ("shared.accounts", "SIU"), ("shared.account_identifiers", "SIU"), ("shared.contacts", "SIU"), ("shared.cases", "SIU"),
        ("shared.timeline_notes", "SI U(body,attachments_json,updated_at)"), ("shared.audit_log", "SID U(diff_json)"), ("shared.products", "SIU"), ("shared.account_products", "SIU"),
        ("shared.account_renewals", "SIU"), ("shared.renewal_products", "SI U(license_count)"), ("shared.case_summaries", "SIUD"),
        ("shared.connector_records", "SIU"), ("shared.connection_datasets", "SIU"), ("shared.platform_connections", "SIU"),
        ("shared.vendor_release_notes", "SIU"), ("shared.users", "S U(full_name,email,entra_oid,servicenow_user_id,signature_blob_uri,specialties,is_active,can_be_assigned,session_version,archived_at,anonymised_at,updated_at)"), ("shared.user_preferences", "SD"), ("shared.app_settings", "S"),
        ("platform.automation_rules", "SIUD"), ("platform.automation_job_runs", "SIUD"), ("platform.sync_watermarks", "SIUD"),
        ("platform.app_events", "SIUD"), ("platform.outbox_events", "SIUD"), ("platform.outbound_sync_jobs", "SIUD"),
        ("platform.notifications", "SIUD"), ("platform.connection_secrets", "SIU"), ("platform.connector_test_logs", "SI"),
        ("platform.automation_inbound_secrets", "SIU"), ("platform.generated_files", "SIUD"), ("platform.connector_rate_windows", "SIU"),
        ("samsync.account_profiles", "SIU"), ("samsync.account_platforms", "S"), ("samsync.hot_customer_periods", "SI"), ("samsync.consultancy_tasks", "SI"),
        ("samsync.consultancy_projects", "S U(time_alerted,consultant_alerted_user_id,cjt_alerted_user_id)"), ("samsync.documents", "S"), ("samsync.lookup_catalog", "S"),
        ("samsync.master_servers", "SIU"), ("samsync.server_accounts", "SID"), ("samsync.account_activities", "SI U(attendees,summary,follow_up_owner,updated_at)"),
        ("samsync.problems", "S"), ("samsync.problem_cases", "S"), ("samsync.problem_suggestions", "SIUD"), ("samsync.case_vectors", "SIUD"),
        ("samsync.account_plans", "S U(qbr_reminded_due,qbr_pack_sent_due)"), ("samsync.account_plan_items", "S U(reminded_due)"), ("shared.document_snapshots", "S"),
        ("samsync.account_playbooks", "SI U(closed_at)"), ("samsync.contract_hours", "S U(alerted_period)"), ("samsync.time_entries", "S U(note,updated_at)"),
        ("samsync.vendor_audits", "S"), ("samsync.vendor_audit_milestones", "S U(reminded_for)"),
        ("orbit.platform_checks", "SIU"), ("orbit.signals", "SIU"), ("orbit.account_metrics_daily", "SIUD"),
        ("platform.record_servicenow_case_request", "X"), ("shared.licence_positions", "SIU"), ("shared.usage_anomalies", "SIU"),
        // Issue #580: the nightly retention job (db/140)
        ("shared.contact_survey_responses", "S U(account_id,contact_id,comment,updated_at)"), ("samsync.activity_contacts", "SD"),
        ("samsync.calendar_events", "S U(attendees,notes,join_url,updated_at)"), ("shared.contact_suppressions", "SID"),
        ("shared.local_credentials", "SD"), ("shared.password_links", "SD"), ("shared.impersonation_handoffs", "SD"), ("shared.access_requests", "SD"),
        ("platform.bulk_import_batches", "SD"), ("platform.scheduled_job_state", "SIU"),
    ];

    private static readonly Dictionary<string, (string Object, string Needs)[]> Needs = new()
    {
        ["app_samsync_api"] =
        [
            ("shared.users", "SIUD"), ("shared.local_credentials", "SIUD"), ("shared.access_requests", "SIU"), ("shared.accounts", "SIUD"),
            ("shared.account_managers", "S"), ("samsync.itxm_specialists", "S"),
            ("shared.contacts", "SIUD"), ("shared.cases", "SIUD"), ("shared.timeline_notes", "SIU"), ("shared.audit_log", "SI U(diff_json)"),
            ("shared.products", "SIUD"), ("shared.account_products", "SIU"), ("shared.account_renewals", "SIU"),
            ("shared.renewal_products", "SIUD"), ("shared.case_summaries", "SIUD"), ("shared.vendor_case_links", "SID"), ("shared.vendor_release_notes", "SIU"),
            ("shared.user_preferences", "SIU"), ("shared.app_settings", "S"), ("shared.connection_datasets", "S U(last_polled_at)"), ("shared.account_identifiers", "SIU"),
            ("shared.connector_records", "S U(payload_json)"), ("shared.platform_connections", "S"), ("shared.document_templates", "S"),
            ("shared.document_themes", "S"), ("shared.document_assets", "S"), ("shared.document_section_blocks", "S"),
            ("shared.document_snapshots", "SI"), ("shared.impersonation_handoffs", "S U(consumed_at)"), ("shared.password_links", "SIUD"), ("shared.page_overrides", "S"),
            ("shared.contact_suppressions", "SID"), ("shared.contact_survey_responses", "SIU"),
            ("shared.custom_pages", "S"), ("shared.api_clients", "SID"),
            ("samsync.account_profiles", "SIU"), ("samsync.account_platforms", "SIUD"), ("samsync.consultancy_projects", "SIU"), ("samsync.consultancy_tasks", "SIU"), ("samsync.sow_lines", "SI"),
            ("samsync.documents", "SIU"), ("samsync.document_recommendations", "SIU"), ("samsync.master_servers", "SIUD"), ("samsync.server_accounts", "SID"),
            ("samsync.monitor_releases", "S"), ("samsync.monitor_servers", "SIU"), ("samsync.monitor_updates_off", "S"),
            ("samsync.lookup_catalog", "SIUD"), ("samsync.hot_customer_periods", "SIU"), ("samsync.account_activities", "SIU"),
            ("samsync.calendar_events", "SIUD"), ("samsync.calendar_schedule_rules", "SIUD"), ("samsync.calendar_rule_account_settings", "SIU"), ("samsync.services", "S"),
            ("samsync.problems", "SIU"), ("samsync.problem_cases", "SID"), ("samsync.problem_suggestions", "SIUD"), ("samsync.case_vectors", "SD"), ("samsync.activity_contacts", "SID"),
            ("samsync.account_plans", "SIU"), ("samsync.account_plan_items", "SIU"), ("samsync.account_playbooks", "SIU"), ("samsync.account_savings", "SIU"),
            ("samsync.contract_hours", "SIUD"), ("samsync.time_entries", "SIU"),
            ("samsync.vendor_audits", "SIU"), ("samsync.vendor_audit_milestones", "SIUD"),
            ("samsync.email_templates", "S"), ("samsync.custom_reports", "SIUD"),
            ("platform.outbox_events", "SI"), ("platform.app_events", "I"), ("platform.notifications", "SIU"), ("platform.generated_files", "SI"),
            ("platform.outbound_sync_jobs", "S U(payload_json,status)"), ("platform.automation_rules", "S"),
            ("platform.servicenow_code_mappings", "S"), ("platform.record_servicenow_case_request", "X"), ("platform.scheduled_job_state", "SIU"),
            ("orbit.platform_checks", "S"), ("orbit.signals", "S"), ("orbit.account_metrics_daily", "S"),
            ("orbit.account_indicators", "S"), ("orbit.account_score_history", "S"), ("shared.licence_positions", "S"), ("shared.licence_position_drift", "S"), ("shared.risk_factors_known", "SIU"),
        ],
        ["app_admin_api"] =
        [
            ("shared.users", "SIUD"), ("shared.local_credentials", "SIUD"), ("shared.access_requests", "SIUD"), ("shared.accounts", "SIU"),
            ("shared.account_managers", "S"), ("shared.merge_account_managers", "X"), ("samsync.itxm_specialists", "S"),
            ("shared.contacts", "SIU"), ("shared.platform_connections", "SIUD"), ("shared.connection_datasets", "SIUD"),
            ("shared.connector_records", "S"), ("shared.document_assets", "SIUD"), ("shared.document_themes", "SIUD"),
            ("shared.document_section_blocks", "SIUD"), ("shared.document_templates", "SIUD"), ("shared.document_snapshots", "S"),
            ("shared.page_overrides", "SIUD"), ("shared.custom_pages", "SIUD"), ("shared.api_clients", "SIUD"),
            ("shared.impersonation_handoffs", "SID"), ("shared.password_links", "SIUD"), ("shared.app_settings", "SIU"), ("shared.audit_log", "SI U(diff_json)"), ("shared.cases", "S U(assigned_user_id,updated_at,updated_by_user_id)"),
            ("shared.case_summaries", "S"), ("shared.account_renewals", "SIU"), ("shared.account_products", "SIU"), ("shared.products", "S"),
            ("samsync.custom_reports", "S"),
            ("platform.connection_secrets", "SIUD"), ("platform.servicenow_code_mappings", "SIUD"), ("platform.servicenow_auto_raise", "SIU"), ("platform.live_lock", "SIU"),
            ("platform.dataset_poll_runs", "SIU"), ("platform.dataset_poll_run_items", "SIU"), ("platform.bulk_import_batches", "SIU"), ("platform.scheduled_job_state", "SIU"),
            ("shared.contact_survey_responses", "SIU"),
            ("platform.outbound_sync_jobs", "SIU"), ("platform.outbox_events", "SI"), ("platform.app_events", "I"),
            ("platform.automation_rules", "S"), ("platform.automation_job_runs", "S"), ("platform.sync_watermarks", "S"),
            ("platform.connector_test_logs", "S"), ("platform.generated_files", "S"),
            ("samsync.consultancy_projects", "SIU"), ("samsync.account_profiles", "SIU"), ("samsync.account_platforms", "SIUD"), ("samsync.lookup_catalog", "SIU"),
            ("samsync.consultancy_tasks", "SIU"), ("samsync.document_recommendations", "S"), ("samsync.master_servers", "S"), ("samsync.server_accounts", "S"),
            ("samsync.monitor_releases", "SIU"), ("samsync.monitor_servers", "SIU"), ("samsync.monitor_updates_off", "SID"),
            ("samsync.documents", "S"), ("samsync.calendar_schedule_rules", "S"), ("samsync.sow_lines", "S"),
            ("samsync.email_templates", "SIUD"),
            // Issue #580: the retention Preview and the staff Export and Anonymise now (db/140)
            ("shared.user_preferences", "SD"), ("samsync.account_activities", "S U(follow_up_owner_user_id,follow_up_owner,updated_at,updated_by_user_id)"),
            ("samsync.account_plans", "S U(qbr_owner_user_id,updated_at,updated_by_user_id)"), ("samsync.account_plan_items", "S U(owner_user_id,updated_at,updated_by_user_id)"),
            ("samsync.account_savings", "S U(owner_user_id,updated_at,updated_by_user_id)"), ("samsync.problems", "S U(owner_user_id,updated_at,updated_by_user_id)"), ("samsync.activity_contacts", "S"), ("samsync.calendar_events", "S"),
            ("samsync.time_entries", "S"), ("shared.timeline_notes", "S"),
            ("orbit.platform_checks", "S"), ("orbit.signals", "S"), ("orbit.account_metrics_daily", "S"),
        ],
        ["app_auto_engine"] = AutoEngine,
        ["app_notify_engine"] =
        [
            ("platform.notifications", "SIUD"), ("platform.outbox_events", "SIUD"), ("platform.automation_job_runs", "SIU"),
            ("platform.sync_watermarks", "SIU"), ("shared.users", "S"), ("shared.user_preferences", "S"),
        ],
        ["app_orbit_api"] =
        [
            ("orbit.configurations", "SIUD"), ("orbit.account_settings", "SIU"), ("orbit.intel_service", "SIUD"),
            ("orbit.account_metrics_daily", "SIU"), ("orbit.platform_checks", "S"), ("samsync.account_platforms", "SD I(account_id,platform)"), ("shared.licence_position_drift", "S"), ("shared.usage_anomalies", "S U(acknowledged_at,acknowledged_by,snoozed_until,updated_at)"), ("samsync.account_savings_totals", "S"),
            ("shared.account_survey_summary", "S"), ("samsync.vendor_audit_open_counts", "S"), ("shared.risk_factors_known", "SIU"),
            ("shared.accounts", "S I(name,servicenow_account_id,created_by_user_id,updated_by_user_id) U(account_manager,account_manager_set_locally_at,updated_at,updated_by_user_id)"),
            ("shared.users", "SU"), ("shared.local_credentials", "SU"), ("shared.audit_log", "SI"), ("shared.user_preferences", "SIU"),
            ("shared.document_snapshots", "SI"), ("shared.platform_connections", "SIU"), ("shared.account_products", "SIU"),
            ("shared.products", "S"), ("shared.contacts", "S"), ("shared.cases", "S"), ("shared.vendor_case_links", "S"), ("samsync.problems", "S"), ("samsync.problem_cases", "S"), ("shared.connector_records", "S"),
            ("shared.connection_datasets", "S"), ("shared.app_settings", "S"),
            ("samsync.account_profiles", "S I(account_id,created_by_user_id,updated_by_user_id) U(is_managed_service,intel_analyst_lookup_id,intel_analyst_user_id,cjt_contact_user_id,platform_lookup_id,platform_location_lookup_id,updated_at,updated_by_user_id)"),
            ("samsync.consultancy_projects", "S U(consultant_user_id,updated_at,updated_by_user_id)"),
            ("samsync.lookup_catalog", "S"), ("samsync.hot_customer_periods", "S"),
            ("samsync.services", "SIU"), ("samsync.service_promises", "SIU"), ("samsync.promise_log", "SID"),
            ("samsync.calendar_events", "SIU"), ("samsync.consultancy_tasks", "S"), ("samsync.project_notes", "S"), ("samsync.sow_lines", "S"),
            ("shared.account_renewals", "S U(service_id,told_on,told_by_user_id,answer,answered_on,updated_at,updated_by_user_id)"),
            ("samsync.activity_contacts", "SI"), ("samsync.account_activities", "S I(account_id,activity_type,activity_date,attendees,summary,outcome,follow_up_date,follow_up_owner,follow_up_owner_user_id,created_by_user_id,updated_by_user_id,source_app,source_ref) U(activity_type,summary,outcome,follow_up_done,updated_at,updated_by_user_id)"),
            ("platform.outbound_sync_jobs", "S"), ("platform.servicenow_auto_raise", "S"), ("platform.record_orbit_servicenow_request", "X"), ("platform.scheduled_job_state", "SIU"),
        ],
    };

    // The live-to-demo reference copy (DemoReferenceMirror) writes these in the demo database only
    private static readonly (string Object, string Needs)[] MirrorWrites =
    [
        ("shared.document_assets", "SIUD"), ("shared.document_themes", "SIUD"), ("shared.document_section_blocks", "SIUD"),
        ("shared.document_templates", "SIUD"), ("shared.products", "SIUD"), ("samsync.lookup_catalog", "SIUD"),
        ("samsync.calendar_schedule_rules", "SIUD"),
        ("samsync.account_profiles", "U(itxm_specialist_lookup_id,platform_lookup_id,platform_location_lookup_id,sam_support_lookup_id,intel_analyst_lookup_id,l3_escalation_lookup_id)"),
        ("samsync.calendar_events", "U(rule_id)"), ("samsync.calendar_rule_account_settings", "U(rule_id)"), ("samsync.documents", "U(template_id)"),
        ("shared.account_products", "U(product_id)"), ("shared.document_snapshots", "U(template_id)"),
    ];

    [Fact]
    public async Task Every_app_login_has_what_its_code_needs_on_live_and_demo_and_nothing_more_than_a_member()
    {
        await WithDatabasesAsync(async (live, demo) =>
        {
            var missing = new List<string>();
            await using var conn = new NpgsqlConnection(live);
            await conn.OpenAsync();
            foreach (var (login, group) in Groups)
            {
                var role = await RowAsync(conn, $"""
                    SELECT rolcanlogin, rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls, rolinherit,
                           (SELECT array_agg(DISTINCT g.rolname::text) FROM pg_auth_members m JOIN pg_roles g ON g.oid = m.roleid WHERE m.member = r.oid)
                    FROM pg_roles r WHERE rolname = '{login}'
                    """);
                Assert.True(role is not null, $"{login} doesn't exist");
                Assert.True((bool)role[0]!, $"{login} can't log in");
                Assert.False((bool)role[1]!, $"{login} has more than a login's attributes");
                Assert.True((bool)role[2]!, $"{login} doesn't inherit its group's grants");
                Assert.Equal([group], (string[])role[3]!);
            }

            foreach (var (name, connection) in new[] { ("live", live), ("demo", demo) })
            {
                await using var db = new NpgsqlConnection(connection);
                await db.OpenAsync();
                foreach (var (login, needs) in Needs)
                {
                    var all = name == "demo" && login is "app_samsync_api" or "app_admin_api" ? needs.Concat(MirrorWrites) : needs;
                    foreach (var (obj, need) in all)
                        foreach (var gap in await GapsAsync(db, login, obj, need))
                            missing.Add($"{name}: {login} lacks {gap}");
                }
            }

            // The demo-only grants stay off the live database
            await using (var db = new NpgsqlConnection(live))
            {
                await db.OpenAsync();
                foreach (var (login, obj) in new[] { ("app_samsync_api", "shared.document_templates"), ("app_admin_api", "shared.products") })
                    Assert.False((bool)(await RowAsync(db, $"SELECT has_table_privilege('{login}', '{obj}', 'INSERT')"))![0]!, $"live: {login} may write {obj}");
                // Issue #550: ORBIT gets the savings totals, never the ledger rows
                Assert.False((bool)(await RowAsync(db, "SELECT has_table_privilege('app_orbit_api', 'samsync.account_savings', 'SELECT')"))![0]!, "live: ORBIT may read the savings rows");
                // Issue #553: and the survey summary, never the answers
                Assert.False((bool)(await RowAsync(db, "SELECT has_table_privilege('app_orbit_api', 'shared.contact_survey_responses', 'SELECT')"))![0]!, "live: ORBIT may read the survey answers");
                // db/141: a SOW's history only grows. Sync adds to it, ORBIT reads it, and neither can change it
                foreach (var (login, right) in new[] { ("app_samsync_api", "UPDATE"), ("app_samsync_api", "DELETE"), ("app_samsync_api", "TRUNCATE"), ("app_orbit_api", "INSERT"), ("app_orbit_api", "UPDATE"), ("app_orbit_api", "DELETE") })
                    Assert.False((bool)(await RowAsync(db, $"SELECT has_table_privilege('{login}', 'samsync.sow_lines', '{right}')"))![0]!, $"live: {login} may {right} SOW lines");
                // Issue #555: ORBIT gets the open audit count, never the audits
                Assert.False((bool)(await RowAsync(db, "SELECT has_table_privilege('app_orbit_api', 'samsync.vendor_audits', 'SELECT')"))![0]!, "live: ORBIT may read the vendor audits");
                // Issue #595: Sync reads email templates only, never writes them
                foreach (var right in new[] { "INSERT", "UPDATE", "DELETE" })
                    Assert.False((bool)(await RowAsync(db, $"SELECT has_table_privilege('app_samsync_api', 'samsync.email_templates', '{right}')"))![0]!, $"live: app_samsync_api may {right} email templates");
            }
            Assert.Empty(missing);

            // db/164 (issue #666) drops the case job's old login, and runs again without it. Rolled back: roles are
            // server-wide, and another run of the scripts may be making the login right now
            await using var tx = await conn.BeginTransactionAsync();
            var drop = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "164_drop_flexera_cases_login.sql"));
            foreach (var sql in (string[])
            [
                "DO $$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'app_flexera_cases') THEN CREATE ROLE app_flexera_cases LOGIN; END IF; END $$",
                drop, drop,
            ])
            {
                await using var cmd = new NpgsqlCommand(sql, conn, tx);
                await cmd.ExecuteNonQueryAsync();
            }
            Assert.Null(await RowAsync(conn, "SELECT 1 FROM pg_roles WHERE rolname = 'app_flexera_cases'"));
            await tx.RollbackAsync();
        });
    }

    [Fact]
    public async Task The_riskiest_paths_work_signed_in_as_each_apps_own_login()
    {
        await WithDatabasesAsync(async (live, demo) =>
        {
            var accountId = Guid.NewGuid();
            var connectionId = Guid.NewGuid();
            await using (var seed = Open(live))
            {
                seed.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
                seed.PlatformConnections.Add(new SharedPlatformConnection { Id = connectionId, PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthAuthorizationCode" });
                seed.LookupCatalog.Add(new SamLookupItem { Id = Guid.NewGuid(), Category = "Platform", Code = "snow", DisplayName = "Snow" });
                seed.DocumentAssets.Add(new DocumentAsset { Id = Guid.NewGuid(), AssetKey = "logo", Name = "Logo", FileName = "logo.png", Sha256 = "x", ContentBytes = [1], SizeBytes = 1 });
                await seed.SaveChangesAsync();
            }
            var seededLookup = Guid.NewGuid();
            await using (var seed = Open(demo))
            {
                // A seeded duplicate of the live lookup, in use: the copy moves the reference onto the live row and deletes it
                seed.Accounts.Add(new SharedAccount { Id = accountId, Name = "Demo Co", IsActive = true });
                seed.LookupCatalog.Add(new SamLookupItem { Id = seededLookup, Category = "Platform", Code = "snow", DisplayName = "Snow" });
                await seed.SaveChangesAsync();   // the model doesn't map the profile's foreign keys, so EF can't order them
                seed.AccountProfiles.Add(new SamAccountProfile { AccountId = accountId, PlatformLookupId = seededLookup });
                await seed.SaveChangesAsync();
            }

            // Admin console: the Database page reads only the catalog; Document Studio previews a real customer's document
            await using (var conn = new NpgsqlConnection(As(live, "app_admin_api")))
            {
                await conn.OpenAsync();
                await RowAsync(conn, """
                    SELECT count(*), sum(pg_total_relation_size(c.oid)), count(s.relid), count(a.attname), count(i.indexrelid),
                           (SELECT count(*) FROM pg_constraint), (SELECT count(*) FROM pg_class c2, aclexplode(c2.relacl))
                    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace LEFT JOIN pg_stat_all_tables s ON s.relid = c.oid
                    LEFT JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = 1 LEFT JOIN pg_index i ON i.indrelid = c.oid AND false
                    WHERE c.relkind = 'r' AND n.nspname IN ('shared', 'samsync', 'orbit', 'platform')
                    """);
            }
            foreach (var login in new[] { "app_admin_api", "app_samsync_api" })
            {
                await using var db = Open(As(live, login));
                await new DocumentDataResolver().ResolveAsync(db, new DocumentResolveRequest { AccountId = accountId, DocumentId = Guid.NewGuid() });
            }

            // Sync: a server's customer is changed, then an Admin deletes it; its check-ins and links go with it (db/157)
            await using (var db = Open(As(live, "app_samsync_api")))
            {
                var other = Guid.NewGuid();
                db.Accounts.Add(new SharedAccount { Id = other, Name = "Fabrikam", IsActive = true });
                await db.SaveChangesAsync();
                var repo = new PostgresSamSyncRepository(db, new NoBus(), new NoOpOutboundSyncDispatcher());
                var server = (await repo.CreateServerAsync(new MasterServer { ServerName = "SC-GONE01", AccountId = accountId.ToString() }, "admin@example.test")).Server!;
                await repo.RecordServerHeartbeatAsync(new ServerHeartbeatRequest { ServerId = server.Id });
                server.AccountId = other.ToString();
                server = (await repo.UpdateServerAsync(server.Id, server, "admin@example.test")).Server!;
                Assert.Equal(other.ToString(), Assert.Single(server.LinkedAccountIds!));

                // db/158: the monitor's sign-in is replaced, not added to, and goes with its server
                foreach (var client in new[] { "cli-old", "cli-new" })
                    await repo.ReplaceMonitorClientAsync(new SharedApiClient { Id = Guid.NewGuid(), ServerId = server.Id, Name = "Monitor for SC-GONE01", ClientId = client, SecretPrefix = "x", SecretHash = "x" }, "admin@example.test");
                Assert.Equal("cli-new", (await db.ApiClients.SingleAsync(c => c.ServerId == server.Id)).ClientId);

                // db/166: the monitor's report and check for updates, as Sync; the row goes with its server
                var monitor = new MonitorUpdates(new ServiceCollection().AddSingleton(db).BuildServiceProvider());
                await monitor.RecordReportAsync(Guid.Parse(server.Id), new ServerHeartbeatRequest { AgentVersion = "2.1.1", Update = new() { Version = "2.1.2", State = "failed" } });
                await monitor.CheckAsync(Guid.Parse(server.Id), "2.1.1", 0);

                Assert.True(await repo.DeleteServerAsync(server.Id, "admin@example.test"));
                Assert.False(await db.ApiClients.AsNoTracking().AnyAsync(c => c.ClientId == "cli-new"));
                var id = Guid.Parse(server.Id);
                Assert.False(await db.MasterServers.AnyAsync(s => s.Id == id));
                Assert.False(await db.ServerAccounts.AnyAsync(l => l.ServerId == id));
                Assert.False(await db.ServerPerformanceLogs.AnyAsync(l => l.ServerId == id));
                Assert.False(await db.MonitorServers.AnyAsync(m => m.ServerId == id));
                Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityId == id && a.Action == "ServerDeleted"));
            }

            // Sync: a ServiceNow account is mapped to a customer, and another becomes a new customer; both make the import due (db/167)
            var (toExisting, toNew) = (Guid.NewGuid(), Guid.NewGuid());
            await using (var seed = Open(live))
            {
                seed.ConnectionDatasets.Add(new SharedConnectionDataset { Id = Guid.NewGuid(), ConnectionId = connectionId, DatasetKey = "cases", DisplayName = "Cases", TargetSchema = "shared", TargetTable = "cases", LastPolledAt = DateTimeOffset.UtcNow });
                foreach (var (id, value) in new[] { (toExisting, "sn-1"), (toNew, "sn-2") })
                    seed.AccountIdentifiers.Add(new SharedAccountIdentifier { Id = id, IdentifierType = "servicenow_account_id", IdentifierValue = value, ExternalName = $"Northwind {value}", MappingStatus = "Pending" });
                await seed.SaveChangesAsync();
            }
            await using (var db = Open(As(live, "app_samsync_api")))
            {
                var repo = new PostgresSamSyncRepository(db, new NoBus(), new NoOpOutboundSyncDispatcher());
                Assert.Equal("Mapped", (await repo.UpdateMappingAsync(toExisting.ToString(), new ServiceNowAccountMapping { MappedAccountId = accountId.ToString() }, "admin@example.test"))!.Status);
                Assert.Null((await db.ConnectionDatasets.AsNoTracking().SingleAsync()).LastPolledAt);
                Assert.Equal("Mapped", (await repo.UpdateMappingAsync(toNew.ToString(), new ServiceNowAccountMapping { CreateAccount = true }, "admin@example.test"))!.Status);
            }

            // db/168: a project that needs a SOW is made, its SOW written and overridden in Sync; the admin console's import
            // checks a task against it with the project held
            var sowProject = Guid.Empty;
            var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Lee Lead", Email = "lead@example.test", TeamName = "SAM Technical", IsActive = true, CanBeAssigned = true };
            await using (var seed = Open(live))
            {
                seed.Users.Add(lead);
                seed.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), AccountId = accountId, FullName = "Alex Doe", AccountPermission = "User" });
                await seed.SaveChangesAsync();
            }
            await using (var db = Open(As(live, "app_samsync_api")))
            {
                var repo = new PostgresSamSyncRepository(db, new NoBus(), new NoOpOutboundSyncDispatcher());
                var project = await repo.CreateProjectAsync(new ConsultancyProject { AccountId = accountId.ToString(), ProjectName = "Rollout", ConsultantUserId = lead.Id.ToString() }, lead.Email);
                sowProject = Guid.Parse(project.Id);
                var contact = await db.Contacts.AsNoTracking().Where(c => c.AccountId == accountId).Select(c => c.Id).FirstAsync();
                var sow = new SowController(new ServiceCollection().AddSingleton(db).BuildServiceProvider())
                {
                    ControllerContext = new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = new(new System.Security.Claims.ClaimsIdentity(
                        [new(System.Security.Claims.ClaimTypes.Email, lead.Email), new(System.Security.Claims.ClaimTypes.Role, "Lead")], "test")) } },
                };
                Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await sow.Add(sowProject, new([new("Agreed", "Connector", "AWS", null, null, LondonClock.Today(), contact, null, 3m)]), default));
                Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await sow.Override(sowProject, new("Test"), default));
                var task = (await repo.GetTasksAsync()).First(t => t.SowKey == "connector:aws");
                task.BookedDate = "2027-03-04";
                task.ActualHours = 1.5m;   // db/170, with the SOW line's hours above
                Assert.NotNull(await repo.UpdateTaskAsync(task.Id, task, lead.Email));
                Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await sow.NewVersion(sowProject, default));
                Assert.NotNull(await repo.ConfirmTaskAsync(task.Id, lead.Email));
            }
            await using (var db = Open(As(live, "app_admin_api")))
            {
                await SowRules.InTransactionAsync(db, async () =>
                {
                    var project = await SowRules.LockAsync(db, sowProject, default);
                    var task = new SamConsultancyTask { Id = Guid.NewGuid(), ProjectId = sowProject, TaskName = "Imported", BookedAt = DateTimeOffset.UtcNow };
                    await SowRules.CheckTaskAsync(db, project, task, null, default);
                    db.ConsultancyTasks.Add(task);
                    return await db.SaveChangesAsync();
                }, default);
            }

            // Automation engine: an OAuth sign-in saves the refresh token
            await using (var db = Open(As(live, "app_auto_engine")))
            {
                var key = Convert.ToBase64String(new byte[32]);
                var store = new EncryptedPostgresConnectorSecretStore(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["CONNECTOR_ENCRYPTION_KEY"] = key }).Build());
                await store.SaveAsync(connectionId, null, new ConnectorCredentials(ClientId: "id", ClientSecret: "s"), null);
                await store.SaveAsync(connectionId, null, new ConnectorCredentials(ClientId: "id", ClientSecret: "s", RefreshToken: "r"), null);
            }

            // Automation engine: a later Snow Atlas reading whose licence quantity changed (issue #566: db/127)
            foreach (var quantity in new[] { 150, 200 })
            {
                await using var db = Open(As(live, "app_auto_engine"));
                var licences = new JsonArray(new JsonObject { ["ref"] = "SA-1", ["product"] = "Snow Atlas Platform", ["quantity"] = quantity, ["start"] = "2026-01-01", ["end"] = "2027-01-01" });
                await automation::SamSync.Automation.SnowAtlasAccountFill.FillLicencesAsync(db, accountId, licences, DateTimeOffset.UtcNow, default);
                await db.SaveChangesAsync();
            }

            // Automation engine: the project alerts (db/170), for a project whose consultant has left, so it writes what it told
            await using (var seed = Open(live))
            {
                (await seed.Users.SingleAsync(u => u.Id == lead.Id)).IsActive = false;
                seed.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Tess Lead", Email = "tess@example.test", TeamName = "SAM Technical", AppRole = "Lead", IsActive = true });
                await seed.SaveChangesAsync();
            }
            await using (var db = Open(As(live, "app_auto_engine")))
                await automation::SamSync.Automation.ProjectAlerts.RunAsync(db, new PostgresOutboxMessageBus(db), default);
            await using (var seed = Open(live))
                Assert.Equal(lead.Id, (await seed.ConsultancyProjects.SingleAsync(p => p.Id == sowProject)).ConsultantAlertedUserId);

            // ORBIT: what it writes into Sync's tables, as orbit/src/Orbit.Web/PostgresWork.cs does (column grants, db/056)
            await using (var conn = new NpgsqlConnection(As(live, "app_orbit_api")))
            {
                await conn.OpenAsync();
                await using var tx = await conn.BeginTransactionAsync();
                foreach (var sql in (string[])
                [
                    $"INSERT INTO samsync.account_profiles (account_id, created_by_user_id, updated_by_user_id) VALUES ('{accountId}', NULL, NULL) ON CONFLICT (account_id) DO NOTHING",
                    $"UPDATE samsync.account_profiles SET is_managed_service = true, intel_analyst_user_id = NULL, cjt_contact_user_id = NULL, updated_at = now(), updated_by_user_id = NULL WHERE account_id = '{accountId}'",
                    $"UPDATE shared.accounts SET account_manager = 'AM', account_manager_set_locally_at = now(), updated_at = now(), updated_by_user_id = NULL WHERE id = '{accountId}'",
                    $"UPDATE samsync.consultancy_projects SET consultant_user_id = NULL, updated_at = now(), updated_by_user_id = NULL WHERE id = (SELECT id FROM samsync.consultancy_projects WHERE account_id = '{accountId}' LIMIT 1)",
                    // Issue #533: its review pack entry, twice so the second takes the update path. KEEP IN STEP with NotePaper (the account found by name there)
                    .. Enumerable.Repeat($"INSERT INTO samsync.account_activities (account_id, activity_type, activity_date, summary, outcome, created_by_user_id, updated_by_user_id, source_app, source_ref) VALUES ('{accountId}', 'Review pack', current_date, 's', 'p', NULL, NULL, 'orbit', '{accountId}') ON CONFLICT (source_app, source_ref) DO UPDATE SET activity_type = 'Review pack', summary = 's', outcome = 'p', updated_at = now(), updated_by_user_id = NULL WHERE samsync.account_activities.archived_at IS NULL", 2),
                ])
                {
                    await using var cmd = new NpgsqlCommand(sql, conn, tx);
                    await cmd.ExecuteNonQueryAsync();
                }
                await tx.RollbackAsync();
            }

            // The live-to-demo reference copy, run by the Sync API in demo mode and by the admin console when it switches
            foreach (var login in new[] { "app_samsync_api", "app_admin_api" })
            {
                await using var from = Open(As(live, login));
                await using var to = Open(As(demo, login));
                await DemoReferenceMirror.SyncAsync(from, to);
            }
            await using var check = Open(demo);
            Assert.False(await check.LookupCatalog.AnyAsync(l => l.Id == seededLookup));
            Assert.NotEqual(seededLookup, (await check.AccountProfiles.SingleAsync()).PlatformLookupId);
            Assert.Equal(1, await check.DocumentAssets.CountAsync());
        });
    }

    private sealed class NoBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default) => Task.CompletedTask;
    }

    // What the login lacks of "SIUD", "X" or "U(a,b)"
    private static async Task<List<string>> GapsAsync(NpgsqlConnection db, string login, string obj, string need)
    {
        var names = new Dictionary<char, string> { ['S'] = "SELECT", ['I'] = "INSERT", ['U'] = "UPDATE", ['D'] = "DELETE", ['X'] = "EXECUTE" };
        var gaps = new List<string>();
        foreach (Match m in Regex.Matches(need, @"([SIUDX])(?:\(([^)]*)\))?"))
        {
            var privilege = names[m.Groups[1].Value[0]];
            if (privilege == "EXECUTE")
            {
                if (!await CheckAsync(db, $"SELECT has_function_privilege('{login}', p.oid, 'EXECUTE') FROM pg_proc p WHERE p.oid = to_regproc('{obj}')"))
                    gaps.Add($"EXECUTE on {obj}");
                continue;
            }
            var schema = obj.Split('.')[0];
            if (!await CheckAsync(db, $"SELECT has_schema_privilege('{login}', '{schema}', 'USAGE')")) gaps.Add($"USAGE on schema {schema}");
            var columns = m.Groups[2].Success ? m.Groups[2].Value.Split(',') : [];
            if (columns.Length == 0 && !await CheckAsync(db, $"SELECT has_table_privilege('{login}', '{obj}', '{privilege}')"))
                gaps.Add($"{privilege} on {obj}");
            foreach (var column in columns)
                if (!await CheckAsync(db, $"SELECT has_column_privilege('{login}', '{obj}', '{column}', '{privilege}')"))
                    gaps.Add($"{privilege} ({column}) on {obj}");
        }
        return gaps;
    }

    private static async Task<bool> CheckAsync(NpgsqlConnection db, string sql) => (await RowAsync(db, sql))?[0] is true;

    private static async Task<object?[]?> RowAsync(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        var row = new object?[reader.FieldCount];
        for (var i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        return row;
    }

    // Signs in as the superuser but acts as the login from the start: privileges are checked exactly as for the login
    private static string As(string connection, string login)
        => new NpgsqlConnectionStringBuilder(connection) { Options = $"-c role={login}" }.ConnectionString;

    private static SamSyncDbContext Open(string connection)
        => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);

    // A live and a demo database built by the db scripts, as db/apply-db.ps1 builds them (without the made-up data)
    private static async Task WithDatabasesAsync(Func<string, string, Task> test)
    {
        var (liveName, demoName) = ($"samsync_test_{Guid.NewGuid():N}", $"samsync_demo_test_{Guid.NewGuid():N}");
        string Connection(string name) => new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
        var scripts = Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
            .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f)))
            .Order(StringComparer.Ordinal).ToList();
        try
        {
            foreach (var name in new[] { liveName, demoName })
            {
                await Execute(Server, $"CREATE DATABASE {name}");
                foreach (var script in scripts) await Execute(Connection(name), await File.ReadAllTextAsync(script));
            }
            await test(Connection(liveName), Connection(demoName));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(Server, $"DROP DATABASE IF EXISTS {liveName} WITH (FORCE)");
            await Execute(Server, $"DROP DATABASE IF EXISTS {demoName} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
