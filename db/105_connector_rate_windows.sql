-- =============================================================================
-- 105_connector_rate_windows.sql
-- Issue #27: a connection's requests-per-minute limit counted in the database, so every automation engine replica
-- shares it. One row per connection: when the window started and how many requests it has used.
-- Safe to re-run.
-- =============================================================================

CREATE TABLE IF NOT EXISTS platform.connector_rate_windows (
    connection_id uuid        PRIMARY KEY REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
    window_start  timestamptz NOT NULL,
    used          int         NOT NULL
);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, UPDATE ON platform.connector_rate_windows TO role_auto_engine;
    END IF;
END $$;
