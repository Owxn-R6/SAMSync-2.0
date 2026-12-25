-- =============================================================================
-- 133_account_savings.sql
-- Issue #550: the savings ledger, potential against realised savings per customer, for QBRs and ORBIT's review packs.
--   - account_savings: one row per saving found on an account: title, publisher and product (optional), whether it's a
--     hard saving or cost avoidance, status (Identified, InProgress, Realised, Dropped), the potential and realised pounds,
--     the day it was realised, an owner and where it came from. Deleting sets archived_at. Values are finance data: the
--     API shows and takes them only for finance roles (FinanceAccess).
--   - account_savings_totals: per account, potential (not dropped), realised, and realised since 1 January. ORBIT may read
--     this view, never the rows; nothing here changes ORBIT's score. KEEP IN STEP with SavingsLedger.Totals.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.account_savings (
    id                  uuid          PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid          NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    title               text          NOT NULL CHECK (btrim(title) <> ''),
    publisher           text,
    product             text,
    kind                text          NOT NULL DEFAULT 'HardSaving' CHECK (kind IN ('HardSaving', 'CostAvoidance')),
    status              text          NOT NULL DEFAULT 'Identified' CHECK (status IN ('Identified', 'InProgress', 'Realised', 'Dropped')),
    potential_value     numeric(12,2) CHECK (potential_value >= 0),
    realised_value      numeric(12,2) CHECK (realised_value >= 0),
    realised_on         date,
    owner_user_id       uuid          REFERENCES shared.users(id) ON DELETE SET NULL,
    source_note         text          NOT NULL DEFAULT '',
    created_at          timestamptz   NOT NULL DEFAULT now(),
    created_by_user_id  uuid          REFERENCES shared.users(id) ON DELETE SET NULL,
    updated_at          timestamptz   NOT NULL DEFAULT now(),
    updated_by_user_id  uuid          REFERENCES shared.users(id) ON DELETE SET NULL,
    archived_at         timestamptz
);

CREATE INDEX IF NOT EXISTS ix_account_savings_account ON samsync.account_savings (account_id) WHERE archived_at IS NULL;

CREATE OR REPLACE VIEW samsync.account_savings_totals AS
SELECT account_id,
       coalesce(sum(potential_value), 0)::numeric(14,2)                                                        AS potential,
       coalesce(sum(realised_value), 0)::numeric(14,2)                                                         AS realised,
       coalesce(sum(realised_value) FILTER (WHERE realised_on >= date_trunc('year', current_date)), 0)::numeric(14,2) AS realised_this_year
FROM samsync.account_savings
WHERE archived_at IS NULL AND status <> 'Dropped'
GROUP BY account_id;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.account_savings TO role_samsync_api;
    END IF;
    -- The totals only, for the review pack later; ORBIT's score never reads them
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT USAGE ON SCHEMA samsync TO role_orbit_api;
        GRANT SELECT ON samsync.account_savings_totals TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.account_savings, samsync.account_savings_totals TO role_bi_ro;
    END IF;
END $$;

COMMIT;
