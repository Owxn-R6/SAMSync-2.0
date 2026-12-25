-- =============================================================================
-- 131_account_playbooks.sql
-- Issue #551: playbooks, named task sets started on an account by hand or by the automation action "start_playbook".
--   - The playbooks themselves are one JSON row in shared.app_settings (key account_playbooks), kept in the admin console.
--     None are seeded, and no automation rule starts one until an Admin adds it.
--   - account_playbooks: each playbook started on an account. Open while closed_at is null; one open run per account and
--     playbook (ux_account_playbooks_open). A run whose tasks are all done is closed when the playbook is started again.
--   - consultancy_tasks.playbook_run_id: the run that made the task. Its tasks are ordinary consultancy tasks.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.account_playbooks (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    playbook_id         uuid        NOT NULL,
    playbook_name       text        NOT NULL,
    started_at          timestamptz NOT NULL DEFAULT now(),
    started_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    started_by_rule_id  uuid,
    closed_at           timestamptz
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_account_playbooks_open ON samsync.account_playbooks (account_id, playbook_id) WHERE closed_at IS NULL;

ALTER TABLE samsync.consultancy_tasks ADD COLUMN IF NOT EXISTS playbook_run_id uuid REFERENCES samsync.account_playbooks(id) ON DELETE SET NULL;
CREATE INDEX IF NOT EXISTS ix_consultancy_tasks_playbook_run ON samsync.consultancy_tasks (playbook_run_id) WHERE playbook_run_id IS NOT NULL;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.account_playbooks TO role_samsync_api;
    END IF;
    -- A rule's "start_playbook" action: checks for an open run, closes a finished one and starts the new one
    -- (it can already add consultancy tasks, db/065, and read them, db/052)
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT USAGE ON SCHEMA samsync TO role_auto_engine;
        GRANT SELECT, INSERT ON samsync.account_playbooks TO role_auto_engine;
        GRANT UPDATE (closed_at) ON samsync.account_playbooks TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.account_playbooks TO role_bi_ro;
    END IF;
END $$;

COMMIT;
