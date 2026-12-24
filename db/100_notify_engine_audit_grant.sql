-- =============================================================================
-- 100_notify_engine_audit_grant.sql
-- Issue #492: the notification engine audits an outbox event it skips because nobody active could be resolved.
-- Safe to re-run.
-- =============================================================================

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_notify_engine') THEN
        GRANT INSERT ON shared.audit_log TO role_notify_engine;
    END IF;
END $$;
