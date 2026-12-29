-- =============================================================================
-- 151_muted_notification_types.sql
-- Issue #660: the notification types each person has switched off.
-- Issue #665: the notification engine reads the automation rules, to see that the
-- daily digest is switched on before it holds an email back for it.
-- shared.user_preferences needs no new grants: the column takes the table's.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

ALTER TABLE shared.user_preferences
    ADD COLUMN IF NOT EXISTS muted_notification_types jsonb NOT NULL DEFAULT '[]'::jsonb;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_notify_engine') THEN
        GRANT SELECT ON platform.automation_rules TO role_notify_engine;
    END IF;
END $$;

COMMIT;
