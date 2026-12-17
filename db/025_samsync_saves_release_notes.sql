-- =============================================================================
-- 025_samsync_saves_release_notes.sql
-- docs.flexera.com blocks automated readers, so SAMSync has a Sync button: a person opens a release notes page in
-- their own browser and presses it, and SAMSync.Api saves that page into shared.vendor_release_notes (db/021),
-- the same row the FlexeraDocs connector writes for that URL. SAMSync's Home page shows each product's newest version.
-- This lets role_samsync_api add and update those rows (it could only read them). No table changes.
-- Safe to run more than once.
-- =============================================================================

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON shared.vendor_release_notes TO role_samsync_api;
    END IF;
END
$$;
