-- =============================================================================
-- 044_resolved_closed_cases_inactive.sql
-- Issue #253: a Resolved or Closed case is inactive. The API and the syncs now apply that on every save
-- (SharedCase.ActiveFor); this fixes the rows saved before. updated_at is left alone, so "last actioned" doesn't move.
-- Safe to run multiple times (idempotent).
-- =============================================================================

BEGIN;

UPDATE shared.cases
SET is_active = false
WHERE is_active AND lower(btrim(state)) IN ('resolved', 'closed');

COMMIT;
