-- =============================================================================
-- 083_password_links.sql (issue #148). Safe to run multiple times. Run before the new code.
--   shared.password_links: the "set your password" (new users, 72 hours) and "reset your password" (1 hour) links.
--   Only the SHA-256 of each link's token is stored, never the token. A link works once; a newer link for the same
--   person, or a password change after it was made, stops it working. Sync's API and the admin console use it.
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.password_links (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id             uuid NOT NULL REFERENCES shared.users(id) ON DELETE CASCADE,
    token_hash          text NOT NULL,
    purpose             text NOT NULL,
    created_by_user_id  uuid REFERENCES shared.users(id) ON DELETE SET NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    expires_at          timestamptz NOT NULL,
    used_at             timestamptz,
    CONSTRAINT ck_password_links_purpose CHECK (purpose IN ('reset', 'invite'))
);

CREATE UNIQUE INDEX IF NOT EXISTS ix_password_links_token_hash ON shared.password_links (token_hash);
CREATE INDEX IF NOT EXISTS ix_password_links_user_id ON shared.password_links (user_id);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON shared.password_links TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON shared.password_links TO role_admin_api;
    END IF;
END $$;
