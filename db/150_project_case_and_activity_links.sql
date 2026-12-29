-- =============================================================================
-- 150_project_case_and_activity_links.sql
-- Issue #654: the consultancy project a case was raised from.
-- Issue #663: the case or project an activity was logged from.
-- All optional. No new grants: each app login's table grants already cover new columns.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

ALTER TABLE shared.cases
    ADD COLUMN IF NOT EXISTS consultancy_project_id uuid REFERENCES samsync.consultancy_projects(id) ON DELETE SET NULL;

ALTER TABLE samsync.account_activities
    ADD COLUMN IF NOT EXISTS case_id uuid REFERENCES shared.cases(id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS consultancy_project_id uuid REFERENCES samsync.consultancy_projects(id) ON DELETE SET NULL;

CREATE INDEX IF NOT EXISTS ix_cases_consultancy_project
    ON shared.cases (consultancy_project_id) WHERE consultancy_project_id IS NOT NULL;

COMMIT;
