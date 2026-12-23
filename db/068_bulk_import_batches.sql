-- =============================================================================
-- 068_bulk_import_batches.sql (issue #403). Safe to run multiple times. Run before the new code.
--   - platform.bulk_import_batches: one row per import applied from the Admin console Import page: who, which file,
--     the counts, and every record it created or changed with the values before and after, so the batch can be undone.
--   - role_admin_api may read and write the four tables an import writes to (shared.* tables made after db/011
--     and samsync.consultancy_projects were not covered by its grants).
--     Saved column mappings are kept in shared.app_settings ('bulk_import.mappings'), so they need no table.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS platform.bulk_import_batches (
    id                 uuid PRIMARY KEY,
    record_type        text NOT NULL CHECK (record_type IN ('customers', 'contacts', 'consultancy', 'renewals')),
    file_name          text NOT NULL,
    actor_user_id      uuid REFERENCES shared.users(id),
    created_count      int NOT NULL DEFAULT 0,
    updated_count      int NOT NULL DEFAULT 0,
    skipped_count      int NOT NULL DEFAULT 0,
    changes_json       jsonb NOT NULL DEFAULT '[]'::jsonb,
    applied_at         timestamptz NOT NULL DEFAULT now(),
    undone_at          timestamptz,
    undone_by_user_id  uuid REFERENCES shared.users(id)
);

CREATE INDEX IF NOT EXISTS ix_bulk_import_batches_applied_at ON platform.bulk_import_batches (applied_at DESC);

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT, INSERT, UPDATE ON platform.bulk_import_batches TO role_admin_api;
        GRANT SELECT, INSERT, UPDATE ON shared.accounts, shared.contacts, shared.account_renewals, samsync.consultancy_projects
            TO role_admin_api;
    END IF;
END $$;

COMMIT;
