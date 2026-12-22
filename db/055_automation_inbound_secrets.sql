-- =============================================================================
-- 055_automation_inbound_secrets.sql (issue #292). Safe to run multiple times. Run before the new code.
--   - One SHA-256 hash per rule of the secret an outside system sends to its inbound endpoint.
--     Only the automation engine reads or writes it.
-- =============================================================================

CREATE TABLE IF NOT EXISTS platform.automation_inbound_secrets (
    rule_id     uuid PRIMARY KEY REFERENCES platform.automation_rules (id) ON DELETE CASCADE,
    secret_hash text NOT NULL,
    updated_at  timestamptz NOT NULL DEFAULT now()
);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, UPDATE ON platform.automation_inbound_secrets TO role_auto_engine;
    END IF;
END $$;
