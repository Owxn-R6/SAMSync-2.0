-- =============================================================================
-- 115_contact_opt_out_by_staff.sql
-- Issue #138: staff record that a contact asked (by phone, email, in person...) to be taken off mailing lists. Same
-- store as the unsubscribe link (shared.contact_suppressions, one row per address), with source 'Staff', how they
-- asked, an optional note and who recorded it. Admins can remove a staff opt-out made by mistake (DELETE), audited.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.contact_suppressions ADD COLUMN IF NOT EXISTS channel text
    CHECK (channel IN ('Phone', 'Email', 'In person', 'Other'));
ALTER TABLE shared.contact_suppressions ADD COLUMN IF NOT EXISTS note text CHECK (char_length(note) <= 500);
ALTER TABLE shared.contact_suppressions ADD COLUMN IF NOT EXISTS created_by uuid REFERENCES shared.users(id) ON DELETE SET NULL;

ALTER TABLE shared.contact_suppressions DROP CONSTRAINT IF EXISTS contact_suppressions_source_check;
ALTER TABLE shared.contact_suppressions ADD CONSTRAINT contact_suppressions_source_check
    CHECK (source IN ('Unsubscribe link', 'Staff'));
-- A staff opt-out always says how the contact asked
ALTER TABLE shared.contact_suppressions DROP CONSTRAINT IF EXISTS contact_suppressions_staff_channel_check;
ALTER TABLE shared.contact_suppressions ADD CONSTRAINT contact_suppressions_staff_channel_check
    CHECK (source <> 'Staff' OR channel IS NOT NULL);

-- Explicit, because dev live has had grant drift (db/106)
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, DELETE ON shared.contact_suppressions TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON shared.contact_suppressions TO role_bi_ro;
    END IF;
END $$;

COMMIT;
