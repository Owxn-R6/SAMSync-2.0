-- =============================================================================
-- 018_account_retirement.sql
-- An account can be retired when the customer leaves the service. A retired
-- account keeps all its data for reporting: it is marked is_active = false
-- (which ORBIT already reads) and these columns record when, by whom and why.
-- Reinstating clears them again. Deleting an account (Admins only) is separate
-- and still sets archived_at, which hides it everywhere.
-- Apply this BEFORE deploying an API or automation image that includes it,
-- because both read the new columns.
-- Safe to run multiple times (idempotent).
-- =============================================================================

BEGIN;

ALTER TABLE shared.accounts
    ADD COLUMN IF NOT EXISTS retired_at          timestamptz,
    ADD COLUMN IF NOT EXISTS retired_by_user_id  uuid REFERENCES shared.users(id),
    ADD COLUMN IF NOT EXISTS retired_reason      text;

-- Reporting on retired customers filters on these two.
CREATE INDEX IF NOT EXISTS ix_accounts_retired_at
    ON shared.accounts (retired_at)
    WHERE retired_at IS NOT NULL;

COMMIT;
