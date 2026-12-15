-- =============================================================================
-- 014_password_rules_everyone_rechooses.sql
-- Run ONCE, after the stronger password rules are live (Rob's decision, 15 Dec 2026):
-- everyone chooses a new password at their next sign-in to SAMSync or ORBIT, so every
-- password in use meets the rules in SamSyncOrbit.SharedData/Auth/PasswordRules.cs.
-- Nobody's current password changes: it still opens the "choose your password" step.
-- Safe to run again (it only affects people who haven't been asked yet), but running it
-- again later would ask everyone a second time.
-- =============================================================================

BEGIN;

INSERT INTO shared.audit_log (actor_user_id, source_app, action, entity_schema, entity_table, entity_id, diff_json)
SELECT c.user_id, 'samsync', 'PasswordRulesRechooseRequired', 'shared', 'local_credentials', c.user_id,
       '{"reason":"stronger password rules, 15 Dec 2026"}'::jsonb
FROM shared.local_credentials c
WHERE NOT c.must_change_password;

UPDATE shared.local_credentials
SET must_change_password = true,
    updated_at = now()
WHERE NOT must_change_password;

COMMIT;
