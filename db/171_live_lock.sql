-- =============================================================================
-- 171_live_lock.sql
-- The live data lock (issue #784): demo data is shown until an Admin unlocks live with a separate password.
--   - platform.live_lock: one row holding the password hash, the wrong tries in a row and until when tries are refused.
--     Admin API only. Forgotten password: a database admin deletes the row, and any Admin then sets a new one.
--   - The first time this runs, data_mode is set to 'demo'. A rerun never changes it.
-- Safe to run more than once. Run before the new code; the old code keeps working on it.
-- =============================================================================

BEGIN;

DO $$ BEGIN
    IF to_regclass('platform.live_lock') IS NULL THEN
        CREATE TABLE platform.live_lock (
            id             smallint    PRIMARY KEY DEFAULT 1 CHECK (id = 1),
            password_hash  text,
            failed_count   integer     NOT NULL DEFAULT 0 CHECK (failed_count >= 0),
            refused_until  timestamptz
        );
        INSERT INTO shared.app_settings (key, value) VALUES ('data_mode', 'demo')
        ON CONFLICT (key) DO UPDATE SET value = 'demo', updated_at = now(), updated_by_user_id = NULL;
    END IF;
END $$;

-- Every run: db/002 grants on every platform table, so a forced rerun of it would let the engines in
DO $$
DECLARE r text;
BEGIN
    REVOKE ALL ON platform.live_lock FROM PUBLIC;
    FOR r IN SELECT rolname FROM pg_roles WHERE rolname LIKE 'role\_%' LOOP
        EXECUTE format('REVOKE ALL ON platform.live_lock FROM %I', r);
    END LOOP;
END $$;
GRANT SELECT, INSERT, UPDATE ON platform.live_lock TO role_admin_api;

COMMIT;
