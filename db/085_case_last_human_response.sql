-- =============================================================================
-- 085_case_last_human_response.sql (issue #150). Safe to run more than once. Run before the new code (the apps map the columns).
--   shared.cases.last_human_response_at     newest ServiceNow comment or work note written by a person, not by an
--                                           integration or system user. Read from ServiceNow's journal, never written back.
--   shared.cases.human_response_checked_at  when that journal was last read; null means never, and the escalation check
--                                           uses ServiceNow's last update until it has been read.
-- =============================================================================

BEGIN;

ALTER TABLE shared.cases ADD COLUMN IF NOT EXISTS last_human_response_at timestamptz;
ALTER TABLE shared.cases ADD COLUMN IF NOT EXISTS human_response_checked_at timestamptz;

COMMIT;
