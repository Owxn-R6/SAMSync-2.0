-- =============================================================================
-- 157_server_delete_and_rejected_heartbeats.sql. Safe to run more than once. Run before the new code.
--   - An Admin can delete a wrongly set up server from Estate health. Its check-ins (db/002) and customer links
--     (db/144) go with it through their ON DELETE CASCADE, so only master_servers needs the grant.
--   - The last heartbeat Sync refused from a server's monitor: when, and a short reason (never the payload).
-- =============================================================================

BEGIN;

ALTER TABLE samsync.master_servers
    ADD COLUMN IF NOT EXISTS last_rejected_at timestamptz,
    ADD COLUMN IF NOT EXISTS last_rejected_reason text;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT DELETE ON samsync.master_servers TO role_samsync_api;
    END IF;
END $$;

COMMIT;
