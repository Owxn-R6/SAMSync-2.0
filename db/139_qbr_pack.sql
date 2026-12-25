-- =============================================================================
-- 139_qbr_pack.sql
-- Issue #554: the "QBR Pack Ready" rule (off until an admin turns it on). The engine tells the QBR owner the pack is ready
-- and notes it in the account's activity log.
--   - account_plans.qbr_pack_sent_due: the due date the rule last told the owner about, so it tells once per due date.
--   - the engine may update that column and add activity log entries.
-- Run before the new code: the apps read the new column. Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.account_plans ADD COLUMN IF NOT EXISTS qbr_pack_sent_due date;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT UPDATE (qbr_pack_sent_due) ON samsync.account_plans TO role_auto_engine;
        GRANT INSERT ON samsync.account_activities TO role_auto_engine;
    END IF;
END $$;

COMMIT;
