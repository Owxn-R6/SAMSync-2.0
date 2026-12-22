-- =============================================================================
-- 042_xensam_and_cco_connections.sql
-- Allows platform_type 'FlexeraCCO' (Flexera Cloud Cost Optimization) and 'Xensam' on
-- shared.platform_connections, so the admin console can hold their sign-ins.
-- KEEP IN STEP: the list also lives in backend/Admin.Api/Auth/AdminSchemaBootstrapService.cs.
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
        'FlexeraCommunity',
        'FlexeraCCO',
        'Xensam'
    ));

COMMIT;
