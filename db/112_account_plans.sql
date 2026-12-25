-- =============================================================================
-- 112_account_plans.sql
-- Issue #179: account plans and QBR cadence.
--   - account_plans: one row per account with its QBR cadence and owner. The last QBR is never stored: it is the
--     latest QBR in the activity log or ORBIT review pack, and the next due date is worked out from it.
--     qbr_cadence_set_on is where the count starts when the account has had no QBR yet.
--     qbr_reminded_due is the due date the owner was last reminded about, so each due date reminds once.
--   - account_plan_items: goals, objectives, risks, opportunities and key stakeholders, each with an owner and a
--     review date. An opportunity can point at the consultancy project made from it. Deleting sets archived_at.
-- Health stays ORBIT's: nothing here feeds the score. Safe to run more than once.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.account_plans (
    account_id          uuid        PRIMARY KEY REFERENCES shared.accounts(id) ON DELETE CASCADE,
    qbr_cadence_months  integer     CHECK (qbr_cadence_months BETWEEN 1 AND 24),
    qbr_cadence_set_on  date,
    qbr_owner_user_id   uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    qbr_reminded_due    date,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL
);

CREATE TABLE IF NOT EXISTS samsync.account_plan_items (
    id                      uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id              uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    kind                    text        NOT NULL CHECK (kind IN ('Goal', 'Objective', 'Risk', 'Opportunity', 'Stakeholder')),
    title                   text        NOT NULL,
    notes                   text        NOT NULL DEFAULT '',
    owner_user_id           uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    review_date             date,
    consultancy_project_id  uuid        REFERENCES samsync.consultancy_projects(id) ON DELETE SET NULL,
    reminded_due            date,
    created_at              timestamptz NOT NULL DEFAULT now(),
    created_by_user_id      uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id      uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    archived_at             timestamptz
);

CREATE INDEX IF NOT EXISTS ix_account_plan_items_account ON samsync.account_plan_items (account_id) WHERE archived_at IS NULL;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.account_plans, samsync.account_plan_items TO role_samsync_api;
    END IF;
    -- The engine sends the overdue reminders: it reads the plans, the QBRs in the activity log and ORBIT's review packs,
    -- and notes which due date it reminded about
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT USAGE ON SCHEMA samsync TO role_auto_engine;
        GRANT SELECT ON samsync.account_plans, samsync.account_plan_items, shared.document_snapshots TO role_auto_engine;
        GRANT UPDATE (qbr_reminded_due) ON samsync.account_plans TO role_auto_engine;
        GRANT UPDATE (reminded_due) ON samsync.account_plan_items TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.account_plans, samsync.account_plan_items TO role_bi_ro;
    END IF;
END $$;

COMMIT;
