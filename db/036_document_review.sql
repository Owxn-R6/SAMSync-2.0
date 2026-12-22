-- =============================================================================
-- 036_document_review.sql
-- Issue #137: an optional review and sign-off step for Healthcheck and Buildsheet documents.
--   - review_status: NULL (not in the workflow), 'In review', 'Changes requested' or 'Approved'.
--   - review_snapshot_id: the generated version that was submitted. Approving freezes exactly that version.
--   - Who submitted, who reviewed, when, and the reviewer's latest note. Every step is also in the audit log.
-- Only Leads and Admins approve or return a document, and never one they created or submitted.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.documents ADD COLUMN IF NOT EXISTS review_status               text;
ALTER TABLE samsync.documents ADD COLUMN IF NOT EXISTS review_snapshot_id          uuid;
ALTER TABLE samsync.documents ADD COLUMN IF NOT EXISTS review_submitted_at         timestamptz;
ALTER TABLE samsync.documents ADD COLUMN IF NOT EXISTS review_submitted_by_user_id uuid REFERENCES shared.users(id) ON DELETE SET NULL;
ALTER TABLE samsync.documents ADD COLUMN IF NOT EXISTS reviewed_at                 timestamptz;
ALTER TABLE samsync.documents ADD COLUMN IF NOT EXISTS reviewed_by_user_id         uuid REFERENCES shared.users(id) ON DELETE SET NULL;
ALTER TABLE samsync.documents ADD COLUMN IF NOT EXISTS review_note                 text;

DO $$ BEGIN
    ALTER TABLE samsync.documents ADD CONSTRAINT ck_documents_review_status
        CHECK (review_status IN ('In review', 'Changes requested', 'Approved'));
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

COMMIT;
