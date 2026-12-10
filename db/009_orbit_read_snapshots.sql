-- =============================================================================
-- 009_orbit_read_snapshots.sql
-- Moves ORBIT read-model snapshots out of hard-coded DemoData JSON files into
-- PostgreSQL (orbit.read_snapshots) so ORBIT reads live database records.
-- Safe to run multiple times (idempotent).
-- =============================================================================

CREATE TABLE IF NOT EXISTS orbit.read_snapshots (
    route        text NOT NULL,
    query_key    text NOT NULL DEFAULT '_',
    payload_json jsonb NOT NULL,
    captured_at  timestamptz NOT NULL DEFAULT now(),
    source       text NOT NULL DEFAULT 'postgres',
    updated_at   timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (route, query_key)
);

GRANT SELECT, INSERT, UPDATE, DELETE ON orbit.read_snapshots TO role_orbit_api, role_samsync_api;
