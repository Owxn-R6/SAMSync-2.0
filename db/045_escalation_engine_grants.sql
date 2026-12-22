-- =============================================================================
-- 045_escalation_engine_grants.sql
-- Issue #150: the automation engine reads HOT customers and who owns them.
-- Cases, notes, users and the audit log are already readable (002). Safe to re-run.
-- =============================================================================

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT USAGE ON SCHEMA samsync TO role_auto_engine;
        GRANT SELECT ON samsync.account_profiles, samsync.lookup_catalog, samsync.hot_customer_periods TO role_auto_engine;
    END IF;
END $$;
