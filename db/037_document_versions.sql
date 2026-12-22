-- =============================================================================
-- 037_document_versions.sql
-- Locked Final versions and major.minor version numbers for documents.
--   - shared.document_snapshots.version_major / version_minor: what users see (v1.0, v1.1, v2.0). The user picks a
--     minor or major change each time they generate. A Final keeps the number of the version it was generated at.
--     version_number stays as the internal running order.
--   - change_reason: why a new version was started after a Final (required), shown in version history.
--   - samsync.documents.revision_reason: holds that reason until the next version is generated.
-- Existing snapshots are numbered 1.0, 1.1, 1.2... in their current order.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.document_snapshots ADD COLUMN IF NOT EXISTS version_major int;
ALTER TABLE shared.document_snapshots ADD COLUMN IF NOT EXISTS version_minor int;
ALTER TABLE shared.document_snapshots ADD COLUMN IF NOT EXISTS change_reason text;
ALTER TABLE samsync.documents          ADD COLUMN IF NOT EXISTS revision_reason text;

UPDATE shared.document_snapshots s
SET version_major = 1, version_minor = n.rn - 1
FROM (
    SELECT id, row_number() OVER (PARTITION BY source_app, document_id ORDER BY version_number) AS rn
    FROM shared.document_snapshots
) n
WHERE n.id = s.id AND s.version_major IS NULL;

ALTER TABLE shared.document_snapshots ALTER COLUMN version_major SET DEFAULT 1;
ALTER TABLE shared.document_snapshots ALTER COLUMN version_minor SET DEFAULT 0;
UPDATE shared.document_snapshots SET version_major = 1 WHERE version_major IS NULL;
UPDATE shared.document_snapshots SET version_minor = 0 WHERE version_minor IS NULL;
ALTER TABLE shared.document_snapshots ALTER COLUMN version_major SET NOT NULL;
ALTER TABLE shared.document_snapshots ALTER COLUMN version_minor SET NOT NULL;

COMMIT;
