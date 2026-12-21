-- =============================================================================
-- 032_app_data_mode.sql
-- Issue #140: the live/demo data switch.
--   - shared.app_settings: platform-wide settings. The row data_mode says whether SAMSync and ORBIT show the live
--     database or the separate demo database (samsync_orbit_demo, built by apply-db.ps1 -Demo).
--   - Only the copy in the LIVE database is read. Admins change it from the admin console's Overview page.
--   - Starts as 'live'. If the row is missing or holds anything else, SAMSync and ORBIT refuse to show data.
-- Safe to run more than once; never changes an existing setting.
-- =============================================================================

BEGIN;

CREATE TABLE IF NOT EXISTS shared.app_settings (
    key                 text        PRIMARY KEY,
    value               text        NOT NULL,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid        REFERENCES shared.users(id)
);

INSERT INTO shared.app_settings (key, value) VALUES ('data_mode', 'live')
ON CONFLICT (key) DO NOTHING;

GRANT SELECT ON shared.app_settings TO role_samsync_api, role_orbit_api;
GRANT SELECT, INSERT, UPDATE ON shared.app_settings TO role_admin_api;

COMMIT;
