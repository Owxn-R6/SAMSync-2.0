-- =============================================================================
-- 035_renewal_workbench.sql
-- Issue #136: make renewals actionable.
--   - owner_user_id: who is accountable for the renewal.
--   - next_action / next_action_due: the next follow-up and when it's due. Home lists overdue and upcoming ones.
--   - outcome: Open, Renewed, At risk, Lost or Deferred; outcome_at records when it last changed.
-- Follow-up notes are timeline notes with entity_type 'Renewal', so they keep their own history.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS owner_user_id   uuid REFERENCES shared.users(id) ON DELETE SET NULL;
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS next_action     text;
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS next_action_due date;
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS outcome         text NOT NULL DEFAULT 'Open';
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS outcome_at      timestamptz;

DO $$ BEGIN
    ALTER TABLE shared.account_renewals ADD CONSTRAINT ck_account_renewals_outcome
        CHECK (outcome IN ('Open', 'Renewed', 'At risk', 'Lost', 'Deferred'));
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

CREATE INDEX IF NOT EXISTS ix_account_renewals_next_action_due ON shared.account_renewals (next_action_due) WHERE archived_at IS NULL;

COMMIT;
