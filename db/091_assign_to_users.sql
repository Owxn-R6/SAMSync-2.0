-- =============================================================================
-- 091_assign_to_users.sql (issue #486). Safe to run more than once.
-- Work is assigned to people from the users table, not typed names.
--   - shared.users.is_assignable: "Can be assigned to" in the admin console. On for everyone (owner decision, 24 Dec).
--   - samsync.consultancy_projects.owner_user_id: the project Owner, which the page showed but never saved.
--   - samsync.account_activities.follow_up_owner_user_id: the follow-up owner as a user.
--   - Moves names to user ids where they match one active user's name exactly, or else ignoring case and spaces:
--     the account people fields (SAM Support, Analyst Aligned, L3 Escalation, ITXM Specialist), which pointed at the
--     IntelligenceAnalyst and ItxmSpecialist lists, and follow-up owners. A name that matches nobody, or more than one
--     person, is kept as it is and listed on Sync's Data quality page ("Person isn't a Sync user"), never dropped.
-- =============================================================================

BEGIN;

ALTER TABLE shared.users ADD COLUMN IF NOT EXISTS is_assignable boolean NOT NULL DEFAULT true;
ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS owner_user_id uuid REFERENCES shared.users (id);
ALTER TABLE samsync.account_activities ADD COLUMN IF NOT EXISTS follow_up_owner_user_id uuid REFERENCES shared.users (id);

-- One user per name: the exact match if there is one, else the only match ignoring case and spaces
CREATE TEMP TABLE person_match ON COMMIT DROP AS
SELECT n.name, coalesce(
         (SELECT min(u.id::text)::uuid FROM shared.users u
           WHERE u.archived_at IS NULL AND u.is_active AND u.full_name = n.name
          HAVING count(*) = 1),
         (SELECT min(u.id::text)::uuid FROM shared.users u
           WHERE u.archived_at IS NULL AND u.is_active
             AND lower(regexp_replace(btrim(u.full_name), '\s+', ' ', 'g')) = lower(regexp_replace(btrim(n.name), '\s+', ' ', 'g'))
          HAVING count(*) = 1)) AS user_id
  FROM (SELECT display_name AS name FROM samsync.lookup_catalog WHERE category IN ('IntelligenceAnalyst', 'ItxmSpecialist')
        UNION
        SELECT follow_up_owner FROM samsync.account_activities WHERE follow_up_owner IS NOT NULL) n;

-- A list entry made from a user by db/016 (code user_<id>) is that user; any other entry goes by its name
CREATE TEMP TABLE list_match ON COMMIT DROP AS
SELECT l.id AS lookup_id, coalesce(u.id, m.user_id) AS user_id
  FROM samsync.lookup_catalog l
  LEFT JOIN shared.users u ON l.code = 'user_' || u.id::text AND u.archived_at IS NULL AND u.is_active
  LEFT JOIN person_match m ON m.name = l.display_name
 WHERE l.category IN ('IntelligenceAnalyst', 'ItxmSpecialist') AND coalesce(u.id, m.user_id) IS NOT NULL;

UPDATE samsync.account_profiles p SET sam_support_user_id = m.user_id, sam_support_lookup_id = NULL
  FROM list_match m WHERE p.sam_support_lookup_id = m.lookup_id;
UPDATE samsync.account_profiles p SET intel_analyst_user_id = m.user_id, intel_analyst_lookup_id = NULL
  FROM list_match m WHERE p.intel_analyst_lookup_id = m.lookup_id;
UPDATE samsync.account_profiles p SET l3_escalation_user_id = m.user_id, l3_escalation_lookup_id = NULL
  FROM list_match m WHERE p.l3_escalation_lookup_id = m.lookup_id;
UPDATE samsync.account_profiles p SET itxm_specialist_user_id = m.user_id, itxm_specialist_lookup_id = NULL
  FROM list_match m WHERE p.itxm_specialist_lookup_id = m.lookup_id;

UPDATE samsync.account_activities a SET follow_up_owner_user_id = m.user_id, follow_up_owner = NULL
  FROM person_match m
 WHERE a.follow_up_owner = m.name AND a.follow_up_owner_user_id IS NULL AND m.user_id IS NOT NULL;

COMMIT;
