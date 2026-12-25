-- =============================================================================
-- 130_renewal_value.sql
-- Issue #549: what a renewal is worth, for the value at risk and the forecast on the renewals pages.
--   - renewal_value: the renewal's value in pounds. Null means nobody has said, and it counts as 0 in the forecast.
--   - decision_reminded_for: the decide-by day the "Renewal Decision Due" rule last reminded about, so it reminds once per day.
-- No new grants: the apps' table grants on shared.account_renewals already cover new columns. ORBIT's column grants (db/118) don't include them.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS renewal_value         numeric(12,2);
ALTER TABLE shared.account_renewals ADD COLUMN IF NOT EXISTS decision_reminded_for date;

DO $$ BEGIN
    ALTER TABLE shared.account_renewals ADD CONSTRAINT ck_account_renewals_value CHECK (renewal_value >= 0);
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

COMMIT;
