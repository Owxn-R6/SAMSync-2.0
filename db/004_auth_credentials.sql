-- =============================================================================
-- 004_auth_credentials.sql
-- Add shared.local_credentials for password-based authentication. The first
-- Admin accounts come from the Bootstrap:AdminEmails setting, not from this script.
-- Safe to run multiple times (idempotent).
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.local_credentials (
    user_id               uuid PRIMARY KEY REFERENCES shared.users(id) ON DELETE CASCADE,
    password_hash         text NOT NULL,
    must_change_password  boolean NOT NULL DEFAULT true,
    failed_attempts       integer NOT NULL DEFAULT 0,
    locked_until          timestamptz,
    last_login_at         timestamptz,
    password_updated_at   timestamptz NOT NULL DEFAULT now(),
    updated_at            timestamptz NOT NULL DEFAULT now()
);

GRANT SELECT, INSERT, UPDATE, DELETE ON shared.local_credentials TO role_samsync_api, role_orbit_api;
