-- =============================================================================
-- 156_usage_anomalies.sql (issue #682). Safe to run more than once. Run before the new code (the automation engine maps the table).
--   shared.usage_anomalies  one row per unusual change in a customer's device or licence shortfall count, against its own recent
--                           range. Counts only. Written by the automation engine; a person acknowledges or snoozes in ORBIT.
--                           At most one open row (ended_at null) per customer, source and metric.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.usage_anomalies (
    id               uuid        PRIMARY KEY,
    account_id       uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    source           text        NOT NULL,
    metric           text        NOT NULL CHECK (metric IN ('devices_total', 'devices_reporting', 'licence_shortfall')),
    value            int         NOT NULL,
    usual            int         NOT NULL,
    low              int         NOT NULL,
    high             int         NOT NULL,
    reading_date     date        NOT NULL,
    detected_on      date        NOT NULL,
    ended_at         timestamptz,
    acknowledged_at  timestamptz,
    acknowledged_by  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    snoozed_until    date,
    updated_at       timestamptz NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_usage_anomalies_open ON shared.usage_anomalies (account_id, source, metric) WHERE ended_at IS NULL;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, UPDATE ON shared.usage_anomalies TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT ON shared.usage_anomalies TO role_orbit_api;
        GRANT UPDATE (acknowledged_at, acknowledged_by, snoozed_until, updated_at) ON shared.usage_anomalies TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON shared.usage_anomalies TO role_bi_ro;
    END IF;
END $$;

COMMIT;
