-- =============================================================================
-- 144_spe_servers_and_links.sql
-- Adds Dedicated vs shared SPE hosting metadata and multi-customer links for
-- Sync's hosted servers:
--   - samsync.master_servers: hosting_type ('Dedicated' | 'SPE'),
--     spe_environment ('2' | '3' | '4' | '5' or NULL), and last_alerted_rag
--     to avoid duplicate alert notifications on repeated unhealthy heartbeats.
--   - samsync.server_accounts: many-to-many link between servers and accounts.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.master_servers
    ADD COLUMN IF NOT EXISTS hosting_type text NOT NULL DEFAULT 'Dedicated',
    ADD COLUMN IF NOT EXISTS spe_environment text,
    ADD COLUMN IF NOT EXISTS last_alerted_rag text;

DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_master_servers_hosting_type') THEN
        ALTER TABLE samsync.master_servers
            ADD CONSTRAINT ck_master_servers_hosting_type CHECK (hosting_type IN ('Dedicated', 'SPE'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_master_servers_spe_environment') THEN
        ALTER TABLE samsync.master_servers
            ADD CONSTRAINT ck_master_servers_spe_environment CHECK (spe_environment IS NULL OR spe_environment IN ('2', '3', '4', '5'));
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_master_servers_last_alerted_rag') THEN
        ALTER TABLE samsync.master_servers
            ADD CONSTRAINT ck_master_servers_last_alerted_rag CHECK (last_alerted_rag IS NULL OR last_alerted_rag IN ('Green', 'Amber', 'Red'));
    END IF;
END $$;

CREATE TABLE IF NOT EXISTS samsync.server_accounts (
    server_id   uuid NOT NULL REFERENCES samsync.master_servers(id) ON DELETE CASCADE,
    account_id  uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    created_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (server_id, account_id)
);

CREATE INDEX IF NOT EXISTS ix_server_accounts_account_id ON samsync.server_accounts (account_id);

INSERT INTO samsync.server_accounts (server_id, account_id)
SELECT id, account_id
FROM samsync.master_servers
WHERE account_id IS NOT NULL
ON CONFLICT (server_id, account_id) DO NOTHING;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, DELETE ON samsync.server_accounts TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, DELETE ON samsync.server_accounts TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT ON samsync.server_accounts TO role_admin_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.server_accounts TO role_bi_ro;
    END IF;
END $$;

COMMIT;
