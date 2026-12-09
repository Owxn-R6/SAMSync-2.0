-- =============================================================================
-- 006_automation_rules.sql
-- Add platform.automation_rules for configurable scheduled/event automation
-- rules managed in the SAMSync 2.0 Automation Editor.
-- Safe to run multiple times (idempotent).
-- =============================================================================

CREATE TABLE IF NOT EXISTS platform.automation_rules (
    id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name                      text NOT NULL,
    description               text,
    target_app                text NOT NULL DEFAULT 'samsync',
    job_key                   text NOT NULL DEFAULT 'custom.rule',
    trigger_type              text NOT NULL DEFAULT 'Schedule',
    schedule_interval_minutes int NOT NULL DEFAULT 60,
    trigger_event_type        text,
    conditions_json           jsonb NOT NULL DEFAULT '{}'::jsonb,
    actions_json              jsonb NOT NULL DEFAULT '[]'::jsonb,
    is_enabled                boolean NOT NULL DEFAULT true,
    is_built_in               boolean NOT NULL DEFAULT false,
    last_run_at               timestamptz,
    last_run_status           text,
    created_by_email          text,
    created_at                timestamptz NOT NULL DEFAULT now(),
    updated_at                timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_automation_rules_target_app CHECK (target_app IN ('samsync', 'orbit', 'platform')),
    CONSTRAINT ck_automation_rules_trigger CHECK (trigger_type IN ('Schedule', 'Event', 'Manual'))
);

CREATE INDEX IF NOT EXISTS ix_automation_rules_enabled_trigger
    ON platform.automation_rules (is_enabled, trigger_type, target_app);

GRANT SELECT, INSERT, UPDATE, DELETE ON platform.automation_rules TO role_auto_engine, role_samsync_api;
