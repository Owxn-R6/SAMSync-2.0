-- =============================================================================
-- 021_flexera_release_notes.sql
-- Flexera release notes (docs.flexera.com), read once a day by the automation engine's
-- FlexeraDocs connector (backend/SamSyncOrbit.Connectors/Adapters/FlexeraDocsConnectorAdapter.cs).
--   - Allows platform_type 'FlexeraDocs' on shared.platform_connections
--   - Adds shared.vendor_release_notes: one row per release notes page, keyed by URL.
--     last_checked_at moves on every read; last_changed_at only when content_sha256 changes.
--   - role_auto_engine writes it; the app roles read it.
-- KEEP IN STEP: the platform_type list and the table also live in
-- backend/Admin.Api/Auth/AdminSchemaBootstrapService.cs (startup safety net).
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.platform_connections
    DROP CONSTRAINT IF EXISTS ck_platform_connections_type;

ALTER TABLE shared.platform_connections
    ADD CONSTRAINT ck_platform_connections_type
    CHECK (platform_type IN (
        'SnowAtlas',
        'SnowSLM',
        'Aternity',
        'ServiceNow',
        'MicrosoftGraph',
        'FlexeraOne',
        'CustomRest',
        'FlexeraDocs'
    ));

CREATE TABLE IF NOT EXISTS shared.vendor_release_notes (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    connection_id   uuid        REFERENCES shared.platform_connections(id) ON DELETE SET NULL,
    vendor          text        NOT NULL DEFAULT 'Flexera',
    url             text        NOT NULL,
    product_slug    text        NOT NULL DEFAULT '',
    product_name    text        NOT NULL DEFAULT '',
    page_slug       text        NOT NULL DEFAULT '',
    title           text        NOT NULL DEFAULT '',
    content_text    text        NOT NULL DEFAULT '',
    content_html    text        NOT NULL DEFAULT '',  -- as published, not sanitised: sanitise before showing it
    content_sha256  text        NOT NULL DEFAULT '',
    first_seen_at   timestamptz NOT NULL DEFAULT now(),
    last_checked_at timestamptz NOT NULL DEFAULT now(),
    last_changed_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_vendor_release_notes_url UNIQUE (url)
);

CREATE INDEX IF NOT EXISTS ix_vendor_release_notes_product
    ON shared.vendor_release_notes (vendor, product_slug);

CREATE INDEX IF NOT EXISTS ix_vendor_release_notes_changed
    ON shared.vendor_release_notes (last_changed_at DESC);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, UPDATE ON shared.vendor_release_notes TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT ON shared.vendor_release_notes TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT ON shared.vendor_release_notes TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT ON shared.vendor_release_notes TO role_admin_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON shared.vendor_release_notes TO role_bi_ro;
    END IF;
END
$$;

COMMIT;
