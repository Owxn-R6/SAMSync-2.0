-- =============================================================================
-- 049_outbound_service_connections.sql
-- Allows platform_type 'Smtp' (outgoing email), 'NotificationWebhook' and 'AzureOpenAI' (AI case summaries) on
-- shared.platform_connections, so they are set up in the admin console instead of environment variables.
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
        'Xensam',
        'Smtp',
        'NotificationWebhook',
        'AzureOpenAI'
    ));

COMMIT;
