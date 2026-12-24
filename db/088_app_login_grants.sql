-- 088_app_login_grants.sql
-- Issue #37: grants the apps were missing, found by checking each app's code against its group role before the apps stop
-- signing in as the admin (which ignored them). AppLoginGrantsTests holds each app's list. Safe to run again.
--   automation engine: reads signed documents and consultancy projects for rule events and records, and saves a connector's
--                      refresh token after an OAuth sign-in
--   Sync API:          reads ORBIT signals for documents; raising a ServiceNow case again rewrites its not-sent request
--   admin console:     Document Studio previews a real customer's document, so it reads what the document prints
-- On the demo database only, the live-to-demo reference copy (DemoReferenceMirror, run by the Sync API and the admin console)
-- writes the document library, lookups and calendar rules there and moves references off seeded duplicates.
GRANT SELECT ON samsync.documents, samsync.consultancy_projects TO role_auto_engine;
GRANT INSERT, UPDATE ON platform.connection_secrets TO role_auto_engine;

GRANT SELECT ON orbit.signals TO role_samsync_api;
GRANT UPDATE (payload_json, status) ON platform.outbound_sync_jobs TO role_samsync_api;

GRANT SELECT ON samsync.account_profiles, samsync.lookup_catalog, samsync.consultancy_tasks, samsync.document_recommendations,
    samsync.master_servers, samsync.documents, samsync.calendar_schedule_rules TO role_admin_api;

DO $$
BEGIN
    -- apply-db.ps1 refuses a demo database whose name lacks 'demo', and a live one whose name has it
    IF current_database() LIKE '%demo%' THEN
        GRANT INSERT, UPDATE, DELETE ON shared.document_assets, shared.document_themes, shared.document_section_blocks,
            shared.document_templates TO role_samsync_api;
        GRANT INSERT, UPDATE, DELETE ON samsync.lookup_catalog, samsync.calendar_schedule_rules TO role_admin_api;
        GRANT SELECT (itxm_specialist_lookup_id, platform_lookup_id, platform_location_lookup_id, sam_support_lookup_id,
                intel_analyst_lookup_id, l3_escalation_lookup_id),
            UPDATE (itxm_specialist_lookup_id, platform_lookup_id, platform_location_lookup_id, sam_support_lookup_id,
                intel_analyst_lookup_id, l3_escalation_lookup_id) ON samsync.account_profiles TO role_admin_api;
        GRANT SELECT (rule_id), UPDATE (rule_id) ON samsync.calendar_rule_account_settings, samsync.calendar_events TO role_admin_api;
        GRANT UPDATE (template_id) ON samsync.documents TO role_admin_api;
    END IF;
END
$$;
