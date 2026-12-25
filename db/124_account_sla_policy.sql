-- =============================================================================
-- 124_account_sla_policy.sql (issue #547). Safe to run more than once. Run before the new code (the apps map the column).
-- A managed service customer's contract can pick an SLA policy for case escalations:
--   samsync.account_profiles.sla_policy_id  the id of one of the named SLA policies Admins keep in the admin console (saved as
--                                           JSON in shared.app_settings, key 'escalation_sla_policies'). Null, an unknown id,
--                                           or a customer that isn't a managed service means the escalation rule's own limits,
--                                           so nothing changes until someone picks a policy.
-- No new grants: the Sync API already writes account_profiles, and every app that reads it, or app_settings, still can.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.account_profiles ADD COLUMN IF NOT EXISTS sla_policy_id uuid;

COMMIT;
