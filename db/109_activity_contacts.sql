-- =============================================================================
-- 109_activity_contacts.sql
-- Issue #180: which of the account's contacts an activity was with ("Spoke to"), so each contact shows when we last
-- spoke to them. Attendees stays as free text. Removing a contact keeps its links: the contact is archived, not deleted.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.activity_contacts (
    activity_id  uuid NOT NULL REFERENCES samsync.account_activities(id) ON DELETE CASCADE,
    contact_id   uuid NOT NULL REFERENCES shared.contacts(id) ON DELETE CASCADE,
    PRIMARY KEY (activity_id, contact_id)
);

CREATE INDEX IF NOT EXISTS ix_activity_contacts_contact ON samsync.activity_contacts (contact_id);

DO $$ BEGIN
    -- Saving an activity replaces its links
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, DELETE ON samsync.activity_contacts TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.activity_contacts TO role_bi_ro;
    END IF;
END $$;

COMMIT;
