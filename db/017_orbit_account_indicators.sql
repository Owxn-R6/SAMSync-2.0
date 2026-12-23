-- =============================================================================
-- 017_orbit_account_indicators.sql
-- Lets SAMSync's account screen show ORBIT's technical health and engagement
-- for a customer, read straight from what ORBIT has saved. SAMSync never works
-- a score out itself.
--
-- ORBIT keeps its shared work as one JSON document in orbit.configurations
-- (config_key 'orbit.workspace', see orbit/src/Orbit.Web/PostgresWork.cs).
-- Inside it, data.health[<customer name>] is the last technical health reading
-- (TechHealth.Score in orbit/src/Orbit.Core/TechHealth.cs), data.rules[<name>]
-- a customer's own check-in target, and data.engagement[<name>] is where an
-- engagement reading goes once ORBIT saves one (it doesn't yet, so that column
-- is empty for now).
--
-- The view only passes on the few summary fields SAMSync shows. The rest of
-- the document (connections, people, history) stays out of SAMSync's reach:
-- role_samsync_api can read this view, not orbit.configurations.
--
-- KEEP IN STEP with the field names in TechHealth.Score's answer and with
-- OrbitIndicatorReader in backend/SamSyncOrbit.SharedData.
-- Safe to run multiple times (idempotent).
-- =============================================================================

BEGIN;

-- Dropped first: db/060 adds account_id to this view, and CREATE OR REPLACE cannot drop a column on a re-run. 060 puts it back.
DROP VIEW IF EXISTS orbit.account_indicators;
CREATE VIEW orbit.account_indicators AS
WITH work AS (
    SELECT c.value_json -> 'work' -> 'data' AS d
    FROM orbit.configurations c
    WHERE c.config_key = 'orbit.workspace' AND c.environment_stage = 'Production'
),
names AS (
    SELECT w.d, k.name
    FROM work w
    CROSS JOIN LATERAL (
        SELECT jsonb_object_keys(CASE WHEN jsonb_typeof(w.d -> 'health') = 'object' THEN w.d -> 'health' ELSE '{}'::jsonb END)
        UNION
        SELECT jsonb_object_keys(CASE WHEN jsonb_typeof(w.d -> 'engagement') = 'object' THEN w.d -> 'engagement' ELSE '{}'::jsonb END)
    ) AS k(name)
)
SELECT
    n.name                                                   AS customer_name,
    -- Technical health, as ORBIT last read it
    CASE WHEN jsonb_typeof(h -> 'score') = 'number' THEN (h ->> 'score')::numeric::int END             AS health_score,
    h ->> 'band'                                             AS health_band,
    h ->> 'checkedAt'                                        AS health_checked_at,
    CASE WHEN jsonb_typeof(h -> 'trend') = 'number' THEN (h ->> 'trend')::numeric::int END             AS health_trend,
    COALESCE(h -> 'capped' = 'true'::jsonb, false)          AS health_capped,
    CASE WHEN jsonb_typeof(h -> 'target') = 'number' THEN (h ->> 'target')::numeric::int END           AS health_target,
    CASE WHEN jsonb_typeof(h -> 'reportingPct') = 'number' THEN (h ->> 'reportingPct')::numeric END    AS health_reporting_pct,
    h -> 'fixes' -> 0 ->> 'text'                             AS health_top_fix,
    -- The customer's own check-in target, when SAM Technical has set one in ORBIT
    CASE WHEN jsonb_typeof(r -> 'target') = 'number' THEN (r ->> 'target')::numeric::int END           AS own_target,
    -- Engagement, once ORBIT saves a reading
    CASE WHEN jsonb_typeof(e -> 'score') = 'number' THEN (e ->> 'score')::numeric::int END             AS engagement_score,
    e ->> 'band'                                             AS engagement_band,
    e ->> 'checkedAt'                                        AS engagement_checked_at
FROM names n
CROSS JOIN LATERAL (SELECT
    CASE WHEN jsonb_typeof(n.d -> 'health' -> n.name) = 'object' THEN n.d -> 'health' -> n.name END AS h,
    CASE WHEN jsonb_typeof(n.d -> 'rules' -> n.name) = 'object' THEN n.d -> 'rules' -> n.name END AS r,
    CASE WHEN jsonb_typeof(n.d -> 'engagement' -> n.name) = 'object' THEN n.d -> 'engagement' -> n.name END AS e
) AS x;

COMMENT ON VIEW orbit.account_indicators IS
    'ORBIT''s technical health and engagement per customer name, for SAMSync''s account screen. Read-only summary of orbit.configurations.';

-- The view runs with its owner's rights, so SAMSync only needs the view itself
GRANT USAGE ON SCHEMA orbit TO role_samsync_api;
GRANT SELECT ON orbit.account_indicators TO role_samsync_api, role_orbit_api, role_bi_ro;

COMMIT;
