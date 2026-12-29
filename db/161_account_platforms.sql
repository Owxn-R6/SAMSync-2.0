-- 161_account_platforms.sql
-- Owner (29 Dec): a customer can have several platforms, each with its own location, one of them main (e.g. Snow Atlas in
-- UK South as main, and Dex). The main one stays in account_profiles' two platform columns, so every writer and reader of
-- those keeps working; a trigger copies it here as the is_main row. The other platforms are only here.
-- Safe to run more than once. Run before the new code.
BEGIN;

CREATE TABLE IF NOT EXISTS samsync.account_platforms (
    id          uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id  uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    platform    text        NOT NULL CHECK (btrim(platform) <> ''),
    location    text,
    is_main     boolean     NOT NULL DEFAULT false,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_account_platforms ON samsync.account_platforms (account_id, platform, (coalesce(location, '')));
CREATE UNIQUE INDEX IF NOT EXISTS uq_account_platforms_main ON samsync.account_platforms (account_id) WHERE is_main;

-- SECURITY DEFINER: whoever may set the profile's platform columns needs no grant of their own for the copy
CREATE OR REPLACE FUNCTION samsync.account_profiles_main_platform() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, samsync AS $$
DECLARE
    main_platform text;
    main_location text;
BEGIN
    SELECT display_name INTO main_platform FROM samsync.lookup_catalog WHERE id = NEW.platform_lookup_id;
    SELECT display_name INTO main_location FROM samsync.lookup_catalog WHERE id = NEW.platform_location_lookup_id;
    -- the old main goes, and so does another row that is now the main one
    DELETE FROM samsync.account_platforms
     WHERE account_id = NEW.account_id
       AND (is_main OR (platform = main_platform AND coalesce(location, '') = coalesce(main_location, '')));
    IF main_platform IS NOT NULL THEN
        INSERT INTO samsync.account_platforms (account_id, platform, location, is_main)
        VALUES (NEW.account_id, main_platform, main_location, true);
    END IF;
    RETURN NULL;
END $$;

DROP TRIGGER IF EXISTS account_profiles_main_platform_added ON samsync.account_profiles;
CREATE TRIGGER account_profiles_main_platform_added AFTER INSERT ON samsync.account_profiles
    FOR EACH ROW EXECUTE FUNCTION samsync.account_profiles_main_platform();
DROP TRIGGER IF EXISTS account_profiles_main_platform_changed ON samsync.account_profiles;
CREATE TRIGGER account_profiles_main_platform_changed AFTER UPDATE OF platform_lookup_id, platform_location_lookup_id ON samsync.account_profiles
    FOR EACH ROW WHEN (OLD.platform_lookup_id IS DISTINCT FROM NEW.platform_lookup_id
        OR OLD.platform_location_lookup_id IS DISTINCT FROM NEW.platform_location_lookup_id)
    EXECUTE FUNCTION samsync.account_profiles_main_platform();

-- Every customer's platform today becomes their main one
INSERT INTO samsync.account_platforms (account_id, platform, location, is_main)
SELECT p.account_id, pl.display_name, loc.display_name, true
  FROM samsync.account_profiles p
  JOIN samsync.lookup_catalog pl ON pl.id = p.platform_lookup_id
  LEFT JOIN samsync.lookup_catalog loc ON loc.id = p.platform_location_lookup_id
ON CONFLICT DO NOTHING;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.account_platforms TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.account_platforms TO role_admin_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT ON samsync.account_platforms TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT ON samsync.account_platforms TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.account_platforms TO role_bi_ro;
    END IF;
END $$;

COMMIT;
