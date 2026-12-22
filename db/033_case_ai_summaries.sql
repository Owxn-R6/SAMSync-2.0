-- =============================================================================
-- 033_case_ai_summaries.sql
-- Issue #141: AI case summaries, phase 1 (ServiceNow).
--   - shared.case_summaries: the latest AI summary per case. Only the summary is kept: the case notes sent to the
--     model are fetched from ServiceNow when summarising and never stored.
--   - Two settings in shared.app_settings, changed by Admins in the admin console:
--       ai_summaries_mode         off | manual | automatic. manual = only cases someone asked to summarise.
--       ai_summaries_daily_limit  the most model calls a day (UTC).
-- Safe to run more than once; never changes an existing setting.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.case_summaries (
    case_id               uuid        PRIMARY KEY REFERENCES shared.cases(id) ON DELETE CASCADE,
    status                text        NOT NULL DEFAULT 'Pending' CHECK (status IN ('Pending', 'Ready', 'Failed')),
    summary_json          jsonb,
    history_hash          text,
    model                 text,
    generated_at          timestamptz,
    attempted_at          timestamptz,
    requested_at          timestamptz,
    requested_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    error                 text
);

INSERT INTO shared.app_settings (key, value) VALUES
    ('ai_summaries_mode', 'manual'),
    ('ai_summaries_daily_limit', '20')
ON CONFLICT (key) DO NOTHING;

GRANT SELECT, INSERT, UPDATE ON shared.case_summaries TO role_samsync_api, role_auto_engine;
GRANT SELECT ON shared.case_summaries TO role_admin_api;
GRANT SELECT ON shared.app_settings TO role_auto_engine;

COMMIT;
