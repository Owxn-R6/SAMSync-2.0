-- =============================================================================
-- 065_rule_record_actions.sql (issue #292). Safe to run more than once. Run before the new code.
--   - Automation rules can add notes: shared.timeline_notes.source_app also allows 'automation',
--     so a rule's note shows as made by a rule.
--   - The automation engine may write what a rule's in-app actions change: tasks, notes, case fields,
--     HOT flags and their audit rows.
-- =============================================================================

BEGIN;

ALTER TABLE shared.timeline_notes DROP CONSTRAINT IF EXISTS ck_timeline_notes_source_app;
ALTER TABLE shared.timeline_notes
    ADD CONSTRAINT ck_timeline_notes_source_app CHECK (source_app IN ('samsync', 'orbit', 'automation'));

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT USAGE ON SCHEMA samsync TO role_auto_engine;
        GRANT INSERT ON shared.timeline_notes, shared.audit_log TO role_auto_engine;
        GRANT UPDATE ON shared.cases TO role_auto_engine;
        GRANT INSERT ON samsync.consultancy_tasks, samsync.hot_customer_periods TO role_auto_engine;
        GRANT INSERT, UPDATE ON samsync.account_profiles TO role_auto_engine;
    END IF;
END $$;

COMMIT;
