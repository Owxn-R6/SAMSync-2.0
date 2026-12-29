-- =============================================================================
-- 158_monitor_client_server.sql. Safe to run more than once. Run before the new code.
--   A server monitor's own sign-in, made from Estate health: shared.api_clients.server_id is the one server it may
--   report for. One per server, and deleting the server deletes it (ON DELETE CASCADE).
-- =============================================================================

BEGIN;

ALTER TABLE shared.api_clients
    ADD COLUMN IF NOT EXISTS server_id uuid REFERENCES samsync.master_servers(id) ON DELETE CASCADE;

CREATE UNIQUE INDEX IF NOT EXISTS ux_api_clients_server_id ON shared.api_clients (server_id);

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, DELETE ON shared.api_clients TO role_samsync_api;
    END IF;
END $$;

COMMIT;
