-- =============================================================================
-- 170_project_time.sql
-- Time a task really took, hours per SOW item, and what the daily project alerts have already told (issues #781, #782).
--   - consultancy_tasks.actual_hours: hours worked. Null means nothing entered.
--   - sow_lines.hours: hours for that item (for Extenders, for each one). Null means the usual hours.
--   - consultancy_projects: the time state and the leavers the automation engine has told people about, so it tells once.
-- No data is changed.
-- Safe to run more than once. Run before the new code; the old code keeps working on it.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.consultancy_tasks ADD COLUMN IF NOT EXISTS actual_hours numeric(7,2) CHECK (actual_hours BETWEEN 0 AND 1000);
ALTER TABLE samsync.sow_lines ADD COLUMN IF NOT EXISTS hours numeric(7,2) CHECK (hours BETWEEN 0 AND 1000);

ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS time_alerted text NOT NULL DEFAULT '' CHECK (time_alerted IN ('', 'AtRisk', 'Over'));
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS consultant_alerted_user_id uuid;
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS cjt_alerted_user_id uuid;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT UPDATE (time_alerted, consultant_alerted_user_id, cjt_alerted_user_id) ON samsync.consultancy_projects TO role_auto_engine;
    END IF;
END $$;

COMMIT;
