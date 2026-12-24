-- =============================================================================
-- 096_problems.sql
-- Issue #485: problem records (one issue hitting several customers), kept in Sync and never sent to ServiceNow.
--   - problems: the record. Deleting sets archived_at.
--   - problem_cases: the customer and vendor cases linked to a problem. Affected customers come from these.
--   - problem_suggestions: groups of open cases the rules think may be one problem. signature is the rule, the
--     group and its cases, so a dismissed group stays dismissed until a new case joins it.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS samsync.problems (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    title               text        NOT NULL,
    description         text        NOT NULL DEFAULT '',
    status              text        NOT NULL DEFAULT 'Suspected' CHECK (status IN ('Suspected', 'Investigating', 'Known error', 'Resolved')),
    owner_user_id       uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    product             text,
    root_cause          text        NOT NULL DEFAULT '',
    workaround          text        NOT NULL DEFAULT '',
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    archived_at         timestamptz
);

CREATE TABLE IF NOT EXISTS samsync.problem_cases (
    problem_id          uuid        NOT NULL REFERENCES samsync.problems(id) ON DELETE CASCADE,
    case_id             uuid        NOT NULL REFERENCES shared.cases(id) ON DELETE CASCADE,
    linked_at           timestamptz NOT NULL DEFAULT now(),
    linked_by_user_id   uuid        REFERENCES shared.users(id) ON DELETE SET NULL,
    PRIMARY KEY (problem_id, case_id)
);

CREATE INDEX IF NOT EXISTS ix_problem_cases_case ON samsync.problem_cases (case_id);

CREATE TABLE IF NOT EXISTS samsync.problem_suggestions (
    id                  uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    signature           text        NOT NULL UNIQUE,
    rule                text        NOT NULL,
    label               text        NOT NULL,
    case_ids_json       jsonb       NOT NULL DEFAULT '[]'::jsonb,
    status              text        NOT NULL DEFAULT 'Open' CHECK (status IN ('Open', 'Accepted', 'Dismissed')),
    problem_id          uuid        REFERENCES samsync.problems(id) ON DELETE SET NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    decided_at          timestamptz,
    decided_by_user_id  uuid        REFERENCES shared.users(id) ON DELETE SET NULL
);

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
        GRANT SELECT, INSERT, UPDATE ON samsync.problems TO role_samsync_api;
        GRANT SELECT, INSERT, DELETE ON samsync.problem_cases TO role_samsync_api;
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.problem_suggestions TO role_samsync_api;
    END IF;
    -- The engine runs the suggestion rules on a schedule
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT USAGE ON SCHEMA samsync TO role_auto_engine;
        GRANT SELECT ON samsync.problems, samsync.problem_cases TO role_auto_engine;
        GRANT SELECT, INSERT, UPDATE, DELETE ON samsync.problem_suggestions TO role_auto_engine;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
        GRANT SELECT ON samsync.problems, samsync.problem_cases, samsync.problem_suggestions TO role_bi_ro;
    END IF;
END $$;

COMMIT;
