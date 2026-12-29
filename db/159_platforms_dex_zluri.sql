-- 159_platforms_dex_zluri.sql
-- Owner (29 Dec): Dex and Zluri are customer platforms (the Power Platform import used them).
-- Also adds the SPE instance numbers as platform locations: the account rules already
-- allow SPE locations 2-5 (AccountFieldOptions.PlatformLocations), but the list had no rows,
-- so the bulk import could not set them.
BEGIN;

INSERT INTO samsync.lookup_catalog (category, code, display_name, sort_order, metadata_json)
VALUES
    ('Platform',         'dex',   'Dex',   6, '{}'::jsonb),
    ('Platform',         'zluri', 'Zluri', 7, '{}'::jsonb),
    ('PlatformLocation', 'spe_2', '2',     5, '{"platform": "SPE"}'::jsonb),
    ('PlatformLocation', 'spe_3', '3',     6, '{"platform": "SPE"}'::jsonb),
    ('PlatformLocation', 'spe_4', '4',     7, '{"platform": "SPE"}'::jsonb),
    ('PlatformLocation', 'spe_5', '5',     8, '{"platform": "SPE"}'::jsonb)
ON CONFLICT (category, code) DO NOTHING;

COMMIT;
