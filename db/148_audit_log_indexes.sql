-- =============================================================================
-- 148_audit_log_indexes.sql
-- shared.audit_log had only its primary key (issue #646).
-- Safe to run more than once.
-- =============================================================================

BEGIN;

-- The admin console's audit page: newest first
CREATE INDEX IF NOT EXISTS ix_audit_log_occurred_at
    ON shared.audit_log (occurred_at DESC);

-- What was already done about a record (escalations, stakeholder alerts, document review history)
CREATE INDEX IF NOT EXISTS ix_audit_log_entity_action
    ON shared.audit_log (entity_id, action);

COMMIT;
