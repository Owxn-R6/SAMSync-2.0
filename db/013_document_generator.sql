-- =============================================================================
-- 013_document_generator.sql
-- Modular Document Generator & Visual Document Studio schema:
--   - Adds shared.document_assets (raster PNG/JPEG/WEBP only, max 2 MB)
--   - Adds shared.document_themes
--   - Adds shared.document_section_blocks
--   - Adds shared.document_templates
--   - Adds shared.document_snapshots (immutable versioned renders; NO cross-schema FK)
--   - Expands samsync.documents (template_id, custom_fields_json, frozen_snapshot_id)
--   - Expands platform.generated_files.ck_generated_files_type (+ BuildsheetPdf, CustomDocumentPdf)
--   - Applies least-privilege role grants and explicit revocations
-- Safe to run multiple times (idempotent). Zero cross-schema FKs between samsync.* and orbit.*.
-- =============================================================================

BEGIN;

-- =============================================================================
-- 1. shared.document_assets (Raster-only, max 2 MB, SVG disallowed)
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.document_assets (
    id                 uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    asset_key          text        NOT NULL UNIQUE,
    name               text        NOT NULL,
    file_name          text        NOT NULL,
    content_type       text        NOT NULL,
    size_bytes         int         NOT NULL,
    sha256             text        NOT NULL,
    width_px           int,
    height_px          int,
    content_bytes      bytea       NOT NULL,
    created_at         timestamptz NOT NULL DEFAULT now(),
    created_by_user_id uuid        REFERENCES shared.users(id),
    updated_at         timestamptz NOT NULL DEFAULT now(),
    archived_at        timestamptz,
    CONSTRAINT ck_document_assets_content_type CHECK (content_type IN ('image/png', 'image/jpeg', 'image/webp')),
    CONSTRAINT ck_document_assets_size_bytes CHECK (size_bytes BETWEEN 1 AND 2097152),
    CONSTRAINT ck_document_assets_bytes_len CHECK (octet_length(content_bytes) BETWEEN 1 AND 2097152)
);

-- =============================================================================
-- 2. shared.document_themes
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.document_themes (
    id                         uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    slug                       text        NOT NULL UNIQUE,
    name                       text        NOT NULL,
    description                text        NOT NULL DEFAULT '',
    primary_color              text        NOT NULL DEFAULT '#6b3f6b',
    secondary_color            text        NOT NULL DEFAULT '#4a254a',
    accent_color               text        NOT NULL DEFAULT '#8b5a8b',
    text_color                 text        NOT NULL DEFAULT '#1f2937',
    muted_color                text        NOT NULL DEFAULT '#555555',
    font_family                text        NOT NULL DEFAULT '"Avenir Next LT Pro", "Segoe UI", Arial, sans-serif',
    header_logo_asset_id       uuid        REFERENCES shared.document_assets(id) ON DELETE SET NULL,
    cover_background_asset_id  uuid        REFERENCES shared.document_assets(id) ON DELETE SET NULL,
    custom_css                 text        NOT NULL DEFAULT '',
    header_html                text        NOT NULL DEFAULT '',
    footer_html                text        NOT NULL DEFAULT '',
    is_default                 boolean     NOT NULL DEFAULT false,
    is_active                  boolean     NOT NULL DEFAULT true,
    created_at                 timestamptz NOT NULL DEFAULT now(),
    created_by_user_id         uuid        REFERENCES shared.users(id),
    updated_at                 timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id         uuid        REFERENCES shared.users(id),
    archived_at                timestamptz
);

-- =============================================================================
-- 3. shared.document_section_blocks
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.document_section_blocks (
    id                   uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    section_key          text        NOT NULL UNIQUE,
    module_key           text        NOT NULL,
    variant              text        NOT NULL DEFAULT 'Shared',
    title                text        NOT NULL,
    description          text        NOT NULL DEFAULT '',
    sort_order           int         NOT NULL DEFAULT 0,
    legacy_tag           text,
    visibility_rule_json jsonb       NOT NULL DEFAULT '{}'::jsonb,
    blocks_json          jsonb       NOT NULL DEFAULT '[]'::jsonb,
    is_system            boolean     NOT NULL DEFAULT false,
    is_active            boolean     NOT NULL DEFAULT true,
    created_at           timestamptz NOT NULL DEFAULT now(),
    created_by_user_id   uuid        REFERENCES shared.users(id),
    updated_at           timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id   uuid        REFERENCES shared.users(id),
    archived_at          timestamptz,
    CONSTRAINT ck_document_section_blocks_variant CHECK (variant IN ('Shared', 'Healthcheck', 'BuildSheet', 'Consultancy', 'Orbit'))
);

CREATE INDEX IF NOT EXISTS ix_document_section_blocks_module
    ON shared.document_section_blocks (module_key, sort_order);

-- =============================================================================
-- 4. shared.document_templates
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.document_templates (
    id                   uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    template_key         text        NOT NULL UNIQUE,
    name                 text        NOT NULL,
    document_type        text        NOT NULL,
    target_app           text        NOT NULL DEFAULT 'samsync',
    description          text        NOT NULL DEFAULT '',
    theme_id             uuid        REFERENCES shared.document_themes(id) ON DELETE SET NULL,
    version              int         NOT NULL DEFAULT 1,
    status               text        NOT NULL DEFAULT 'Draft',
    is_default           boolean     NOT NULL DEFAULT false,
    schema_json          jsonb       NOT NULL DEFAULT '{}'::jsonb,
    published_at         timestamptz,
    published_by_user_id uuid        REFERENCES shared.users(id),
    created_at           timestamptz NOT NULL DEFAULT now(),
    created_by_user_id   uuid        REFERENCES shared.users(id),
    updated_at           timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id   uuid        REFERENCES shared.users(id),
    archived_at          timestamptz,
    CONSTRAINT ck_document_templates_type CHECK (document_type IN (
        'Classic Snow Healthcheck',
        'Classic Snow BuildSheet',
        'Atlas Healthcheck',
        'Atlas Buildsheet',
        'Standard Consultancy',
        'ORBIT QBR Pack',
        'Custom'
    )),
    CONSTRAINT ck_document_templates_target_app CHECK (target_app IN ('samsync', 'orbit', 'shared')),
    CONSTRAINT ck_document_templates_status CHECK (status IN ('Draft', 'Published', 'Archived'))
);

CREATE INDEX IF NOT EXISTS ix_document_templates_status_app
    ON shared.document_templates (status, target_app);

-- =============================================================================
-- 5. shared.document_snapshots (Zero cross-schema FKs to samsync.* or orbit.*)
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.document_snapshots (
    id                   uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    source_app           text        NOT NULL DEFAULT 'samsync',
    document_id          uuid,
    account_id           uuid        REFERENCES shared.accounts(id) ON DELETE SET NULL,
    template_id          uuid        REFERENCES shared.document_templates(id) ON DELETE SET NULL,
    template_version     int         NOT NULL DEFAULT 1,
    version_number       int         NOT NULL DEFAULT 1,
    title                text        NOT NULL,
    status               text        NOT NULL DEFAULT 'Draft',
    is_frozen            boolean     NOT NULL DEFAULT false,
    data_snapshot_json   jsonb       NOT NULL DEFAULT '{}'::jsonb,
    rendered_html        text        NOT NULL,
    rendered_html_sha256 text        NOT NULL,
    pdf_blob_uri         text,
    pdf_size_bytes       bigint,
    generated_file_id    uuid        REFERENCES platform.generated_files(id) ON DELETE SET NULL,
    created_at           timestamptz NOT NULL DEFAULT now(),
    created_by_user_id   uuid        REFERENCES shared.users(id),
    created_by_email     text,
    CONSTRAINT ck_document_snapshots_source_app CHECK (source_app IN ('samsync', 'orbit', 'admin')),
    CONSTRAINT ck_document_snapshots_status CHECK (status IN ('Draft', 'Final')),
    CONSTRAINT uq_document_snapshots_doc_version UNIQUE (source_app, document_id, version_number)
);

CREATE INDEX IF NOT EXISTS ix_document_snapshots_doc_created
    ON shared.document_snapshots (document_id, created_at DESC);

-- =============================================================================
-- 6. Expand samsync.documents & platform.generated_files
-- =============================================================================

ALTER TABLE samsync.documents
    ADD COLUMN IF NOT EXISTS template_id        uuid  REFERENCES shared.document_templates(id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS custom_fields_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    ADD COLUMN IF NOT EXISTS frozen_snapshot_id uuid  REFERENCES shared.document_snapshots(id) ON DELETE SET NULL;

CREATE INDEX IF NOT EXISTS ix_documents_template_id
    ON samsync.documents (template_id);

ALTER TABLE platform.generated_files
    DROP CONSTRAINT IF EXISTS ck_generated_files_type;

ALTER TABLE platform.generated_files
    ADD CONSTRAINT ck_generated_files_type
    CHECK (artifact_type IN (
        'HealthcheckPdf',
        'OrbitReportPdf',
        'QbrPack',
        'AtlasUsersZip',
        'BuildsheetPdf',
        'CustomDocumentPdf'
    ));

-- Ensure shared.audit_log accepts 'admin' alongside app/engine sources
ALTER TABLE shared.audit_log
    DROP CONSTRAINT IF EXISTS ck_audit_log_source_app;

ALTER TABLE shared.audit_log
    ADD CONSTRAINT ck_audit_log_source_app
    CHECK (source_app IN ('samsync', 'orbit', 'admin', 'automation', 'notification'));

-- =============================================================================
-- 7. Least-Privilege Role Grants & Revocations
-- =============================================================================

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        BEGIN
            CREATE ROLE role_admin_api NOLOGIN;
        -- #514: roles are server-wide, so a parallel run can create it between the check and here
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
        END;
    END IF;

    -- role_admin_api: Full CRUD on Document Studio authoring tables + snapshots + generated_files upsert
    GRANT SELECT, INSERT, UPDATE, DELETE
        ON shared.document_assets,
           shared.document_themes,
           shared.document_section_blocks,
           shared.document_templates,
           shared.document_snapshots
        TO role_admin_api;
    GRANT SELECT, INSERT, UPDATE
        ON platform.generated_files
        TO role_admin_api;
    GRANT INSERT
        ON shared.audit_log
        TO role_admin_api;

    -- role_samsync_api & role_orbit_api: Read-only on authoring tables; R/W (no DELETE) on snapshots & generated_files
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT
            ON shared.document_assets,
               shared.document_themes,
               shared.document_section_blocks,
               shared.document_templates
            TO role_samsync_api;
        GRANT SELECT, INSERT, UPDATE
            ON shared.document_snapshots,
               platform.generated_files
            TO role_samsync_api;
        REVOKE INSERT, UPDATE, DELETE
            ON shared.document_assets,
               shared.document_themes,
               shared.document_section_blocks,
               shared.document_templates
            FROM role_samsync_api;
        REVOKE DELETE
            ON shared.document_snapshots,
               platform.generated_files
            FROM role_samsync_api;
    END IF;

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT
            ON shared.document_assets,
               shared.document_themes,
               shared.document_section_blocks,
               shared.document_templates
            TO role_orbit_api;
        GRANT SELECT, INSERT, UPDATE
            ON shared.document_snapshots,
               platform.generated_files
            TO role_orbit_api;
        REVOKE INSERT, UPDATE, DELETE
            ON shared.document_assets,
               shared.document_themes,
               shared.document_section_blocks,
               shared.document_templates
            FROM role_orbit_api;
        REVOKE DELETE
            ON shared.document_snapshots,
               platform.generated_files
            FROM role_orbit_api;
    END IF;

    -- role_bi_ro: Read-only analytics over all 5 shared.document_* tables
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT
            ON shared.document_assets,
               shared.document_themes,
               shared.document_section_blocks,
               shared.document_templates,
               shared.document_snapshots
            TO role_bi_ro;
        REVOKE INSERT, UPDATE, DELETE
            ON shared.document_assets,
               shared.document_themes,
               shared.document_section_blocks,
               shared.document_templates,
               shared.document_snapshots
            FROM role_bi_ro;
    END IF;

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_notify_engine') THEN
        REVOKE INSERT, UPDATE, DELETE
            ON shared.document_assets,
               shared.document_themes,
               shared.document_section_blocks,
               shared.document_templates,
               shared.document_snapshots
            FROM role_notify_engine;
    END IF;

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        REVOKE INSERT, UPDATE, DELETE
            ON shared.document_assets,
               shared.document_themes,
               shared.document_section_blocks,
               shared.document_templates
            FROM role_auto_engine;
    END IF;

    REVOKE INSERT, UPDATE, DELETE
        ON shared.document_assets,
           shared.document_themes,
           shared.document_section_blocks,
           shared.document_templates
        FROM PUBLIC;
    REVOKE DELETE
        ON shared.document_snapshots
        FROM PUBLIC;
END
$$;

COMMIT;
