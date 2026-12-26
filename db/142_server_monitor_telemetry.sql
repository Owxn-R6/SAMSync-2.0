-- Sync Service Monitor: add watched folder status, database probe status, and monitor RAG to master servers.

ALTER TABLE samsync.master_servers
    ADD COLUMN IF NOT EXISTS folders_json jsonb NOT NULL DEFAULT '[]'::jsonb,
    ADD COLUMN IF NOT EXISTS database_json jsonb,
    ADD COLUMN IF NOT EXISTS monitor_rag text NOT NULL DEFAULT 'Green'
        CHECK (monitor_rag IN ('Green', 'Amber', 'Red'));
