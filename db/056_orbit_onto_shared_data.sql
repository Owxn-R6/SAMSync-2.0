-- =============================================================================
-- 056_orbit_onto_shared_data.sql (issue #24). Safe to run multiple times. Run before the new ORBIT.
--   ORBIT's customers and their Softcat people move onto the tables SAMSync uses, so they're entered once for both:
--   - shared.accounts.account_manager_set_locally_at: set when someone edits the account manager in ORBIT or SAMSync.
--     From then on the ServiceNow sync leaves that customer's account manager alone (owner decision, 22 Dec).
--   - samsync.account_profiles.cjt_contact_user_id: the Customer Journey contact, which had no home in SAMSync.
--   - Copies what ORBIT holds in orbit.configurations ('orbit.workspace', under work -> data) into EMPTY fields only:
--       cust   customers added in ORBIT       -> shared.accounts (only when no customer of that name exists)
--       am     account manager (or cust.am)   -> shared.accounts.account_manager
--       svc    Intelligence service ticked    -> samsync.account_profiles.is_managed_service (false counts as empty)
--       svc    Intelligence contact           -> samsync.account_profiles.intel_analyst_lookup_id (SAMSync's
--                                                 IntelligenceAnalyst list, the field SAMSync's own page uses)
--       svc    CJT contact                    -> samsync.account_profiles.cjt_contact_user_id
--       align  aligned consultant             -> consultant of the customer's open SAMSync project
--     A customer name must match exactly one active account and a person's name exactly one entry, or it is left
--     for db/ops/orbit-shared-data-check.sql to report. Cases (data.raised) are never copied: they are practice data.
--   - Nothing is deleted from ORBIT's saved work, which is the way back. db/058 takes it out once everything matches.
--   - Grants role_orbit_api the column rights ORBIT now writes with.
-- =============================================================================

BEGIN;

ALTER TABLE shared.accounts ADD COLUMN IF NOT EXISTS account_manager_set_locally_at timestamptz;
ALTER TABLE samsync.account_profiles ADD COLUMN IF NOT EXISTS cjt_contact_user_id uuid REFERENCES shared.users(id);

-- Every saved entry ORBIT keeps per customer, one row each. A store that isn't an object reads as empty
CREATE TEMP VIEW orbit_entries_056 AS
SELECT s.store, x.key AS customer, x.value AS v
  FROM orbit.configurations c
 CROSS JOIN LATERAL (VALUES ('cust'), ('am'), ('svc'), ('align')) s(store)
 CROSS JOIN LATERAL jsonb_each(CASE WHEN jsonb_typeof(c.value_json -> 'work' -> 'data' -> s.store) = 'object'
                                    THEN c.value_json -> 'work' -> 'data' -> s.store ELSE '{}'::jsonb END) x
 WHERE c.config_key = 'orbit.workspace' AND c.environment_stage = 'Production' AND btrim(x.key) <> '';

-- Entries whose customer is exactly one active account. A view, so customers inserted below are seen by the later steps
CREATE TEMP VIEW orbit_matched_056 AS
SELECT e.store, e.customer, e.v, a.id AS account_id
  FROM orbit_entries_056 e
  JOIN shared.accounts a ON a.name = e.customer AND a.archived_at IS NULL
 WHERE (SELECT count(*) FROM shared.accounts b WHERE b.name = e.customer AND b.archived_at IS NULL) = 1;

-- Customers added in ORBIT that SAMSync doesn't have yet
INSERT INTO shared.accounts (name, servicenow_account_id)
SELECT e.customer, NULLIF(btrim(e.v -> 'sn' ->> 'sys'), '')
  FROM orbit_entries_056 e
 WHERE e.store = 'cust' AND jsonb_typeof(e.v) = 'object'
   AND NOT EXISTS (SELECT 1 FROM shared.accounts a WHERE a.name = e.customer AND a.archived_at IS NULL);

-- Account manager: ORBIT's override first, then the one typed when the customer was added
UPDATE shared.accounts a
   SET account_manager = btrim(m.v #>> '{}'), account_manager_set_locally_at = now(), updated_at = now()
  FROM orbit_matched_056 m
 WHERE m.store = 'am' AND m.account_id = a.id AND jsonb_typeof(m.v) = 'string' AND btrim(m.v #>> '{}') <> ''
   AND COALESCE(btrim(a.account_manager), '') = '';
UPDATE shared.accounts a
   SET account_manager = btrim(m.v ->> 'am'), account_manager_set_locally_at = now(), updated_at = now()
  FROM orbit_matched_056 m
 WHERE m.store = 'cust' AND m.account_id = a.id AND jsonb_typeof(m.v) = 'object' AND COALESCE(btrim(m.v ->> 'am'), '') <> ''
   AND COALESCE(btrim(a.account_manager), '') = '';

-- The two contacts, each only when it names exactly one active person
CREATE TEMP VIEW orbit_contacts_056 AS
SELECT m.account_id, m.v ->> 'intel' = 'true' AS managed,
       CASE WHEN m.v ->> 'intel' = 'true' THEN
           (SELECT min(l.id::text)::uuid FROM samsync.lookup_catalog l
             WHERE l.category = 'IntelligenceAnalyst' AND l.is_active AND l.display_name = btrim(m.v ->> 'intelName') HAVING count(*) = 1) END AS intel_lookup_id,
       CASE WHEN m.v ->> 'cjt' = 'true' THEN
           (SELECT min(u.id::text)::uuid FROM shared.users u
             WHERE u.is_active AND u.archived_at IS NULL AND u.full_name = btrim(m.v ->> 'cjtName') HAVING count(*) = 1) END AS cjt_user_id
  FROM orbit_matched_056 m
 WHERE m.store = 'svc' AND jsonb_typeof(m.v) = 'object';

INSERT INTO samsync.account_profiles (account_id)
SELECT k.account_id FROM orbit_contacts_056 k
 WHERE k.managed OR k.intel_lookup_id IS NOT NULL OR k.cjt_user_id IS NOT NULL
ON CONFLICT (account_id) DO NOTHING;

UPDATE samsync.account_profiles p
   SET is_managed_service = true, updated_at = now()
  FROM orbit_contacts_056 k
 WHERE p.account_id = k.account_id AND k.managed AND NOT p.is_managed_service;
UPDATE samsync.account_profiles p
   SET intel_analyst_lookup_id = k.intel_lookup_id, updated_at = now()
  FROM orbit_contacts_056 k
 WHERE p.account_id = k.account_id AND k.intel_lookup_id IS NOT NULL
   AND p.intel_analyst_lookup_id IS NULL AND p.intel_analyst_user_id IS NULL;
UPDATE samsync.account_profiles p
   SET cjt_contact_user_id = k.cjt_user_id, updated_at = now()
  FROM orbit_contacts_056 k
 WHERE p.account_id = k.account_id AND k.cjt_user_id IS NOT NULL AND p.cjt_contact_user_id IS NULL;

-- Aligned consultant: the project ORBIT shows (newest open one, those with a consultant first), only when it has nobody yet.
-- KEEP IN STEP with ssProject in orbit/web/northstar/pages/customer/services-and-people.js and Align in orbit/src/Orbit.Web/PostgresWork.cs
UPDATE samsync.consultancy_projects cp
   SET consultant_user_id = x.user_id, updated_at = now()
  FROM (SELECT (SELECT p.id FROM samsync.consultancy_projects p
                 WHERE p.account_id = m.account_id AND p.archived_at IS NULL
                   AND lower(p.status_code) NOT IN ('completed', 'closed', 'cancelled', 'canceled', 'signed off')
                 ORDER BY p.consultant_user_id IS NOT NULL DESC, p.created_at DESC LIMIT 1) AS project_id,
               (SELECT min(u.id::text)::uuid FROM shared.users u
                 WHERE u.is_active AND u.archived_at IS NULL AND u.full_name = btrim(m.v #>> '{}') HAVING count(*) = 1) AS user_id
          FROM orbit_matched_056 m
         WHERE m.store = 'align' AND jsonb_typeof(m.v) = 'string') x
 WHERE cp.id = x.project_id AND x.user_id IS NOT NULL AND cp.consultant_user_id IS NULL;

DROP VIEW orbit_contacts_056, orbit_matched_056, orbit_entries_056;

-- What ORBIT writes with. Columns only, so it can't change anything else about a customer
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT USAGE ON SCHEMA shared, samsync TO role_orbit_api;
        GRANT SELECT ON shared.accounts, shared.users, samsync.account_profiles, samsync.lookup_catalog, samsync.consultancy_projects TO role_orbit_api;
        GRANT INSERT (name, servicenow_account_id, created_by_user_id, updated_by_user_id) ON shared.accounts TO role_orbit_api;
        GRANT UPDATE (account_manager, account_manager_set_locally_at, updated_at, updated_by_user_id) ON shared.accounts TO role_orbit_api;
        GRANT INSERT (account_id, created_by_user_id, updated_by_user_id) ON samsync.account_profiles TO role_orbit_api;
        GRANT UPDATE (is_managed_service, intel_analyst_lookup_id, intel_analyst_user_id, cjt_contact_user_id, updated_at, updated_by_user_id) ON samsync.account_profiles TO role_orbit_api;
        GRANT UPDATE (consultant_user_id, updated_at, updated_by_user_id) ON samsync.consultancy_projects TO role_orbit_api;
    END IF;
END $$;

COMMIT;
