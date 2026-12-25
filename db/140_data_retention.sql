-- =============================================================================
-- 140_data_retention.sql
-- Issue #580: the data retention schedule and the anonymise actions (SamSyncOrbit.SharedData/Retention.cs).
--   - contacts, cases and users get anonymised_at: when their personal details were removed. The row and its id stay, so
--     reports, scores and history keep working ("Removed contact", "Former staff member"). The connector never writes a
--     ServiceNow copy back over an anonymised contact or case.
--   - accounts get legal_hold: while it is on, neither the nightly retention job nor the manual actions change that
--     account's data.
--   - contact_survey_responses get account_id, and contact_id may be empty: an anonymised answer keeps its score, type,
--     day and account but loses its comment and its contact. account_survey_summary reads the account from either, and
--     still leaves out answers of deleted contacts (anonymised ones count). KEEP IN STEP with ContactSurveysController.
--   - an anonymised contact's opt-out is kept as 'sha256:' and the hash of its address (contact_suppressions.email), so
--     the address stays blocked without being stored. No schema change for that.
-- Grants are the least each app needs: the automation engine runs the nightly job, Sync the contact and account
-- actions, the Admin console the staff actions and the Preview. Safe to run more than once. Run before the new code.
-- =============================================================================

BEGIN;

ALTER TABLE shared.contacts ADD COLUMN IF NOT EXISTS anonymised_at timestamptz;
ALTER TABLE shared.cases    ADD COLUMN IF NOT EXISTS anonymised_at timestamptz;
ALTER TABLE shared.users    ADD COLUMN IF NOT EXISTS anonymised_at timestamptz;
ALTER TABLE shared.accounts ADD COLUMN IF NOT EXISTS legal_hold boolean NOT NULL DEFAULT false;

ALTER TABLE shared.contact_survey_responses ADD COLUMN IF NOT EXISTS account_id uuid REFERENCES shared.accounts(id) ON DELETE CASCADE;
ALTER TABLE shared.contact_survey_responses ALTER COLUMN contact_id DROP NOT NULL;
CREATE INDEX IF NOT EXISTS ix_contact_survey_responses_account ON shared.contact_survey_responses (account_id) WHERE account_id IS NOT NULL;

CREATE OR REPLACE VIEW shared.account_survey_summary AS
WITH r AS (
    SELECT coalesce(s.account_id, c.account_id) AS account_id, s.survey_type, s.score, s.responded_on
    FROM shared.contact_survey_responses s
    LEFT JOIN shared.contacts c ON c.id = s.contact_id
    WHERE s.archived_at IS NULL AND (c.id IS NULL OR c.archived_at IS NULL OR c.anonymised_at IS NOT NULL)
      AND s.responded_on > current_date - 365
), t AS (
    SELECT account_id,
           count(*) FILTER (WHERE survey_type = 'NPS')::int                  AS nps_responses,
           count(*) FILTER (WHERE survey_type = 'NPS' AND score >= 9)::int   AS promoters,
           count(*) FILTER (WHERE survey_type = 'NPS' AND score <= 6)::int   AS detractors,
           count(*) FILTER (WHERE survey_type = 'CSAT')::int                 AS csat_responses,
           round(avg(score) FILTER (WHERE survey_type = 'CSAT'), 1)          AS csat_average,
           max(responded_on)                                                 AS last_response_on
    FROM r WHERE account_id IS NOT NULL GROUP BY account_id
)
SELECT account_id, nps_responses, promoters, detractors,
       CASE WHEN nps_responses > 0 THEN round(100.0 * (promoters - detractors) / nps_responses)::int END AS nps,
       csat_responses, csat_average, last_response_on
FROM t;

DO $$ BEGIN
    -- The nightly retention job (contacts, survey answers, activities, meetings, cases, readings, staff, access requests,
    -- time entry notes, audit log, import undo data, expired password links)
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, UPDATE ON shared.contacts, shared.cases TO role_auto_engine;
        GRANT SELECT, DELETE ON shared.case_summaries TO role_auto_engine;
        GRANT SELECT ON shared.contact_survey_responses TO role_auto_engine;
        GRANT UPDATE (account_id, contact_id, comment, updated_at) ON shared.contact_survey_responses TO role_auto_engine;
        GRANT SELECT, DELETE ON samsync.activity_contacts TO role_auto_engine;
        GRANT SELECT ON samsync.account_activities TO role_auto_engine;
        GRANT UPDATE (attendees, summary, follow_up_owner, updated_at) ON samsync.account_activities TO role_auto_engine;
        GRANT SELECT ON samsync.calendar_events TO role_auto_engine;
        GRANT UPDATE (attendees, notes, join_url, updated_at) ON samsync.calendar_events TO role_auto_engine;
        GRANT SELECT ON shared.timeline_notes TO role_auto_engine;
        GRANT UPDATE (body, attachments_json, updated_at) ON shared.timeline_notes TO role_auto_engine;
        GRANT SELECT ON shared.connector_records TO role_auto_engine;
        GRANT UPDATE (payload_json) ON shared.connector_records TO role_auto_engine;
        GRANT SELECT, DELETE ON shared.audit_log TO role_auto_engine;
        GRANT UPDATE (diff_json) ON shared.audit_log TO role_auto_engine;
        GRANT SELECT, INSERT, DELETE ON shared.contact_suppressions TO role_auto_engine;
        GRANT SELECT, DELETE ON orbit.account_metrics_daily TO role_auto_engine;
        GRANT SELECT ON shared.users TO role_auto_engine;
        GRANT UPDATE (full_name, email, entra_oid, servicenow_user_id, signature_blob_uri, specialties, is_active, can_be_assigned,
                      session_version, archived_at, anonymised_at, updated_at) ON shared.users TO role_auto_engine;
        GRANT SELECT, DELETE ON shared.local_credentials, shared.password_links, shared.impersonation_handoffs,
                               shared.user_preferences, shared.access_requests, platform.bulk_import_batches TO role_auto_engine;
        GRANT SELECT ON samsync.time_entries TO role_auto_engine;
        GRANT UPDATE (note, updated_at) ON samsync.time_entries TO role_auto_engine;
        GRANT SELECT ON shared.accounts, shared.app_settings TO role_auto_engine;
        GRANT USAGE ON SCHEMA platform TO role_auto_engine;
        GRANT SELECT, INSERT, UPDATE ON platform.scheduled_job_state TO role_auto_engine;
    END IF;
    -- Sync: export and anonymise a contact or a whole account, and the legal hold
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, DELETE ON shared.case_summaries TO role_samsync_api;
        GRANT UPDATE (diff_json) ON shared.audit_log TO role_samsync_api;
        GRANT UPDATE (payload_json) ON shared.connector_records TO role_samsync_api;
        GRANT UPDATE (legal_hold) ON shared.accounts TO role_samsync_api;
    END IF;
    -- Admin console: export and anonymise a staff user, and the Preview (counts what the job would change)
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT UPDATE (diff_json) ON shared.audit_log TO role_admin_api;
        GRANT SELECT, DELETE ON shared.user_preferences, shared.impersonation_handoffs, shared.access_requests TO role_admin_api;
        GRANT SELECT ON samsync.account_activities, samsync.activity_contacts, samsync.calendar_events, samsync.time_entries,
                        shared.timeline_notes, shared.case_summaries TO role_admin_api;
    END IF;
END $$;

COMMIT;
