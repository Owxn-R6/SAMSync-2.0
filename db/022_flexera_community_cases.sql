-- =============================================================================
-- 022_flexera_community_cases.sql
-- Flexera Community support cases (community.flexera.com), read every 30 minutes by the
-- Flexera case job (backend/SamSync.FlexeraCases) and saved by the automation engine
-- into shared.cases with case_source 'Flexera', vendor_name 'Flexera' and
-- vendor_case_ref = the Flexera case number.
--   - Allows platform_type 'FlexeraCommunity' on shared.platform_connections
--   - Allows case_source 'Flexera' on shared.cases
--   - Indexes Flexera cases by case number
-- KEEP IN STEP: both CHECK lists also live in backend/Admin.Api/Auth/AdminSchemaBootstrapService.cs.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.platform_connections
    DROP CONSTRAINT IF EXISTS ck_platform_connections_type;

ALTER TABLE shared.platform_connections
    ADD CONSTRAINT ck_platform_connections_type
    CHECK (platform_type IN (
        'SnowAtlas',
        'SnowSLM',
        'Aternity',
        'ServiceNow',
        'MicrosoftGraph',
        'FlexeraOne',
        'CustomRest',
        'FlexeraDocs',
        'FlexeraCommunity'
    ));

ALTER TABLE shared.cases
    DROP CONSTRAINT IF EXISTS ck_cases_source;

ALTER TABLE shared.cases
    ADD CONSTRAINT ck_cases_source
    CHECK (case_source IN ('ServiceNow', 'VendorEmail', 'HOT', 'Internal', 'Flexera'));

CREATE UNIQUE INDEX IF NOT EXISTS uq_cases_flexera_ref
    ON shared.cases (vendor_case_ref)
    WHERE case_source = 'Flexera';

COMMIT;
