-- =============================================================================
-- 066_outgoing_webhook_connections.sql (issue #292)
-- Allows platform_type 'OutgoingWebhook' on shared.platform_connections: an outside system automation rules
-- call, set up in the admin console. Keeps every earlier type.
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
        'AzureOpenAI',
        'OutgoingWebhook'
    ));

COMMIT;
