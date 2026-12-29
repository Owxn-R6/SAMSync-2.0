-- =============================================================================
-- 153_ai_problem_matching.sql
-- Issue #682: meaning-based problem matching and recurring problems.
--   - case_vectors: the embedding of a case's cleaned text, by case ID only (no text). Removed with the case: by the
--     foreign key, by the case anonymiser, and by the engine for archived cases.
--   - problems.resolved_at: when the problem was set to Resolved, so a later case can be flagged as it coming back.
-- The AI matching switch is the app_settings row ai_matching_enabled; no row means off. Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.problems ADD COLUMN IF NOT EXISTS resolved_at timestamptz;
UPDATE samsync.problems SET resolved_at = updated_at WHERE status = 'Resolved' AND resolved_at IS NULL;

CREATE TABLE IF NOT EXISTS samsync.case_vectors (
    case_id     uuid        PRIMARY KEY REFERENCES shared.cases(id) ON DELETE CASCADE,
    model       text        NOT NULL,
    text_hash   text        NOT NULL,
    vector      real[]      NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now()
);

DO $$ BEGIN
    -- Sync reads them for "Look again", and deletes them when a case is anonymised
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, DELETE ON samsync.case_vectors TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.case_vectors TO role_auto_engine;
    END IF;
END $$;

COMMIT;
