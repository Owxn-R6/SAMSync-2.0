-- =============================================================================
-- 126_scheduled_job_state.sql (issue #565). Safe to run more than once. Run before the new code (the apps write it).
-- platform.scheduled_job_state: one row per timed job that runs inside an app rather than as an automation rule or a
-- Container Apps job (ORBIT's stored-readings pass, Sync's calendar planning). The app writes when each run started and
-- finished and how it went (never an error's text, which could name a customer). The admin console's Scheduled jobs page
-- reads it, and its Run now sets run_requested_at, which the owning app takes within a minute and then runs the job the
-- way its timer does, under the same lock. One row per job, so it never grows.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS platform.scheduled_job_state (
    job_key           text PRIMARY KEY,
    run_requested_at  timestamptz,
    run_requested_by  uuid REFERENCES shared.users(id) ON DELETE SET NULL,
    last_started_at   timestamptz,
    last_finished_at  timestamptz,
    last_status       text CHECK (last_status IN ('running', 'succeeded', 'failed')),
    last_message      text
);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT, INSERT, UPDATE ON platform.scheduled_job_state TO role_admin_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON platform.scheduled_job_state TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT USAGE ON SCHEMA platform TO role_orbit_api;
        GRANT SELECT, INSERT, UPDATE ON platform.scheduled_job_state TO role_orbit_api;
    END IF;
END $$;

COMMIT;
