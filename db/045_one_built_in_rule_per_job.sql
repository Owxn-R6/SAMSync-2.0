-- =============================================================================
-- 045_one_built_in_rule_per_job.sql
-- Issue #27: two automation replicas must never seed the same built-in rule twice.
-- Any duplicate already there is kept (with its history) but switched off and
-- turned into a custom rule. Safe to run multiple times (idempotent).
-- =============================================================================

UPDATE platform.automation_rules r
SET is_built_in = false, is_enabled = false, updated_at = now()
WHERE r.is_built_in
  AND EXISTS (
      SELECT 1 FROM platform.automation_rules k
      WHERE k.is_built_in AND k.job_key = r.job_key
        AND (k.created_at, k.id) < (r.created_at, r.id));

CREATE UNIQUE INDEX IF NOT EXISTS ux_automation_rules_built_in_job
    ON platform.automation_rules (job_key) WHERE is_built_in;
