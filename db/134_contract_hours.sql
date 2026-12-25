-- =============================================================================
-- 134_contract_hours.sql
-- Issue #552: a customer's contracted hours and the time people spend against them.
--   - contract_hours: one row per account that has bought hours: hours_per_period hours every period_months months,
--     the periods counted from period_start. Unused hours don't roll over. alerted_period is the start of the period the
--     "Contract Hours Running Low" rule last alerted about, so it alerts once per period.
--   - time_entries: who spent how many hours on which day, with a note and, if it was for one, a consultancy project or task.
--     A removed entry keeps its row with archived_at set.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.contract_hours (
    account_id          uuid          PRIMARY KEY REFERENCES shared.accounts(id) ON DELETE CASCADE,
    hours_per_period    numeric(8,2)  NOT NULL CHECK (hours_per_period > 0),
    period_months       int           NOT NULL CHECK (period_months IN (1, 3, 6, 12)),
    period_start        date          NOT NULL,
    alerted_period      date,
    created_at          timestamptz   NOT NULL DEFAULT now(),
    updated_at          timestamptz   NOT NULL DEFAULT now(),
    updated_by_user_id  uuid          REFERENCES shared.users(id) ON DELETE SET NULL
);

CREATE TABLE IF NOT EXISTS samsync.time_entries (
    id                  uuid          PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid          NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    user_id             uuid          NOT NULL REFERENCES shared.users(id),
    entry_date          date          NOT NULL,
    hours               numeric(5,2)  NOT NULL CHECK (hours > 0 AND hours <= 24),
    note                text,
    project_id          uuid          REFERENCES samsync.consultancy_projects(id) ON DELETE SET NULL,
    task_id             uuid          REFERENCES samsync.consultancy_tasks(id) ON DELETE SET NULL,
    created_at          timestamptz   NOT NULL DEFAULT now(),
    updated_at          timestamptz   NOT NULL DEFAULT now(),
    updated_by_user_id  uuid          REFERENCES shared.users(id) ON DELETE SET NULL,
    archived_at         timestamptz
);

CREATE INDEX IF NOT EXISTS ix_time_entries_account_date ON samsync.time_entries (account_id, entry_date) WHERE archived_at IS NULL;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.contract_hours, samsync.time_entries TO role_samsync_api;
        -- An ended contract is removed; time entries are only ever archived
        GRANT DELETE ON samsync.contract_hours TO role_samsync_api;
    END IF;
    -- The "Contract Hours Running Low" rule reads the balance and notes the period it alerted about
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT USAGE ON SCHEMA samsync TO role_auto_engine;
        GRANT SELECT ON samsync.contract_hours, samsync.time_entries TO role_auto_engine;
        GRANT UPDATE (alerted_period) ON samsync.contract_hours TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.contract_hours, samsync.time_entries TO role_bi_ro;
    END IF;
END $$;

COMMIT;
