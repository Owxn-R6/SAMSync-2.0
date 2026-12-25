-- =============================================================================
-- 138_contact_surveys.sql
-- Issue #553: NPS and CSAT answers per contact, typed in on the account page or brought in by the Admin console import.
--   - contact_survey_responses: one row per answer: NPS (0 to 10) or CSAT (1 to 5), the score, an optional comment, the day
--     it was given, and whether it was typed in (Manual) or imported (Import). Deleting sets archived_at. Sync sends no
--     surveys; a suppressed contact (db/114-115) is only flagged on the page, for any sending later.
--   - account_survey_summary: per account, over the last 12 months: NPS answers, promoters (9-10), detractors (0-6),
--     NPS (promoters minus detractors, as a whole percentage of the answers), CSAT answers and their average, and the
--     newest answer's day. Contacts that were deleted don't count. ORBIT may read this view, never the rows, and shows
--     it next to the score: it never changes the score. KEEP IN STEP with ContactSurveysController.Summarise.
--   - platform.bulk_import_batches may now hold every record type the import has (tasks and products were missing too).
-- Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.contact_survey_responses (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    contact_id          uuid        NOT NULL REFERENCES shared.contacts(id) ON DELETE CASCADE,
    survey_type         text        NOT NULL CHECK (survey_type IN ('NPS', 'CSAT')),
    score               int         NOT NULL,
    comment             text        CHECK (char_length(comment) <= 2000),
    responded_on        date        NOT NULL,
    source              text        NOT NULL DEFAULT 'Manual' CHECK (source IN ('Manual', 'Import')),
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    archived_at         timestamptz,
    CONSTRAINT ck_contact_survey_responses_score CHECK (
        (survey_type = 'NPS' AND score BETWEEN 0 AND 10) OR (survey_type = 'CSAT' AND score BETWEEN 1 AND 5))
);

CREATE INDEX IF NOT EXISTS ix_contact_survey_responses_contact ON shared.contact_survey_responses (contact_id, responded_on DESC) WHERE archived_at IS NULL;

CREATE OR REPLACE VIEW shared.account_survey_summary AS
WITH r AS (
    SELECT c.account_id, s.survey_type, s.score, s.responded_on
    FROM shared.contact_survey_responses s
    JOIN shared.contacts c ON c.id = s.contact_id
    WHERE s.archived_at IS NULL AND c.archived_at IS NULL AND s.responded_on > current_date - 365
), t AS (
    SELECT account_id,
           count(*) FILTER (WHERE survey_type = 'NPS')::int                  AS nps_responses,
           count(*) FILTER (WHERE survey_type = 'NPS' AND score >= 9)::int   AS promoters,
           count(*) FILTER (WHERE survey_type = 'NPS' AND score <= 6)::int   AS detractors,
           count(*) FILTER (WHERE survey_type = 'CSAT')::int                 AS csat_responses,
           round(avg(score) FILTER (WHERE survey_type = 'CSAT'), 1)          AS csat_average,
           max(responded_on)                                                 AS last_response_on
    FROM r GROUP BY account_id
)
SELECT account_id, nps_responses, promoters, detractors,
       CASE WHEN nps_responses > 0 THEN round(100.0 * (promoters - detractors) / nps_responses)::int END AS nps,
       csat_responses, csat_average, last_response_on
FROM t;

-- The import can now write survey answers; tasks and products (issue #487) were never added to the check
DO $$ BEGIN
    IF to_regclass('platform.bulk_import_batches') IS NOT NULL THEN
        ALTER TABLE platform.bulk_import_batches DROP CONSTRAINT IF EXISTS bulk_import_batches_record_type_check;
        ALTER TABLE platform.bulk_import_batches ADD CONSTRAINT bulk_import_batches_record_type_check
            CHECK (record_type IN ('customers', 'contacts', 'consultancy', 'tasks', 'renewals', 'products', 'surveys'));
    END IF;
END $$;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON shared.contact_survey_responses TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT, INSERT, UPDATE ON shared.contact_survey_responses TO role_admin_api;
    END IF;
    -- The summary only, shown next to the score; ORBIT's score never reads it
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT ON shared.account_survey_summary TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON shared.contact_survey_responses, shared.account_survey_summary TO role_bi_ro;
    END IF;
END $$;

COMMIT;
