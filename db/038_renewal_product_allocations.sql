-- =============================================================================
-- 038_renewal_product_allocations.sql
-- Issue #194: the licences allocated to each product on a renewal. Null means no split was recorded,
-- and the account page then shows the renewal's total.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.renewal_products ADD COLUMN IF NOT EXISTS license_count int;

COMMIT;
