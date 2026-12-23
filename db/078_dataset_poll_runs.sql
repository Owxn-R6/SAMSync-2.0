-- =============================================================================
-- 078_dataset_poll_runs.sql (issue #451). Safe to run multiple times. Run before the new code.
--   - platform.dataset_poll_runs: one row per "Poll all now" from the Admin console Data sets page. The API answers at
--     once and a background worker on any replica claims the run (FOR UPDATE SKIP LOCKED) and polls one data set at a time.
--     At most one run is queued or running at a time (partial unique index). heartbeat_at lets another replica resume a
--     run whose worker stopped (restart, crash); attempts caps how often that happens.
--   - platform.dataset_poll_run_items: one row per data set in a run, in the order they are polled, with its outcome.
--   Polling only reads from the connected platforms; nothing here sends anything anywhere.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS platform.dataset_poll_runs (
    id             uuid PRIMARY KEY,
    status         text NOT NULL DEFAULT 'queued' CHECK (status IN ('queued', 'running', 'finished', 'failed')),
    actor_user_id  uuid REFERENCES shared.users(id),
    triggered_by   text NOT NULL,
    attempts       int NOT NULL DEFAULT 0,
    error_message  text,
    created_at     timestamptz NOT NULL DEFAULT now(),
    started_at     timestamptz,
    heartbeat_at   timestamptz,
    finished_at    timestamptz
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_dataset_poll_runs_one_active ON platform.dataset_poll_runs ((true))
    WHERE status IN ('queued', 'running');
CREATE INDEX IF NOT EXISTS ix_dataset_poll_runs_created_at ON platform.dataset_poll_runs (created_at DESC);

CREATE TABLE IF NOT EXISTS platform.dataset_poll_run_items (
    run_id         uuid NOT NULL REFERENCES platform.dataset_poll_runs(id) ON DELETE CASCADE,
    position       int NOT NULL,
    dataset_id     uuid NOT NULL,
    dataset_key    text,
    connection_id  uuid,
    status         text NOT NULL DEFAULT 'queued' CHECK (status IN ('queued', 'running', 'succeeded', 'failed', 'skipped')),
    record_count   int NOT NULL DEFAULT 0,
    message        text,
    started_at     timestamptz,
    finished_at    timestamptz,
    PRIMARY KEY (run_id, position)
);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT, INSERT, UPDATE ON platform.dataset_poll_runs, platform.dataset_poll_run_items TO role_admin_api;
    END IF;
END $$;

COMMIT;
