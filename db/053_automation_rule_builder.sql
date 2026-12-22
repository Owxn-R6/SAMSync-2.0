-- =============================================================================
-- 053_automation_rule_builder.sql (issue #292). Safe to run multiple times. Run before the new code.
--   - schedule_cron: optional five-field cron (UK time). NULL keeps the interval in minutes.
--   - rule_id on job runs, so each rule has its own history even after a rename.
-- =============================================================================

ALTER TABLE platform.automation_rules ADD COLUMN IF NOT EXISTS schedule_cron text;
ALTER TABLE platform.automation_job_runs ADD COLUMN IF NOT EXISTS rule_id uuid;
CREATE INDEX IF NOT EXISTS ix_automation_job_runs_rule
    ON platform.automation_job_runs (rule_id, started_at DESC);
