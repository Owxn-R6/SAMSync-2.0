-- =============================================================================
-- 145_orbit_indicators_snow_slm.sql
-- Extends ORBIT's read-only indicator views (originally db/060_orbit_owned_tables.sql)
-- so Sync displays ORBIT's latest score and daily trend for both Snow Atlas
-- ('SnowAtlas') and modernised Snow License Manager ('SnowSLM') readings.
-- Safe to run more than once. Keeps the exact same column order and types.
-- =============================================================================

BEGIN;

CREATE OR REPLACE VIEW orbit.account_indicators AS
WITH latest AS (
    SELECT DISTINCT ON (m.account_id) m.account_id, m.health_json AS h
      FROM orbit.account_metrics_daily m
     WHERE m.source_platform IN ('SnowAtlas', 'SnowSLM')
       AND jsonb_typeof(m.health_json) = 'object'
     ORDER BY m.account_id, m.metric_date DESC, COALESCE(m.health_json ->> 'checkedAt', '') DESC
)
SELECT
    a.name                                                   AS customer_name,
    CASE WHEN jsonb_typeof(h -> 'score') = 'number' THEN (h ->> 'score')::numeric::int END             AS health_score,
    h ->> 'band'                                             AS health_band,
    h ->> 'checkedAt'                                        AS health_checked_at,
    CASE WHEN jsonb_typeof(h -> 'trend') = 'number' THEN (h ->> 'trend')::numeric::int END             AS health_trend,
    COALESCE(h -> 'capped' = 'true'::jsonb, false)          AS health_capped,
    CASE WHEN jsonb_typeof(h -> 'target') = 'number' THEN (h ->> 'target')::numeric::int END           AS health_target,
    CASE WHEN jsonb_typeof(h -> 'reportingPct') = 'number' THEN (h ->> 'reportingPct')::numeric END    AS health_reporting_pct,
    h -> 'fixes' -> 0 ->> 'text'                             AS health_top_fix,
    s.target_pct                                             AS own_target,
    -- ORBIT doesn't save an engagement reading yet
    NULL::int                                                AS engagement_score,
    NULL::text                                               AS engagement_band,
    NULL::text                                               AS engagement_checked_at,
    a.id                                                     AS account_id
FROM latest l
JOIN shared.accounts a ON a.id = l.account_id
LEFT JOIN orbit.account_settings s ON s.account_id = l.account_id;

COMMENT ON VIEW orbit.account_indicators IS
    'ORBIT''s latest technical health per account (SnowAtlas and SnowSLM), for Sync''s account and Estate Health screens. Read-only summary of orbit.account_metrics_daily and orbit.account_settings (db/145).';

CREATE OR REPLACE VIEW orbit.account_score_history AS
SELECT
    a.name                                       AS customer_name,
    to_char(m.metric_date, 'YYYY-MM-DD')         AS score_date,
    round(m.tech_health_score)::int              AS score,
    m.account_id                                 AS account_id
FROM orbit.account_metrics_daily m
JOIN shared.accounts a ON a.id = m.account_id
WHERE m.source_platform IN ('SnowAtlas', 'SnowSLM')
  AND m.tech_health_score IS NOT NULL;

COMMENT ON VIEW orbit.account_score_history IS
    'ORBIT''s daily health score per account (SnowAtlas and SnowSLM), for Sync''s trend line. Read-only (db/145).';

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT ON orbit.account_indicators, orbit.account_score_history TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT ON orbit.account_indicators, orbit.account_score_history TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON orbit.account_indicators, orbit.account_score_history TO role_bi_ro;
    END IF;
END $$;

COMMIT;
