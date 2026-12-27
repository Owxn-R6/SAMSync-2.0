-- =============================================================================
-- 146_page_layout_and_custom_reports.sql
-- Adds configurable layout JSON for Admin Console Page Studio (charts, diagrams,
-- section visibility/order) and Sync's Power BI-style custom report definitions.
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

ALTER TABLE shared.page_overrides
    ADD COLUMN IF NOT EXISTS layout_json jsonb;

ALTER TABLE shared.custom_pages
    ADD COLUMN IF NOT EXISTS layout_json jsonb;

CREATE TABLE IF NOT EXISTS samsync.custom_reports (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name                text NOT NULL,
    description         text NOT NULL DEFAULT '',
    visibility          text NOT NULL DEFAULT 'Shared',
    pages_json          jsonb NOT NULL DEFAULT '[]'::jsonb,
    created_by_user_id  uuid REFERENCES shared.users(id),
    created_by_name     text NOT NULL DEFAULT '',
    updated_by_user_id  uuid REFERENCES shared.users(id),
    updated_by_name     text NOT NULL DEFAULT '',
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    archived_at         timestamptz,
    CONSTRAINT ck_custom_reports_visibility CHECK (visibility IN ('Shared', 'Personal'))
);

CREATE INDEX IF NOT EXISTS ix_custom_reports_visibility_archived
    ON samsync.custom_reports (visibility, archived_at);

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.custom_reports TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT ON samsync.custom_reports TO role_admin_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.custom_reports TO role_bi_ro;
    END IF;
END $$;

COMMIT;
