-- =============================================================================
-- 098_people_lookup.sql
-- Issue #486: people are assigned from shared.users, not typed names.
-- * shared.users.can_be_assigned: the admin console's "Can be assigned to". On for everyone (owner decision);
--   Sync only offers active users who have it.
-- * samsync.account_activities.follow_up_owner_user_id: the follow-up owner as a user. follow_up_owner keeps the name.
-- * Moves the account people (SAM Support, Analyst Aligned, L3 Escalation, ITXM Specialist) off the old people
--   lists (lookup_catalog, db/016) onto user ids, and follow-up owners onto users, where the name matches one user
--   exactly, or else case-insensitively. A name that matches nobody, or more than one person, is kept as it was
--   and shows on the Data quality page.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.users ADD COLUMN IF NOT EXISTS can_be_assigned boolean NOT NULL DEFAULT true;

ALTER TABLE samsync.account_activities
    ADD COLUMN IF NOT EXISTS follow_up_owner_user_id uuid REFERENCES shared.users(id) ON DELETE SET NULL;

-- The one user a typed name means: an exact match, else the only case-insensitive one. NULL when there's none or more.
CREATE OR REPLACE FUNCTION pg_temp.user_named(n text) RETURNS uuid LANGUAGE sql STABLE AS $$
    SELECT COALESCE(
        (SELECT min(u.id::text)::uuid FROM shared.users u WHERE u.archived_at IS NULL AND u.full_name = btrim(n) HAVING count(*) = 1),
        (SELECT min(u.id::text)::uuid FROM shared.users u WHERE u.archived_at IS NULL AND lower(u.full_name) = lower(btrim(n)) HAVING count(*) = 1))
$$;

UPDATE samsync.account_profiles p SET sam_support_user_id = m.uid, sam_support_lookup_id = NULL
FROM (SELECT l.id, pg_temp.user_named(l.display_name) AS uid FROM samsync.lookup_catalog l) m
WHERE m.id = p.sam_support_lookup_id AND m.uid IS NOT NULL;

UPDATE samsync.account_profiles p SET intel_analyst_user_id = m.uid, intel_analyst_lookup_id = NULL
FROM (SELECT l.id, pg_temp.user_named(l.display_name) AS uid FROM samsync.lookup_catalog l) m
WHERE m.id = p.intel_analyst_lookup_id AND m.uid IS NOT NULL;

UPDATE samsync.account_profiles p SET l3_escalation_user_id = m.uid, l3_escalation_lookup_id = NULL
FROM (SELECT l.id, pg_temp.user_named(l.display_name) AS uid FROM samsync.lookup_catalog l) m
WHERE m.id = p.l3_escalation_lookup_id AND m.uid IS NOT NULL;

UPDATE samsync.account_profiles p SET itxm_specialist_user_id = m.uid, itxm_specialist_lookup_id = NULL
FROM (SELECT l.id, pg_temp.user_named(l.display_name) AS uid FROM samsync.lookup_catalog l) m
WHERE m.id = p.itxm_specialist_lookup_id AND m.uid IS NOT NULL;

UPDATE samsync.account_activities a SET follow_up_owner_user_id = pg_temp.user_named(a.follow_up_owner)
WHERE a.follow_up_owner_user_id IS NULL AND btrim(COALESCE(a.follow_up_owner, '')) <> '' AND pg_temp.user_named(a.follow_up_owner) IS NOT NULL;

COMMIT;
