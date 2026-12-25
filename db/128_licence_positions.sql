-- =============================================================================
-- 128_licence_positions.sql (issue #548). Safe to run more than once. Run before the new code (the automation engine maps the table).
--   shared.licence_positions        one row per customer, source, publisher and day: licences owned, what the compliance
--                                   summary says is required, and the shortfall (each application's own gap, added up).
--                                   Written by the automation engine from each Snow Atlas reading; required and shortfall
--                                   stay NULL when the reading had no compliance summary. Sync draws the trend from it.
--   shared.licence_position_drift   per customer and publisher still in their newest reading: today's shortfall against the
--                                   one about four weeks earlier (the newest on or before 28 days back, else the oldest kept),
--                                   only where it has grown. ORBIT shows it as a note next to the score; it never changes the score.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.licence_positions (
    account_id         uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    source             text        NOT NULL,
    publisher          text        NOT NULL CHECK (btrim(publisher) <> ''),
    snapshot_date      date        NOT NULL,
    licences_owned     int         NOT NULL CHECK (licences_owned >= 0),
    licences_required  int         CHECK (licences_required >= 0),
    shortfall          int         CHECK (shortfall >= 0),
    connection_id      uuid        REFERENCES shared.platform_connections(id) ON DELETE SET NULL,
    updated_at         timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (account_id, source, publisher, snapshot_date)
);

CREATE OR REPLACE VIEW shared.licence_position_drift AS
WITH newest AS (
    SELECT account_id, max(snapshot_date) AS snapshot_date FROM shared.licence_positions GROUP BY account_id
)
SELECT l.account_id, l.source, l.publisher, l.snapshot_date, l.shortfall, b.snapshot_date AS since_date, b.shortfall AS was_shortfall
FROM shared.licence_positions l
JOIN newest n ON n.account_id = l.account_id AND n.snapshot_date = l.snapshot_date
CROSS JOIN LATERAL (
    SELECT p.snapshot_date, coalesce(p.shortfall, 0) AS shortfall
    FROM shared.licence_positions p
    WHERE p.account_id = l.account_id AND p.source = l.source AND p.publisher = l.publisher AND p.snapshot_date < l.snapshot_date
    ORDER BY (p.snapshot_date <= l.snapshot_date - 28) DESC,
             CASE WHEN p.snapshot_date <= l.snapshot_date - 28 THEN p.snapshot_date END DESC NULLS LAST,
             p.snapshot_date
    LIMIT 1
) b
WHERE l.shortfall > b.shortfall;

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, UPDATE ON shared.licence_positions TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT ON shared.licence_positions TO role_samsync_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT ON shared.licence_position_drift TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON shared.licence_positions, shared.licence_position_drift TO role_bi_ro;
    END IF;
END $$;

COMMIT;
