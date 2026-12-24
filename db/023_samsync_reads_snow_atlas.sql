-- =============================================================================
-- 023_samsync_reads_snow_atlas.sql
-- SAMSync's account screen shows the customer's latest Snow Atlas reading (active devices, reporting,
-- unseen 90+ days, Extenders, connectors) and the scores ORBIT writes into orbit.account_metrics_daily.
-- The automation engine saves the reading in orbit.platform_checks and the day's counts in
-- orbit.account_metrics_daily (dataset technical_health). This lets role_samsync_api read those two tables
-- (it already reads shared.platform_connections, 002), nothing more. No table changes. Safe to run more than once.
-- =============================================================================

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        BEGIN
            CREATE ROLE role_samsync_api NOLOGIN;
        -- #514: roles are server-wide, so a parallel run can create it between the check and here
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
        END;
    END IF;
END
$$;

GRANT USAGE ON SCHEMA orbit TO role_samsync_api;
GRANT SELECT ON orbit.platform_checks, orbit.account_metrics_daily TO role_samsync_api;
