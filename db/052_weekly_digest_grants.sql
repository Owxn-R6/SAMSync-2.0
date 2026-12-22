-- =============================================================================
-- 052_weekly_digest_grants.sql
-- Issue #176: the automation engine reads activity follow-ups and consultancy tasks
-- for the weekly digest. The rest it needs is already readable (002, 033, 047).
-- Safe to re-run.
-- =============================================================================

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT USAGE ON SCHEMA samsync TO role_auto_engine;
        GRANT SELECT ON samsync.account_activities, samsync.consultancy_tasks TO role_auto_engine;
    END IF;
END $$;
