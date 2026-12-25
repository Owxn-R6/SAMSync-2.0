-- =============================================================================
-- 108_itxm_specialists.sql (issue #535). Safe to run more than once.
-- ITXM specialists aren't necessarily Sync users, so ITXM Specialist becomes a typed name, like the account manager (db/099),
-- not a user id (owner decision, 25 Dec). SAM Support, Intelligence Analyst, L3 Escalation and CJT contact stay users.
--   - samsync.account_profiles.itxm_specialist: the name. The old itxm_specialist_user_id / _lookup_id columns stay for now;
--     the apps clear them whenever they set the name, so a re-run's backfill never brings back a name someone cleared.
--   - samsync.itxm_specialists: the names in use on customers that aren't archived, each in its most used spelling, for the
--     type-ahead. A view, so a name drops off by itself when no customer uses it any more.
--   - A trigger on account_profiles, so every write path (Sync, imports, rules) collapses spaces and, when a customer is given a
--     different name, uses the spelling already listed for it. Changing only the case of a customer's own name keeps it.
--   - Backfill: each customer's current ITXM person (the user's name, else the old list's name) copied into the name.
-- =============================================================================

BEGIN;

ALTER TABLE samsync.account_profiles ADD COLUMN IF NOT EXISTS itxm_specialist text;

CREATE INDEX IF NOT EXISTS ix_account_profiles_itxm_specialist_key ON samsync.account_profiles (lower(itxm_specialist))
    WHERE itxm_specialist IS NOT NULL;

CREATE OR REPLACE VIEW samsync.itxm_specialists AS
SELECT DISTINCT ON (t.name_key) t.name_key, t.name
  FROM (SELECT lower(p.itxm_specialist) AS name_key, p.itxm_specialist AS name, count(*) AS uses
          FROM samsync.account_profiles p
          JOIN shared.accounts a ON a.id = p.account_id AND a.archived_at IS NULL
         WHERE p.itxm_specialist IS NOT NULL AND p.archived_at IS NULL
         GROUP BY p.itxm_specialist) t
 ORDER BY t.name_key, t.uses DESC, t.name;

CREATE OR REPLACE FUNCTION samsync.account_profiles_tidy_itxm_specialist() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER
SET search_path = pg_catalog
AS $$
BEGIN
    NEW.itxm_specialist := shared.tidy_account_manager(NEW.itxm_specialist);
    IF NEW.itxm_specialist IS NOT NULL AND (TG_OP = 'INSERT' OR lower(OLD.itxm_specialist) IS DISTINCT FROM lower(NEW.itxm_specialist)) THEN
        NEW.itxm_specialist := COALESCE((SELECT s.name FROM samsync.itxm_specialists s WHERE s.name_key = lower(NEW.itxm_specialist)),
                                        NEW.itxm_specialist);
    END IF;
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS account_profiles_tidy_itxm_specialist ON samsync.account_profiles;
CREATE TRIGGER account_profiles_tidy_itxm_specialist BEFORE INSERT OR UPDATE OF itxm_specialist ON samsync.account_profiles
    FOR EACH ROW EXECUTE FUNCTION samsync.account_profiles_tidy_itxm_specialist();

-- The same person the apps showed before: the user's name first, else the old list's (PersonName in the Sync API)
UPDATE samsync.account_profiles p
   SET itxm_specialist = COALESCE((SELECT u.full_name FROM shared.users u WHERE u.id = p.itxm_specialist_user_id),
                                  (SELECT l.display_name FROM samsync.lookup_catalog l WHERE l.id = p.itxm_specialist_lookup_id))
 WHERE p.itxm_specialist IS NULL AND (p.itxm_specialist_user_id IS NOT NULL OR p.itxm_specialist_lookup_id IS NOT NULL);

-- Explicit, though most are covered by table grants already: live has drifted from db/ before (#530)
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT ON samsync.itxm_specialists TO role_samsync_api;
        GRANT SELECT (itxm_specialist), INSERT (itxm_specialist),
              UPDATE (itxm_specialist, itxm_specialist_user_id, itxm_specialist_lookup_id) ON samsync.account_profiles TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT (itxm_specialist) ON samsync.account_profiles TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        -- The customers import (#487) reads the name. Its profile writes need a wider grant than this script's (reported
        -- separately), and 107 keeps the old lookup columns read-only for the admin console on live
        GRANT SELECT ON samsync.itxm_specialists TO role_admin_api;
        GRANT SELECT (itxm_specialist) ON samsync.account_profiles TO role_admin_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT (itxm_specialist) ON samsync.account_profiles TO role_auto_engine;
    END IF;
END $$;

COMMIT;
