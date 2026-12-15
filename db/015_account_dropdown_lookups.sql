-- =============================================================================
-- 015_account_dropdown_lookups.sql
-- The account screen's Platform and Platform Location boxes are now dropdowns.
-- Adds their lookup rows to samsync.lookup_catalog and retires the old sample
-- locations. The choices themselves live in AccountFieldOptions.cs and
-- accountFieldOptions.ts (KEEP IN STEP); the API also adds a missing row itself.
-- Safe to run multiple times (idempotent).
-- =============================================================================

BEGIN;

-- The seeded "Snow License Manager" row becomes "SLM", so accounts that use it
-- show the new name without being re-saved.
UPDATE samsync.lookup_catalog
SET display_name = 'SLM', sort_order = 3, updated_at = now()
WHERE category = 'Platform' AND code = 'snow_slm' AND display_name <> 'SLM';

INSERT INTO samsync.lookup_catalog (category, code, display_name, sort_order, metadata_json)
VALUES
    ('Platform',         'snow_atlas',  'Snow Atlas',  1, '{}'::jsonb),
    ('Platform',         'spe',         'SPE',         2, '{}'::jsonb),
    ('Platform',         'snow_slm',    'SLM',         3, '{}'::jsonb),
    ('Platform',         'flexera_one', 'Flexera One', 4, '{}'::jsonb),
    ('Platform',         'xensam',      'Xensam',      5, '{}'::jsonb),
    ('PlatformLocation', 'uk_south',    'UK South',    1, '{"platform": "Snow Atlas"}'::jsonb),
    ('PlatformLocation', 'west_europe', 'West Europe', 2, '{"platform": "Snow Atlas"}'::jsonb),
    ('PlatformLocation', 'local',       'Local',       3, '{"platform": "SLM"}'::jsonb),
    ('PlatformLocation', 'dedicated',   'Dedicated',   4, '{"platform": "SLM"}'::jsonb)
ON CONFLICT (category, code) DO NOTHING;

-- Old sample locations stay readable for accounts that still point at them.
UPDATE samsync.lookup_catalog
SET is_active = false, updated_at = now()
WHERE category = 'PlatformLocation' AND code IN ('uk_hosted', 'eu_saas') AND is_active;

COMMIT;
