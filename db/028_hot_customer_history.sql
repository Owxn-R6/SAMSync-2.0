-- =============================================================================
-- 028_hot_customer_history.sql
-- HOT customer history, and Red / Amber / Green levels.
--   - samsync.hot_customer_periods: one row per spell a customer is HOT. The API opens one when an account is
--     made HOT and closes it when HOT is removed. started_at is the "HOT since" date (editable); it is NULL for
--     the spells backfilled here, whose start was never recorded.
--   - HOT level Orange is now Amber.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.hot_customer_periods (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    started_at          timestamptz,
    ended_at            timestamptz,
    level_at_start      text,
    started_by_user_id  uuid        REFERENCES shared.users(id),
    ended_by_user_id    uuid        REFERENCES shared.users(id),
    created_at          timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_hot_customer_periods_account
    ON samsync.hot_customer_periods (account_id, started_at);

-- At most one open spell per customer
CREATE UNIQUE INDEX IF NOT EXISTS ux_hot_customer_periods_open
    ON samsync.hot_customer_periods (account_id)
    WHERE ended_at IS NULL;

UPDATE samsync.account_profiles SET hot_level_code = 'Amber' WHERE hot_level_code = 'Orange';

-- Customers HOT today get an open spell with no known start
INSERT INTO samsync.hot_customer_periods (account_id, level_at_start)
SELECT p.account_id, p.hot_level_code
  FROM samsync.account_profiles p
 WHERE p.is_hot_customer
   AND NOT EXISTS (SELECT 1 FROM samsync.hot_customer_periods h WHERE h.account_id = p.account_id AND h.ended_at IS NULL);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.hot_customer_periods TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.hot_customer_periods TO role_bi_ro;
    END IF;
END $$;

COMMIT;
