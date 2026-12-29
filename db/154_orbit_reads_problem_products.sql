-- =============================================================================
-- 154_orbit_reads_problem_products.sql (issue #682). Safe to run more than once.
--   ORBIT's "Case drivers" knows a case's product only through the problem it's linked to (db/096), so ORBIT reads
--   problems and their case links. Read only: problems are still changed in Sync.
-- =============================================================================

BEGIN;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT ON samsync.problems, samsync.problem_cases TO role_orbit_api;
    END IF;
END $$;

COMMIT;
