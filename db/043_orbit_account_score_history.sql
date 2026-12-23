-- =============================================================================
-- 043_orbit_account_score_history.sql
-- Issue #172: lets SAMSync draw the trend of ORBIT's health score. ORBIT already keeps one score per customer
-- per day for a year, in value_json.work.history[<customer name>] = [{ "d": "yyyy-MM-dd", "s": score }]
-- (Trend in orbit/src/Orbit.Core/OrbitStore.cs). This view passes on those figures only; nothing is worked out.
--
-- A view of its own, not a column on orbit.account_indicators (db/017), so running 017 again still works.
-- KEEP IN STEP with that history layout and with OrbitIndicatorReader in backend/SamSyncOrbit.SharedData.
-- Safe to run multiple times (idempotent).
-- =============================================================================

BEGIN;

-- Dropped first: db/060 adds account_id to this view, and CREATE OR REPLACE cannot drop a column on a re-run. 060 puts it back.
DROP VIEW IF EXISTS orbit.account_score_history;
CREATE VIEW orbit.account_score_history AS
SELECT
    k.key                          AS customer_name,
    d.value ->> 'd'                AS score_date,
    (d.value ->> 's')::numeric::int AS score
FROM orbit.configurations c
CROSS JOIN LATERAL jsonb_each(CASE WHEN jsonb_typeof(c.value_json -> 'work' -> 'history') = 'object' THEN c.value_json -> 'work' -> 'history' ELSE '{}'::jsonb END) AS k
CROSS JOIN LATERAL jsonb_array_elements(CASE WHEN jsonb_typeof(k.value) = 'array' THEN k.value ELSE '[]'::jsonb END) AS d
WHERE c.config_key = 'orbit.workspace' AND c.environment_stage = 'Production'
  AND jsonb_typeof(d.value -> 's') = 'number' AND d.value ->> 'd' ~ '^\d{4}-\d{2}-\d{2}$';

COMMENT ON VIEW orbit.account_score_history IS
    'ORBIT''s saved daily health score per customer name, for SAMSync''s trend line. Read-only.';

GRANT SELECT ON orbit.account_score_history TO role_samsync_api, role_orbit_api, role_bi_ro;

COMMIT;
