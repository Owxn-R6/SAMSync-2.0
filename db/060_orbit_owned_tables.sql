-- =============================================================================
-- 060_orbit_owned_tables.sql (issue #24, ORBIT audit F1). Safe to run multiple times. Run after db/056.
--   What ORBIT keeps for itself moves out of its one JSON document (orbit.configurations 'orbit.workspace')
--   into tables keyed by shared.accounts.id, so renaming a customer in SAMSync no longer loses it:
--   - orbit.account_settings + target_pct, reporting_days (blob data.rules) and logo_png (blob data.logos)
--   - orbit.intel_service: SAM Intelligence's month per customer (blob data.service, checked by IsService in OrbitStore.cs)
--   - orbit.account_metrics_daily + health_json: ORBIT's latest health reading for that day (blob data.health).
--     A column of ORBIT's own, because the connector pipeline rewrites breakdown_json on every sync.
--     tech_health_score holds the day's score before any customer target (blob history), as db/043 did.
--   - Copies the blob into EMPTY fields only. A customer name must match exactly one active account (as db/056),
--     or it is left. Nothing is deleted from the blob, which is the way back.
--   - orbit.account_indicators (db/017) and orbit.account_score_history (db/043) read the tables instead of the
--     blob, and gain an account_id column. customer_name stays, so older readers still work.
-- KEEP IN STEP with OrbitIndicatorReader in backend/SamSyncOrbit.SharedData.
-- =============================================================================

BEGIN;

ALTER TABLE orbit.account_settings ADD COLUMN IF NOT EXISTS target_pct int;
ALTER TABLE orbit.account_settings ADD COLUMN IF NOT EXISTS reporting_days int;
ALTER TABLE orbit.account_settings ADD COLUMN IF NOT EXISTS logo_png text;
ALTER TABLE orbit.account_metrics_daily ADD COLUMN IF NOT EXISTS health_json jsonb;

CREATE TABLE IF NOT EXISTS orbit.intel_service (
    account_id          uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    month               text NOT NULL CHECK (month ~ '^20\d\d-(0[1-9]|1[0-2])$'),
    record              jsonb NOT NULL,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid REFERENCES shared.users(id),
    PRIMARY KEY (account_id, month)
);

-- Every blob entry ORBIT keeps per customer name, matched to exactly one active account
CREATE TEMP VIEW orbit_matched_060 AS
SELECT s.store, x.value AS v, a.id AS account_id
  FROM orbit.configurations c
 CROSS JOIN LATERAL (VALUES ('rules', c.value_json -> 'work' -> 'data' -> 'rules'), ('logos', c.value_json -> 'work' -> 'data' -> 'logos'),
                            ('service', c.value_json -> 'work' -> 'data' -> 'service'), ('health', c.value_json -> 'work' -> 'data' -> 'health'),
                            ('history', c.value_json -> 'work' -> 'history')) s(store, bag)
 CROSS JOIN LATERAL jsonb_each(CASE WHEN jsonb_typeof(s.bag) = 'object' THEN s.bag ELSE '{}'::jsonb END) x
  JOIN shared.accounts a ON a.name = x.key AND a.archived_at IS NULL
 WHERE c.config_key = 'orbit.workspace' AND c.environment_stage = 'Production'
   AND (SELECT count(*) FROM shared.accounts b WHERE b.name = x.key AND b.archived_at IS NULL) = 1;

INSERT INTO orbit.account_settings (account_id, target_pct, reporting_days, logo_png)
SELECT account_id,
       max(CASE WHEN store = 'rules' AND jsonb_typeof(v -> 'target') = 'number' AND (v ->> 'target')::numeric BETWEEN 1 AND 100 THEN (v ->> 'target')::numeric::int END),
       max(CASE WHEN store = 'rules' AND jsonb_typeof(v -> 'days') = 'number' AND (v ->> 'days')::numeric BETWEEN 1 AND 366 THEN (v ->> 'days')::numeric::int END),
       max(CASE WHEN store = 'logos' AND jsonb_typeof(v) = 'string' AND v #>> '{}' LIKE 'data:image/png;base64,%' THEN v #>> '{}' END)
  FROM orbit_matched_060 WHERE store IN ('rules', 'logos') GROUP BY account_id
ON CONFLICT (account_id) DO UPDATE
   SET target_pct = COALESCE(orbit.account_settings.target_pct, EXCLUDED.target_pct),
       reporting_days = COALESCE(orbit.account_settings.reporting_days, EXCLUDED.reporting_days),
       logo_png = COALESCE(orbit.account_settings.logo_png, EXCLUDED.logo_png);

INSERT INTO orbit.intel_service (account_id, month, record)
SELECT account_id, v ->> 'm', v FROM orbit_matched_060
 WHERE store = 'service' AND jsonb_typeof(v) = 'object' AND v ->> 'm' ~ '^20\d\d-(0[1-9]|1[0-2])$'
ON CONFLICT (account_id, month) DO NOTHING;

-- One row per account and day, as the pipeline makes them. A day ORBIT scored that the pipeline has no row for gets one with no device counts
INSERT INTO orbit.account_metrics_daily (account_id, metric_date, source_platform, tech_health_score)
SELECT DISTINCT ON (m.account_id, (d.value ->> 'd')::date) m.account_id, (d.value ->> 'd')::date, 'SnowAtlas', (d.value ->> 's')::numeric
  FROM orbit_matched_060 m
 CROSS JOIN LATERAL jsonb_array_elements(CASE WHEN jsonb_typeof(m.v) = 'array' THEN m.v ELSE '[]'::jsonb END) d
 WHERE m.store = 'history' AND jsonb_typeof(d.value -> 's') = 'number' AND (d.value ->> 's')::numeric BETWEEN 0 AND 100
   AND d.value ->> 'd' ~ '^\d{4}-\d{2}-\d{2}$'
ON CONFLICT (account_id, metric_date, source_platform) DO UPDATE
   SET tech_health_score = COALESCE(orbit.account_metrics_daily.tech_health_score, EXCLUDED.tech_health_score);

INSERT INTO orbit.account_metrics_daily (account_id, metric_date, source_platform, health_json)
SELECT account_id, COALESCE(substring(v ->> 'checkedAt' FROM '^\d{4}-\d{2}-\d{2}')::date, current_date), 'SnowAtlas', v
  FROM orbit_matched_060 WHERE store = 'health' AND jsonb_typeof(v) = 'object'
ON CONFLICT (account_id, metric_date, source_platform) DO UPDATE
   SET health_json = COALESCE(orbit.account_metrics_daily.health_json, EXCLUDED.health_json);

DROP VIEW orbit_matched_060;

-- The same columns, in the same order and types, as db/017, then account_id
CREATE OR REPLACE VIEW orbit.account_indicators AS
WITH latest AS (
    SELECT DISTINCT ON (m.account_id) m.account_id, m.health_json AS h
      FROM orbit.account_metrics_daily m
     WHERE m.source_platform = 'SnowAtlas' AND jsonb_typeof(m.health_json) = 'object'
     ORDER BY m.account_id, m.metric_date DESC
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
    'ORBIT''s latest technical health per account, for SAMSync''s account screen. Read-only summary of orbit.account_metrics_daily and orbit.account_settings (db/060).';

CREATE OR REPLACE VIEW orbit.account_score_history AS
SELECT
    a.name                                       AS customer_name,
    to_char(m.metric_date, 'YYYY-MM-DD')         AS score_date,
    round(m.tech_health_score)::int              AS score,
    m.account_id                                 AS account_id
FROM orbit.account_metrics_daily m
JOIN shared.accounts a ON a.id = m.account_id
WHERE m.source_platform = 'SnowAtlas' AND m.tech_health_score IS NOT NULL;

COMMENT ON VIEW orbit.account_score_history IS
    'ORBIT''s daily health score per account, for SAMSync''s trend line. Read-only (db/060).';

GRANT SELECT ON orbit.account_indicators, orbit.account_score_history TO role_samsync_api, role_orbit_api, role_bi_ro;
GRANT SELECT, INSERT, UPDATE, DELETE ON orbit.intel_service TO role_orbit_api;

COMMIT;
