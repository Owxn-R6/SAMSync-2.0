-- =============================================================================
-- 008_api_clients_and_pages.sql
-- Adds shared.api_clients (Admin-managed service Client ID / Secret instances
-- with per-resource permissions) and samsync.page_overrides / custom_pages
-- for PostgreSQL-backed Page Studio persistence.
-- Safe to run multiple times (idempotent).
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.api_clients (
    id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name             text NOT NULL,
    description      text,
    client_id        text NOT NULL UNIQUE,
    secret_prefix    text NOT NULL,
    secret_hash      text NOT NULL,
    permissions_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    is_active        boolean NOT NULL DEFAULT true,
    expires_at       timestamptz,
    last_used_at     timestamptz,
    last_used_ip     text,
    created_by_email text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    updated_at       timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_api_clients_active_client_id
    ON shared.api_clients (is_active, client_id);

CREATE TABLE IF NOT EXISTS samsync.page_overrides (
    route_path  text PRIMARY KEY,
    title       text NOT NULL DEFAULT '',
    description text NOT NULL DEFAULT '',
    custom_html text NOT NULL DEFAULT '',
    updated_by  text NOT NULL DEFAULT '',
    updated_at  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS samsync.custom_pages (
    slug         text PRIMARY KEY,
    title        text NOT NULL,
    description  text NOT NULL DEFAULT '',
    html_content text NOT NULL DEFAULT '',
    updated_by   text NOT NULL DEFAULT '',
    updated_at   timestamptz NOT NULL DEFAULT now()
);

GRANT SELECT, INSERT, UPDATE, DELETE ON shared.api_clients TO role_samsync_api;
GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.page_overrides TO role_samsync_api;
GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.custom_pages TO role_samsync_api;
