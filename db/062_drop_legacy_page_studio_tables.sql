-- =============================================================================
-- 062_drop_legacy_page_studio_tables.sql
-- Page Studio lives only in shared.page_overrides / shared.custom_pages (code
-- audit item 12). SAMSync no longer reads samsync.page_overrides /
-- samsync.custom_pages and the Admin console no longer writes them.
-- Copies any legacy row missing from shared.* (app_key 'samsync'), then drops
-- each legacy table only if every one of its rows is in shared.*; otherwise it
-- keeps the table and raises a NOTICE. Rows already in shared.* win: they are
-- what Admin has been editing. Safe to run multiple times (idempotent).
-- Run it after the release that stops the dual writes, so the legacy copy is
-- not rebuilt by an older app.
-- =============================================================================

DO $$
DECLARE
    missing bigint;
BEGIN
    IF to_regclass('samsync.page_overrides') IS NOT NULL AND to_regclass('shared.page_overrides') IS NOT NULL THEN
        INSERT INTO shared.page_overrides (app_key, route_path, title, description, custom_html, updated_by, updated_at)
        SELECT 'samsync', route_path, title, description, custom_html, updated_by, updated_at
        FROM samsync.page_overrides
        ON CONFLICT (app_key, route_path) DO NOTHING;

        SELECT count(*) INTO missing
        FROM samsync.page_overrides l
        WHERE NOT EXISTS (SELECT 1 FROM shared.page_overrides s WHERE s.app_key = 'samsync' AND s.route_path = l.route_path);

        IF missing = 0 THEN
            DROP TABLE samsync.page_overrides;
        ELSE
            RAISE NOTICE '062: % samsync.page_overrides row(s) are not in shared.page_overrides; table kept', missing;
        END IF;
    END IF;

    IF to_regclass('samsync.custom_pages') IS NOT NULL AND to_regclass('shared.custom_pages') IS NOT NULL THEN
        INSERT INTO shared.custom_pages (app_key, slug, title, description, html_content, updated_by, updated_at)
        SELECT 'samsync', slug, title, description, html_content, updated_by, updated_at
        FROM samsync.custom_pages
        ON CONFLICT (app_key, slug) DO NOTHING;

        SELECT count(*) INTO missing
        FROM samsync.custom_pages l
        WHERE NOT EXISTS (SELECT 1 FROM shared.custom_pages s WHERE s.app_key = 'samsync' AND s.slug = l.slug);

        IF missing = 0 THEN
            DROP TABLE samsync.custom_pages;
        ELSE
            RAISE NOTICE '062: % samsync.custom_pages row(s) are not in shared.custom_pages; table kept', missing;
        END IF;
    END IF;
END
$$;
