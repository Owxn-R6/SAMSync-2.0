-- 165_orbit_saves_platforms.sql
-- A customer's platforms can be several (db/161). ORBIT saves them, so it needs to add and take off rows and to move the main one,
-- which lives in account_profiles' two platform columns (the db/161 trigger copies it to the list).
-- Safe to run more than once. Run before the new code.
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT INSERT (account_id, platform), DELETE ON samsync.account_platforms TO role_orbit_api;
        GRANT UPDATE (platform_lookup_id, platform_location_lookup_id) ON samsync.account_profiles TO role_orbit_api;
    END IF;
END $$;
