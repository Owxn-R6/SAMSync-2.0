-- =============================================================================
-- 114_contact_suppressions.sql
-- Issue #138: email addresses that have unsubscribed from Sync mailing lists. One row per address (lower case), so an
-- opt-out covers every contact with that email, on every account, in every later list. Rows are never deleted by Sync.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.contact_suppressions (
    email               text        PRIMARY KEY CHECK (email = lower(email) AND email <> ''),
    contact_id          uuid        REFERENCES shared.contacts(id) ON DELETE SET NULL,
    source              text        NOT NULL CHECK (source IN ('Unsubscribe link')),
    created_at          timestamptz NOT NULL DEFAULT now()
);

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT ON shared.contact_suppressions TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON shared.contact_suppressions TO role_bi_ro;
    END IF;
END $$;

COMMIT;
