-- =============================================================================
-- 058_drop_orbit_own_customer_tables.sql (issue #24). Safe to run multiple times. Needs 056.
--   ORBIT keeps no customers, contacts or cases of its own: next to SAMSync they're only in the shared tables (owner decision, 23 Dec).
--   ORBIT never had database tables for them. Its copy is the cust, am, svc, align and raised parts of its saved work
--   (orbit.configurations 'orbit.workspace', under work -> data). This takes those out, but ONLY when every entry in them has
--   its match in the shared tables: the same check as db/ops/orbit-shared-data-check.sql, where every row must be 'same' or
--   'not_shared' and there must be no practice cases. Otherwise it says so (RAISE NOTICE), takes nothing out, and leaves it
--   for the owner: run the check script to see which entries, put them right in SAMSync, and run this again.
--   It also moves the saved work's version on, so an ORBIT that's running reads it again rather than saving its old copy back.
-- =============================================================================

BEGIN;

-- KEEP IN STEP with db/ops/orbit-shared-data-check.sql (the same query)
CREATE TEMP VIEW orbit_check_058 AS
WITH e AS (
    SELECT s.store, x.key AS customer, x.value AS v
      FROM orbit.configurations c
     CROSS JOIN LATERAL (VALUES ('cust'), ('am'), ('svc'), ('align'), ('raised')) s(store)
     CROSS JOIN LATERAL jsonb_each(CASE WHEN jsonb_typeof(c.value_json -> 'work' -> 'data' -> s.store) = 'object'
                                        THEN c.value_json -> 'work' -> 'data' -> s.store ELSE '{}'::jsonb END) x
     WHERE c.config_key = 'orbit.workspace' AND c.environment_stage = 'Production'
),
-- One row per thing ORBIT says: svc gives two, one per contact
said AS (
    SELECT store, customer, 'customer' AS field, NULL::text AS orbit_value FROM e WHERE store = 'cust'
    UNION ALL SELECT store, customer, 'account_manager', btrim(v #>> '{}') FROM e WHERE store = 'am' AND jsonb_typeof(v) = 'string'
    -- the one typed when the customer was added, unless there's an override
    UNION ALL SELECT store, customer, 'account_manager', btrim(v ->> 'am') FROM e WHERE store = 'cust' AND COALESCE(btrim(v ->> 'am'), '') <> ''
                                                                              AND NOT EXISTS (SELECT 1 FROM e o WHERE o.store = 'am' AND o.customer = e.customer)
    UNION ALL SELECT store, customer, 'managed', (v ->> 'intel' = 'true')::text FROM e WHERE store = 'svc'
    UNION ALL SELECT store, customer, 'intel', CASE WHEN v ->> 'intel' = 'true' THEN btrim(v ->> 'intelName') END FROM e WHERE store = 'svc'
    UNION ALL SELECT store, customer, 'cjt', CASE WHEN v ->> 'cjt' = 'true' THEN btrim(v ->> 'cjtName') END FROM e WHERE store = 'svc'
    UNION ALL SELECT store, customer, 'consultant', btrim(v #>> '{}') FROM e WHERE store = 'align' AND jsonb_typeof(v) = 'string'
    UNION ALL SELECT store, customer, 'case', NULL FROM e WHERE store = 'raised'
),
r AS (
    SELECT d.*,
           (SELECT count(*) FROM shared.accounts a WHERE a.name = d.customer AND a.archived_at IS NULL) AS accounts,
           (SELECT a.id FROM shared.accounts a WHERE a.name = d.customer AND a.archived_at IS NULL LIMIT 1) AS account_id
      FROM said d
),
x AS (
    SELECT r.*,
           CASE r.field
               WHEN 'account_manager' THEN (SELECT NULLIF(btrim(a.account_manager), '') FROM shared.accounts a WHERE a.id = r.account_id)
               WHEN 'managed' THEN COALESCE((SELECT p.is_managed_service::text FROM samsync.account_profiles p WHERE p.account_id = r.account_id), 'false')
               WHEN 'intel' THEN (SELECT COALESCE(l.display_name, u.full_name) FROM samsync.account_profiles p
                                    LEFT JOIN samsync.lookup_catalog l ON l.id = p.intel_analyst_lookup_id
                                    LEFT JOIN shared.users u ON u.id = p.intel_analyst_user_id WHERE p.account_id = r.account_id)
               -- read through to_jsonb so this still runs before db/056 has added the column
               WHEN 'cjt' THEN (SELECT u.full_name FROM samsync.account_profiles p JOIN shared.users u ON u.id::text = to_jsonb(p) ->> 'cjt_contact_user_id' WHERE p.account_id = r.account_id)
               WHEN 'consultant' THEN (SELECT u.full_name FROM samsync.consultancy_projects p LEFT JOIN shared.users u ON u.id = p.consultant_user_id
                                        WHERE p.account_id = r.account_id AND p.archived_at IS NULL
                                          AND lower(p.status_code) NOT IN ('completed', 'closed', 'cancelled', 'canceled', 'signed off')
                                        ORDER BY p.consultant_user_id IS NOT NULL DESC, p.created_at DESC LIMIT 1)
           END AS shared_value,
           CASE r.field
               WHEN 'intel' THEN (SELECT count(*) FROM samsync.lookup_catalog l WHERE l.category = 'IntelligenceAnalyst' AND l.is_active AND l.display_name = r.orbit_value)
               WHEN 'cjt' THEN (SELECT count(*) FROM shared.users u WHERE u.is_active AND u.archived_at IS NULL AND u.full_name = r.orbit_value)
               WHEN 'consultant' THEN (SELECT count(*) FROM shared.users u WHERE u.is_active AND u.archived_at IS NULL AND u.full_name = r.orbit_value)
           END AS people,
           r.field = 'consultant' AND NOT EXISTS (SELECT 1 FROM samsync.consultancy_projects p WHERE p.account_id = r.account_id AND p.archived_at IS NULL
                                                    AND lower(p.status_code) NOT IN ('completed', 'closed', 'cancelled', 'canceled', 'signed off')) AS no_project
      FROM r
),
checked AS (
    SELECT store, customer, field, orbit_value, shared_value,
           CASE
               WHEN field = 'case' THEN 'practice_case'
               WHEN field <> 'customer' AND COALESCE(orbit_value, '') = '' THEN 'not_shared'
               WHEN accounts = 0 THEN 'no_account'
               WHEN accounts > 1 THEN 'two_accounts'
               WHEN field = 'customer' THEN 'same'
               WHEN shared_value = orbit_value THEN 'same'
               WHEN field = 'managed' THEN CASE WHEN orbit_value = 'true' THEN 'would_copy' ELSE 'differs' END
               WHEN no_project THEN 'no_project'
               WHEN people = 0 THEN 'no_person'
               WHEN people > 1 THEN 'two_people'
               WHEN shared_value IS NULL THEN 'would_copy'
               ELSE 'differs'
           END AS status
      FROM x
)
SELECT * FROM checked;

DO $$
DECLARE
    v_entries integer;
    v_unmatched integer;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM orbit.configurations
                    WHERE config_key = 'orbit.workspace' AND environment_stage = 'Production'
                      AND value_json -> 'work' -> 'data' ?| ARRAY['cust', 'am', 'svc', 'align', 'raised']) THEN
        RAISE NOTICE '058: ORBIT has no customers, contacts or cases of its own. Nothing to do.';
        RETURN;
    END IF;

    SELECT count(*), count(*) FILTER (WHERE status NOT IN ('same', 'not_shared')) INTO v_entries, v_unmatched FROM orbit_check_058;
    IF v_unmatched > 0 THEN
        RAISE NOTICE '058: % of % entries in ORBIT''s saved work have no match in the shared tables, so nothing was taken out. Run db/ops/orbit-shared-data-check.sql to see them.', v_unmatched, v_entries;
        RETURN;
    END IF;

    UPDATE orbit.configurations
       SET value_json = jsonb_set(value_json #- '{work,data,cust}' #- '{work,data,am}' #- '{work,data,svc}' #- '{work,data,align}' #- '{work,data,raised}',
                                  '{save}', to_jsonb(COALESCE((value_json ->> 'save')::bigint, 0) + 1)),
           updated_at = now()
     WHERE config_key = 'orbit.workspace' AND environment_stage = 'Production';
    RAISE NOTICE '058: all % entries matched the shared tables. ORBIT''s own copy was taken out.', v_entries;
END $$;

DROP VIEW orbit_check_058;

COMMIT;
