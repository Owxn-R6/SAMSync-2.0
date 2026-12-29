-- =============================================================================
-- 155_renewal_risk_factors.sql (issue #682). Safe to run more than once. Run before the new code.
--   - shared.risk_factors_known: a renewal risk factor the account manager marked as known, with why. Sync and ORBIT
--     hide that factor while the facts behind it (the facts column) stay the same. One row per account and factor.
--   - Sync reads shared.licence_position_drift (db/128) for the "licence shortfall growing" factor.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.risk_factors_known (
    account_id        uuid        NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    factor            text        NOT NULL CHECK (factor IN ('caseSpike', 'noActivity', 'championQuiet', 'licenceShortfall', 'lowSurvey', 'scoreFalling')),
    facts             text        NOT NULL CHECK (char_length(facts) <= 500),
    reason            text        NOT NULL CHECK (btrim(reason) <> '' AND char_length(reason) <= 500),
    marked_by_user_id uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    marked_at         timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (account_id, factor)
);

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON shared.risk_factors_known TO role_samsync_api;
        IF to_regclass('shared.licence_position_drift') IS NOT NULL THEN
            GRANT SELECT ON shared.licence_position_drift TO role_samsync_api;
        END IF;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
        GRANT SELECT, INSERT, UPDATE ON shared.risk_factors_known TO role_orbit_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON shared.risk_factors_known TO role_bi_ro;
    END IF;
END $$;

COMMIT;
