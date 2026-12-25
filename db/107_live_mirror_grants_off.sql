-- 107: takes back, on live databases only, the demo-only "reference mirror" writes that 106 copied from demo
-- (see 088: only the demo database lets the Sync API and admin console write these). Demo keeps them.
DO $$
BEGIN
    -- apply-db.ps1 refuses a demo database whose name lacks 'demo', and a live one whose name has it
    IF current_database() NOT LIKE '%demo%' THEN
        REVOKE INSERT, UPDATE, DELETE ON shared.document_assets, shared.document_section_blocks, shared.document_templates, shared.document_themes FROM role_samsync_api;
        REVOKE DELETE ON samsync.calendar_events, samsync.calendar_rule_account_settings FROM role_samsync_api;
        REVOKE UPDATE (itxm_specialist_lookup_id, platform_lookup_id, platform_location_lookup_id, sam_support_lookup_id, intel_analyst_lookup_id, l3_escalation_lookup_id) ON samsync.account_profiles FROM role_admin_api;
        REVOKE SELECT (rule_id), UPDATE (rule_id) ON samsync.calendar_events, samsync.calendar_rule_account_settings FROM role_admin_api;
        REVOKE UPDATE (template_id) ON samsync.documents FROM role_admin_api;
        REVOKE INSERT, UPDATE, DELETE ON samsync.calendar_schedule_rules, samsync.lookup_catalog FROM role_admin_api;
        REVOKE INSERT, UPDATE, DELETE ON shared.products, shared.account_products FROM role_admin_api;
    END IF;
END
$$;
