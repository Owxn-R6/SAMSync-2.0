-- =============================================================================
-- 092_option_lists.sql (issue #488). Safe to run more than once.
-- Admins edit the values of these dropdown lists in the admin console (Settings, Dropdown lists):
-- managed service type, billing schedule and customer activity type. Each is a category of
-- samsync.lookup_catalog, seeded here with the values the code used to fix. A retired value
-- (is_active = false) stays on the records that use it but isn't offered for new ones.
-- The fixed activity type check from db/039 goes, because the list is no longer fixed.
-- KEEP IN STEP with OptionLists.All in backend/SamSyncOrbit.SharedData/OptionLists.cs.
-- =============================================================================

BEGIN;

INSERT INTO samsync.lookup_catalog (category, code, display_name, sort_order)
VALUES
    ('ManagedServiceType', 'qbr', 'QBR', 10),
    ('ManagedServiceType', 'tier_1', 'Tier 1', 20),
    ('ManagedServiceType', 'tier_2', 'Tier 2', 30),
    ('BillingSchedule', '1_year', '1 Year', 10),
    ('BillingSchedule', '3_years', '3 Years', 20),
    ('ActivityType', 'call', 'Call', 10),
    ('ActivityType', 'meeting', 'Meeting', 20),
    ('ActivityType', 'email', 'Email', 30),
    ('ActivityType', 'qbr', 'QBR', 40),
    ('ActivityType', 'workshop', 'Workshop', 50),
    ('ActivityType', 'site_visit', 'Site visit', 60),
    ('ActivityType', 'other', 'Other', 70)
ON CONFLICT (category, code) DO NOTHING;

ALTER TABLE samsync.account_activities DROP CONSTRAINT IF EXISTS account_activities_activity_type_check;

COMMIT;
