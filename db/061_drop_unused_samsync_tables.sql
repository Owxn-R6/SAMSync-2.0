-- =============================================================================
-- 061_drop_unused_samsync_tables.sql (code audit item 8). Safe to run multiple times.
--   - Drops samsync.* tables from 002 that no code reads or writes: staging_contacts,
--     contact_imports (contact imports live in the document content instead),
--     software_versions, feedback_items and document_section_definitions.
--   - Drops the view shared.v_contacts_with_hc_flag; the 90-day rule lives in the API.
--   - A table that still has rows is kept, with a NOTICE, so no data is lost.
--   - 002 still creates them first on a new database, so this one always ends with the empty ones gone.
-- =============================================================================

DROP VIEW IF EXISTS shared.v_contacts_with_hc_flag;

DO $$
DECLARE
    t text;
    has_rows boolean;
BEGIN
    -- staging_contacts before contact_imports: it references it
    FOREACH t IN ARRAY ARRAY['staging_contacts', 'contact_imports', 'software_versions', 'feedback_items', 'document_section_definitions']
    LOOP
        IF to_regclass('samsync.' || t) IS NULL THEN CONTINUE; END IF;
        EXECUTE format('SELECT EXISTS (SELECT 1 FROM samsync.%I)', t) INTO has_rows;
        IF has_rows THEN
            RAISE NOTICE 'samsync.% has rows, so it was kept. Check them, then drop it by hand.', t;
        ELSE
            EXECUTE format('DROP TABLE samsync.%I', t);
        END IF;
    END LOOP;
END $$;
