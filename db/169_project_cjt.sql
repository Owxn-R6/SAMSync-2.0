-- =============================================================================
-- 169_project_cjt.sql
-- Every consultancy project has a CJT person who manages it, and project hours can be part hours (issues #778, #779).
--   - consultancy_projects: cjt_user_id, and estimated_hours becomes numeric(7,2).
-- No data is changed: the apps ask for a CJT on new projects, and an older one shows "Needs a CJT".
-- The app logins' grants on this table are table-wide, so none are added.
-- Safe to run more than once. Run before the new code; the old code keeps working on it.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS cjt_user_id uuid REFERENCES shared.users(id);
CREATE INDEX IF NOT EXISTS ix_consultancy_projects_cjt_user ON samsync.consultancy_projects (cjt_user_id);
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'samsync' AND table_name = 'consultancy_projects'
               AND column_name = 'estimated_hours' AND data_type = 'integer') THEN
        ALTER TABLE samsync.consultancy_projects ALTER COLUMN estimated_hours TYPE numeric(7,2);
    END IF;
END $$;

COMMIT;
