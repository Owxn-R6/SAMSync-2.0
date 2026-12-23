-- =============================================================================
-- 059_drop_unused_orbit_tables.sql (issue #24, ORBIT audit item G). Safe to run multiple times.
--   - Drops orbit.* tables from the old Orbit.Api that no code reads or writes:
--     engagement_snapshots (only the 007 demo seed filled it), engagement_plans,
--     campaigns and campaign_accounts.
--   - Deletes the unused 'engagement.scoring.weights' config row (003 seed).
--   - Older scripts that create or seed these tables still run first on a new database,
--     so this one always ends with them gone.
-- =============================================================================

DROP TABLE IF EXISTS orbit.campaign_accounts;
DROP TABLE IF EXISTS orbit.campaigns;
DROP TABLE IF EXISTS orbit.engagement_plans;
DROP TABLE IF EXISTS orbit.engagement_snapshots;

DELETE FROM orbit.configurations WHERE config_key = 'engagement.scoring.weights';
