-- =============================================================================
-- 029_hot_customer_reasons.sql
-- Why a customer was made HOT, and how it was resolved when HOT was removed, on each HOT spell (db/028).
-- Safe to run more than once.
-- =============================================================================

ALTER TABLE samsync.hot_customer_periods
    ADD COLUMN IF NOT EXISTS reason     text,
    ADD COLUMN IF NOT EXISTS resolution text;
