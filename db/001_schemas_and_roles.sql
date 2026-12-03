-- =============================================================================
-- 001_schemas_and_roles.sql
-- Bootstrap PostgreSQL extensions, 4 logical schemas, and 6 least-privilege roles.
-- Safe to run multiple times (idempotent).
-- =============================================================================

CREATE EXTENSION IF NOT EXISTS pgcrypto;
CREATE EXTENSION IF NOT EXISTS citext;

CREATE SCHEMA IF NOT EXISTS shared;
CREATE SCHEMA IF NOT EXISTS samsync;
CREATE SCHEMA IF NOT EXISTS orbit;
CREATE SCHEMA IF NOT EXISTS platform;

DO $$
DECLARE
    r text;
BEGIN
    FOREACH r IN ARRAY ARRAY[
        'role_samsync_api',
        'role_orbit_api',
        'role_notify_engine',
        'role_auto_engine',
        'role_bi_ro',
        'role_migrator'
    ]
    LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
            EXECUTE format('CREATE ROLE %I NOLOGIN', r);
        END IF;
    END LOOP;
END
$$;

-- Schema usage grants
GRANT USAGE ON SCHEMA shared TO role_samsync_api, role_orbit_api, role_notify_engine, role_auto_engine, role_bi_ro, role_migrator;
GRANT USAGE ON SCHEMA samsync TO role_samsync_api, role_bi_ro, role_migrator;
GRANT USAGE ON SCHEMA orbit TO role_orbit_api, role_bi_ro, role_migrator;
GRANT USAGE ON SCHEMA platform TO role_samsync_api, role_orbit_api, role_notify_engine, role_auto_engine, role_migrator;

GRANT CREATE ON SCHEMA shared, samsync, orbit, platform TO role_migrator;
