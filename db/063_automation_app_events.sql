-- =============================================================================
-- 063_automation_app_events.sql (issue #30, #292). Safe to run multiple times. Run before the new code:
-- every app that saves cases, notes, HOT flags or documents writes a row here in the same save.
--   - app_events: what happened (case created/updated/closed, customer flagged HOT, document signed,
--     note added; renewal due/expired and task overdue come from the engine's own time scan).
--     The automation engine reads it and runs the matching event rules.
--   - caused_by_rule_id and depth stop a rule's own changes from starting it again.
--   - dedupe_key makes each time-scan event happen once.
-- =============================================================================

CREATE TABLE IF NOT EXISTS platform.app_events (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    event_type        text NOT NULL,
    entity_id         uuid NOT NULL,
    account_id        uuid,
    payload_json      jsonb NOT NULL DEFAULT '{}'::jsonb,
    dedupe_key        text,
    caused_by_rule_id uuid,
    depth             int NOT NULL DEFAULT 0,
    created_at        timestamptz NOT NULL DEFAULT now(),
    processed_at      timestamptz
);

CREATE INDEX IF NOT EXISTS ix_app_events_pending ON platform.app_events (created_at) WHERE processed_at IS NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_app_events_dedupe ON platform.app_events (event_type, entity_id, dedupe_key) WHERE dedupe_key IS NOT NULL;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT INSERT ON platform.app_events TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT INSERT ON platform.app_events TO role_admin_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON platform.app_events TO role_auto_engine;
    END IF;
END $$;
