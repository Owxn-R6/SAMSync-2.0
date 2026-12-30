-- =============================================================================
-- 168_sow_led_projects.sql
-- A consultancy project's statement of work (SOW) drives its tasks (issues #770-#773).
--   - consultancy_projects: whether the SOW is required (only projects created in Sync from now on), when it was locked,
--     who overrode it and why, and which admin task template it was created with.
--   - consultancy_tasks: the order to show them in, which SOW item made them, for which SOW version, and whether a newer
--     version means they need confirming. Hours can be halves.
--   - sow_lines: a version number, and two more item types: Platform and SSO.
-- Safe to run more than once. Run before the new code; the old code keeps working on it.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS sow_required            boolean     NOT NULL DEFAULT false;
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS sow_locked_at           timestamptz;
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS sow_override_reason     text        NOT NULL DEFAULT '' CHECK (char_length(sow_override_reason) <= 500);
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS sow_override_by_user_id uuid        REFERENCES shared.users(id);
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS sow_override_at         timestamptz;
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS task_template_id        text        NOT NULL DEFAULT '';

ALTER TABLE samsync.consultancy_tasks ADD COLUMN IF NOT EXISTS sort_order      int     NOT NULL DEFAULT 0;
ALTER TABLE samsync.consultancy_tasks ADD COLUMN IF NOT EXISTS sow_key         text    NOT NULL DEFAULT '';
ALTER TABLE samsync.consultancy_tasks ADD COLUMN IF NOT EXISTS sow_version     int;
ALTER TABLE samsync.consultancy_tasks ADD COLUMN IF NOT EXISTS sow_out_of_date boolean NOT NULL DEFAULT false;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'samsync' AND table_name = 'consultancy_tasks'
               AND column_name = 'estimated_hours' AND data_type = 'integer') THEN
        ALTER TABLE samsync.consultancy_tasks ALTER COLUMN estimated_hours TYPE numeric(7,2);
    END IF;
END $$;
CREATE UNIQUE INDEX IF NOT EXISTS uq_consultancy_tasks_sow_key ON samsync.consultancy_tasks (project_id, sow_key) WHERE sow_key <> '' AND archived_at IS NULL;

-- KEEP IN STEP: the types are also in SamSowLine (SowEntities.cs), SowCard.tsx and ORBIT's sow.js
ALTER TABLE samsync.sow_lines ADD COLUMN IF NOT EXISTS version int NOT NULL DEFAULT 1 CHECK (version >= 1);
ALTER TABLE samsync.sow_lines DROP CONSTRAINT IF EXISTS sow_lines_item_type_check;
ALTER TABLE samsync.sow_lines ADD CONSTRAINT sow_lines_item_type_check CHECK (item_type IN ('', 'Devices', 'Extenders', 'Connector', 'Other', 'Platform', 'SSO'));
ALTER TABLE samsync.sow_lines DROP CONSTRAINT IF EXISTS ck_sow_lines_name;
ALTER TABLE samsync.sow_lines ADD CONSTRAINT ck_sow_lines_name CHECK (item_type NOT IN ('Connector', 'Other', 'Platform', 'SSO') OR btrim(item) <> '');

-- The admin console's imports follow the same rules, which read the SOW
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT ON samsync.sow_lines TO role_admin_api;
    END IF;
END $$;

COMMIT;
