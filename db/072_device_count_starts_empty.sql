-- =============================================================================
-- 072_device_count_starts_empty.sql
-- Issue #435: a new account's Device count starts empty instead of 0, so a
-- number is only there when someone (or, later, Snow Atlas) filled it in.
-- Existing accounts keep the value they have: only the column's default and
-- NOT NULL go, no rows are changed.
-- Safe to run multiple times (idempotent).
-- =============================================================================

ALTER TABLE samsync.account_profiles ALTER COLUMN device_count DROP DEFAULT;
ALTER TABLE samsync.account_profiles ALTER COLUMN device_count DROP NOT NULL;
