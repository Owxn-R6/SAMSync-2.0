-- =============================================================================
-- 073_snow_atlas_licences.sql (issue #435). Safe to run more than once. Run before the new code.
--   - shared.account_products: source + source_ref say which Snow Atlas licence a product came
--     from, so a second read updates it instead of adding another. ended_at is set when the
--     licence is no longer in Snow Atlas; the product is kept, never deleted.
--   - samsync.account_profiles: where the device count came from (device_count_source, 'SnowAtlas'
--     or empty for typed by hand) and when (device_count_set_at). A count typed by hand is never
--     replaced by Snow Atlas.
--   - Owner decision (23 Dec): device counts of exactly 1000 that were never set by hand or by Snow
--     Atlas (no source, no set date) are the old New account form's default, so they are cleared and
--     Snow Atlas fills them where it can. A 1000 typed by hand after this script has a set date and stays.
--   - The automation engine may write the products, renewals and profile fields it fills.
-- =============================================================================

BEGIN;

ALTER TABLE shared.account_products ADD COLUMN IF NOT EXISTS source     text;
ALTER TABLE shared.account_products ADD COLUMN IF NOT EXISTS source_ref text;
ALTER TABLE shared.account_products ADD COLUMN IF NOT EXISTS ended_at   timestamptz;
CREATE UNIQUE INDEX IF NOT EXISTS uq_account_products_source_ref
    ON shared.account_products (account_id, source, source_ref)
    WHERE source IS NOT NULL AND archived_at IS NULL;

ALTER TABLE samsync.account_profiles ADD COLUMN IF NOT EXISTS device_count_source text;
ALTER TABLE samsync.account_profiles ADD COLUMN IF NOT EXISTS device_count_set_at timestamptz;

UPDATE samsync.account_profiles
SET device_count = NULL, updated_at = now()
WHERE device_count = 1000 AND device_count_source IS NULL AND device_count_set_at IS NULL;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT USAGE ON SCHEMA samsync TO role_auto_engine;
        GRANT SELECT, INSERT, UPDATE ON shared.products, shared.account_products, shared.account_renewals TO role_auto_engine;
        GRANT SELECT, INSERT ON shared.renewal_products TO role_auto_engine;
        GRANT SELECT, INSERT, UPDATE ON samsync.account_profiles TO role_auto_engine;
    END IF;
END $$;

COMMIT;
