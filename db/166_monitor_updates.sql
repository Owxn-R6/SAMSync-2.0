-- =============================================================================
-- 166_monitor_updates.sql. Safe to run more than once. Run before the new code.
--   Remote updates and settings for the Sync Service Monitor (issue #755, docs/design/monitor-updates.md):
--   signed releases, what each server's monitor last reported and what an Admin asked of it, and the customers
--   whose servers aren't updated. Only new tables, so the older code carries on unchanged.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.monitor_releases (
    version             text PRIMARY KEY,
    commit_sha          text NOT NULL,
    msi_sha256          text NOT NULL,
    msi_size            bigint NOT NULL,
    manifest            bytea NOT NULL,
    key_id              text NOT NULL,
    signature           text NOT NULL,
    built_at            timestamptz NOT NULL,
    state               text NOT NULL DEFAULT 'Downloaded' CHECK (state IN ('Downloaded', 'Testing', 'Released', 'Superseded')),
    paused              boolean NOT NULL DEFAULT false,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid REFERENCES shared.users(id) ON DELETE SET NULL
);

-- Only one release is current
CREATE UNIQUE INDEX IF NOT EXISTS ux_monitor_releases_current ON samsync.monitor_releases ((true)) WHERE state IN ('Testing', 'Released');

CREATE TABLE IF NOT EXISTS samsync.monitor_servers (
    server_id           uuid PRIMARY KEY REFERENCES samsync.master_servers(id) ON DELETE CASCADE,
    agent_version       text,
    interval_seconds    integer,
    applied_revision    integer NOT NULL DEFAULT 0,
    update_version      text,
    update_state        text,
    update_error        text,
    settings_error      text,
    reported_at         timestamptz,
    offered_version     text,
    test_group          boolean NOT NULL DEFAULT false,
    install_now_version text,
    failed_version      text,
    settings_json       jsonb,
    settings_revision   integer NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS samsync.monitor_updates_off (
    account_id          uuid PRIMARY KEY REFERENCES shared.accounts(id) ON DELETE CASCADE,
    created_at          timestamptz NOT NULL DEFAULT now()
);

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT ON samsync.monitor_releases, samsync.monitor_updates_off TO role_samsync_api;
        GRANT SELECT, INSERT, UPDATE ON samsync.monitor_servers TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.monitor_releases, samsync.monitor_servers TO role_admin_api;
        GRANT SELECT, INSERT, DELETE ON samsync.monitor_updates_off TO role_admin_api;
    END IF;
END $$;

COMMIT;
