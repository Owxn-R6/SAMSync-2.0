-- =============================================================================
-- 011_admin_console_and_shared_pages.sql
-- Adds least-privilege role_admin_api, fixes role_orbit_api grant on
-- shared.api_clients, adds shared.page_overrides & shared.custom_pages
-- (scoped by app_key IN ('samsync', 'orbit')) with backfill from samsync.*,
-- and adds shared.impersonation_handoffs for cross-origin Admin impersonation.
-- Safe to run multiple times (idempotent).
-- =============================================================================

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        BEGIN
            CREATE ROLE role_admin_api NOLOGIN;
        -- #514: roles are server-wide, so a parallel run can create it between the check and here
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
        END;
    END IF;
END
$$;

-- Schema usage grants
GRANT USAGE ON SCHEMA shared, samsync, orbit, platform TO role_admin_api;

-- Fix existing gap: ORBIT API needs read + usage-touch access to shared.api_clients
GRANT SELECT, UPDATE (last_used_at, last_used_ip) ON shared.api_clients TO role_orbit_api;

-- Shared Page Studio tables across SAMSync and ORBIT
CREATE TABLE IF NOT EXISTS shared.page_overrides (
    app_key     text NOT NULL,
    route_path  text NOT NULL,
    title       text NOT NULL DEFAULT '',
    description text NOT NULL DEFAULT '',
    custom_html text NOT NULL DEFAULT '',
    updated_by  text NOT NULL DEFAULT '',
    updated_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (app_key, route_path),
    CONSTRAINT ck_shared_page_overrides_app_key CHECK (app_key IN ('samsync', 'orbit'))
);

CREATE TABLE IF NOT EXISTS shared.custom_pages (
    app_key      text NOT NULL,
    slug         text NOT NULL,
    title        text NOT NULL,
    description  text NOT NULL DEFAULT '',
    html_content text NOT NULL DEFAULT '',
    updated_by   text NOT NULL DEFAULT '',
    updated_at   timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (app_key, slug),
    CONSTRAINT ck_shared_custom_pages_app_key CHECK (app_key IN ('samsync', 'orbit'))
);

-- Short-lived, single-use cross-origin impersonation handoff tokens
CREATE TABLE IF NOT EXISTS shared.impersonation_handoffs (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    nonce                   text NOT NULL UNIQUE,
    admin_user_id           uuid NOT NULL REFERENCES shared.users(id),
    target_user_id          uuid NOT NULL REFERENCES shared.users(id),
    target_app              text NOT NULL,
    impersonation_session_id uuid NOT NULL,
    expires_at              timestamptz NOT NULL,
    consumed_at             timestamptz,
    created_at              timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_impersonation_handoffs_target_app CHECK (target_app IN ('samsync', 'orbit'))
);

CREATE INDEX IF NOT EXISTS ix_impersonation_handoffs_expires_at
    ON shared.impersonation_handoffs (expires_at);

CREATE INDEX IF NOT EXISTS ix_impersonation_handoffs_nonce
    ON shared.impersonation_handoffs (nonce);

-- Allow Admin Console audit entries in shared.audit_log
ALTER TABLE shared.audit_log DROP CONSTRAINT IF EXISTS ck_audit_log_source_app;
ALTER TABLE shared.audit_log
    ADD CONSTRAINT ck_audit_log_source_app
    CHECK (source_app IN ('samsync', 'orbit', 'admin', 'automation', 'notification'));

-- Backfill existing SAMSync Page Studio rows into shared.* (expand-only)
DO $$
BEGIN
    IF to_regclass('samsync.page_overrides') IS NOT NULL THEN
        INSERT INTO shared.page_overrides (app_key, route_path, title, description, custom_html, updated_by, updated_at)
        SELECT 'samsync', route_path, title, description, custom_html, updated_by, updated_at
        FROM samsync.page_overrides
        ON CONFLICT (app_key, route_path) DO NOTHING;
    END IF;

    IF to_regclass('samsync.custom_pages') IS NOT NULL THEN
        INSERT INTO shared.custom_pages (app_key, slug, title, description, html_content, updated_by, updated_at)
        SELECT 'samsync', slug, title, description, html_content, updated_by, updated_at
        FROM samsync.custom_pages
        ON CONFLICT (app_key, slug) DO NOTHING;
    END IF;
END
$$;

-- Least-privilege role grants for Admin Console API
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA shared TO role_admin_api;
GRANT SELECT ON platform.automation_rules, platform.automation_job_runs, platform.sync_watermarks, platform.notifications, platform.outbox_events TO role_admin_api;
GRANT INSERT ON platform.outbox_events TO role_admin_api;

DO $$
BEGIN
    IF to_regclass('samsync.page_overrides') IS NOT NULL THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.page_overrides TO role_admin_api;
    END IF;
    IF to_regclass('samsync.custom_pages') IS NOT NULL THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.custom_pages TO role_admin_api;
    END IF;
END
$$;

-- App API grants on new shared tables
GRANT SELECT ON shared.page_overrides, shared.custom_pages TO role_samsync_api, role_orbit_api;
GRANT SELECT, UPDATE (consumed_at) ON shared.impersonation_handoffs TO role_samsync_api, role_orbit_api;
