-- =============================================================================
-- 117_orbit_activities.sql (issue #533). Safe to run more than once.
-- When ORBIT makes a document for a customer (a technical health review pack), it leaves one short entry in the
-- account's activity log: source_app says which app wrote it, source_ref is ORBIT's document id, so a new version of
-- the same document updates its entry instead of adding another. Entries logged in Sync keep source_app 'samsync'
-- and no source_ref. ORBIT writes it as orbit/src/Orbit.Web/PostgresWork.cs (Note) does: KEEP IN STEP.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.account_activities
    ADD COLUMN IF NOT EXISTS source_app text NOT NULL DEFAULT 'samsync',
    ADD COLUMN IF NOT EXISTS source_ref uuid;

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_account_activities_source_app') THEN
        ALTER TABLE samsync.account_activities ADD CONSTRAINT ck_account_activities_source_app CHECK (source_app IN ('samsync', 'orbit'));
    END IF;
    -- NULLs never clash, so Sync's own entries are unaffected
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ux_account_activities_source') THEN
        ALTER TABLE samsync.account_activities ADD CONSTRAINT ux_account_activities_source UNIQUE (source_app, source_ref);
    END IF;
END $$;

-- ORBIT adds its entry and updates its wording; never deletes, and leaves one deleted in Sync deleted
GRANT SELECT (source_app, source_ref, archived_at) ON samsync.account_activities TO role_orbit_api;
GRANT INSERT (account_id, activity_type, activity_date, summary, outcome, created_by_user_id, updated_by_user_id, source_app, source_ref) ON samsync.account_activities TO role_orbit_api;
GRANT UPDATE (activity_type, summary, outcome, updated_at, updated_by_user_id) ON samsync.account_activities TO role_orbit_api;

COMMIT;
