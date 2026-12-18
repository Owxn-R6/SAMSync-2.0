-- =============================================================================
-- 030_orbit_reads_hot_customers.sql
-- ORBIT shows which customers SAMSync has made HOT (orbit/src/Orbit.Web/SamSyncCustomers.cs).
-- The HOT flag and level are on samsync.account_profiles, which ORBIT can already read (018).
-- Since when and why are on samsync.hot_customer_periods (028, 029): this gives role_orbit_api SELECT on it.
-- ORBIT only reads it. It can't change who is HOT, and nothing else in samsync is opened up.
-- Safe to run multiple times (idempotent).
-- =============================================================================

BEGIN;

GRANT USAGE ON SCHEMA samsync TO role_orbit_api;
GRANT SELECT ON samsync.hot_customer_periods TO role_orbit_api;

COMMIT;