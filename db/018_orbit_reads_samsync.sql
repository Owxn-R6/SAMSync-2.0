-- =============================================================================
-- 018_orbit_reads_samsync.sql
-- ORBIT reads SAMSync's customers every 5 minutes (orbit/src/Orbit.Web/SamSyncCustomers.cs).
-- Besides shared.*, it reads three samsync tables, and only reads them:
--   account_profiles      customer type, devices, and the Intelligence / SAM support / L3 / ITXM people
--   consultancy_projects  each project and its consultant, for the aligned consultant
--   lookup_catalog        the names behind those lookups (platform, people lists from 016)
-- This gives role_orbit_api SELECT on just those three, so ORBIT can do that with a login of its own.
-- It can't change SAMSync's data, and nothing else in samsync is opened up.
-- Safe to run multiple times (idempotent).
-- =============================================================================

BEGIN;

GRANT USAGE ON SCHEMA samsync TO role_orbit_api;
GRANT SELECT ON samsync.account_profiles, samsync.consultancy_projects, samsync.lookup_catalog TO role_orbit_api;

COMMIT;
