-- =============================================================================
-- 082_rule_run_limit.sql (issue #465). Safe to run multiple times. Run before the new code.
--   - max_runs_per_hour: the most times a rule may run in any hour, whatever starts it (schedule, app event, API call).
--     Runs over it are skipped and noted once an hour in the rule's history. A manual Run now is not limited.
-- =============================================================================

ALTER TABLE platform.automation_rules ADD COLUMN IF NOT EXISTS max_runs_per_hour integer NOT NULL DEFAULT 60;

DO $$
BEGIN
    ALTER TABLE platform.automation_rules ADD CONSTRAINT ck_automation_rules_max_runs_per_hour CHECK (max_runs_per_hour BETWEEN 1 AND 1000);
EXCEPTION WHEN duplicate_object THEN
    NULL;
END $$;
