-- =============================================================================
-- 020_admin_reads_snow_atlas_health.sql
-- The admin console's Snow Atlas page shows each customer's technical health, which the
-- automation engine saves in orbit.platform_checks, orbit.account_metrics_daily and orbit.signals
-- (dataset technical_health, see backend/SamSync.Automation/ConnectorUpsertPipeline.cs).
-- role_admin_api already has USAGE on orbit (011). This lets it read those three tables, nothing more.
-- No table changes. Safe to run more than once.
-- =============================================================================

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        BEGIN
            CREATE ROLE role_admin_api NOLOGIN;
        -- #514: roles are server-wide, so a parallel run can create it between the check and here
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
        END;
    END IF;
END
$$;

GRANT USAGE ON SCHEMA orbit TO role_admin_api;
GRANT SELECT ON orbit.platform_checks, orbit.account_metrics_daily, orbit.signals TO role_admin_api;
