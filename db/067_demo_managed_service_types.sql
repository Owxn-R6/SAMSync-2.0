-- =============================================================================
-- 067_demo_managed_service_types.sql
-- Issue #264: the demo seeds (003, demo/demo_seed.sql) gave made-up accounts the
-- Managed Service Types 'Managed Atlas' and 'Hosted SLM', which the dropdown no
-- longer offers, so the demo showed a retired "(no longer used)" choice. Maps them
-- to 'Tier 1' / 'Tier 2', as the seeds now do.
-- Demo database only: elsewhere it does nothing, so live records keep their value
-- (the account screen still shows a retired current value).
-- Safe to run multiple times (idempotent).
-- =============================================================================

DO $$
BEGIN
    IF current_database() LIKE '%demo%' THEN
        UPDATE samsync.account_profiles
        SET managed_service_type = CASE managed_service_type WHEN 'Managed Atlas' THEN 'Tier 1' ELSE 'Tier 2' END
        WHERE managed_service_type IN ('Managed Atlas', 'Hosted SLM');
    END IF;
END $$;
