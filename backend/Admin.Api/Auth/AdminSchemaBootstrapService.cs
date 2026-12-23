using System.Data;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace Admin.Api.Auth;

/// <summary>
/// Idempotently re-runs the connector (db/012) DDL on PostgreSQL startup.
/// </summary>
public sealed class AdminSchemaBootstrapService(
    IServiceScopeFactory scopeFactory,
    ILogger<AdminSchemaBootstrapService> logger) : IHostedService
{
    // KEEP IN STEP: the platform_type list with db/049 and the case_source list with db/022, the newest scripts that set them.
    private const string ConnectorSchemaBootstrapSql = """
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

        ALTER TABLE shared.platform_connections
            ADD COLUMN IF NOT EXISTS rate_limit_rpm       int         NOT NULL DEFAULT 60,
            ADD COLUMN IF NOT EXISTS consecutive_failures int         NOT NULL DEFAULT 0,
            ADD COLUMN IF NOT EXISTS circuit_state        text        NOT NULL DEFAULT 'Closed',
            ADD COLUMN IF NOT EXISTS circuit_opened_at    timestamptz,
            ADD COLUMN IF NOT EXISTS last_error           text,
            ADD COLUMN IF NOT EXISTS has_credentials      boolean     NOT NULL DEFAULT false,
            ADD COLUMN IF NOT EXISTS client_id_display    text,
            ADD COLUMN IF NOT EXISTS secret_hint          text,
            ADD COLUMN IF NOT EXISTS metadata_json        jsonb       NOT NULL DEFAULT '{}'::jsonb;

        ALTER TABLE shared.platform_connections
            DROP CONSTRAINT IF EXISTS ck_platform_connections_circuit_state;

        ALTER TABLE shared.platform_connections
            ADD CONSTRAINT ck_platform_connections_circuit_state
            CHECK (circuit_state IN ('Closed', 'Open', 'HalfOpen'));

        ALTER TABLE shared.cases
            DROP CONSTRAINT IF EXISTS ck_cases_source;

        ALTER TABLE shared.cases
            ADD CONSTRAINT ck_cases_source
            CHECK (case_source IN ('ServiceNow', 'VendorEmail', 'HOT', 'Internal', 'Flexera'));

        -- KEEP IN STEP with db/024_case_vendor_flag.sql
        ALTER TABLE shared.cases
            ADD COLUMN IF NOT EXISTS is_vendor_case        boolean     NOT NULL DEFAULT false,
            ADD COLUMN IF NOT EXISTS servicenow_updated_at timestamptz;

        -- KEEP IN STEP with db/026_case_customer_reference.sql
        ALTER TABLE shared.cases ADD COLUMN IF NOT EXISTS customer_reference text;

        -- KEEP IN STEP with db/027_case_servicenow_assignee.sql
        ALTER TABLE shared.cases
            ADD COLUMN IF NOT EXISTS servicenow_assigned_to_id   text,
            ADD COLUMN IF NOT EXISTS servicenow_assigned_to_name text;

        -- Flexera cases are always vendor cases, whatever ran first (the sync also sets this on every read).
        UPDATE shared.cases SET is_vendor_case = true WHERE case_source = 'Flexera' AND is_vendor_case = false;

        CREATE TABLE IF NOT EXISTS shared.connection_datasets (
            id                       uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            connection_id            uuid        NOT NULL REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
            dataset_key              text        NOT NULL,
            display_name             text        NOT NULL,
            direction                text        NOT NULL DEFAULT 'Inbound',
            target_schema            text        NOT NULL,
            target_table             text        NOT NULL,
            polling_interval_minutes int         NOT NULL DEFAULT 60,
            is_enabled               boolean     NOT NULL DEFAULT true,
            selected_fields_json     jsonb       NOT NULL DEFAULT '[]'::jsonb,
            filter_config_json       jsonb       NOT NULL DEFAULT '{}'::jsonb,
            last_watermark           text,
            last_polled_at           timestamptz,
            last_poll_status         text,
            last_record_count        int         NOT NULL DEFAULT 0,
            last_error               text,
            created_at               timestamptz NOT NULL DEFAULT now(),
            updated_at               timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT uq_connection_datasets_conn_key UNIQUE (connection_id, dataset_key),
            CONSTRAINT ck_connection_datasets_direction CHECK (direction IN ('Inbound', 'Outbound', 'Bidirectional')),
            CONSTRAINT ck_connection_datasets_interval CHECK (polling_interval_minutes BETWEEN 1 AND 43200)
        );

        CREATE INDEX IF NOT EXISTS ix_connection_datasets_due
            ON shared.connection_datasets (is_enabled, last_polled_at);

        CREATE TABLE IF NOT EXISTS shared.connector_records (
            id                     uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            connection_id          uuid        NOT NULL REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
            dataset_id             uuid        REFERENCES shared.connection_datasets(id) ON DELETE SET NULL,
            account_id             uuid        REFERENCES shared.accounts(id) ON DELETE SET NULL,
            platform_type          text        NOT NULL,
            dataset_key            text        NOT NULL,
            external_id            text        NOT NULL,
            payload_sha256         text        NOT NULL,
            payload_json           jsonb       NOT NULL DEFAULT '{}'::jsonb,
            canonical_entity_table text,
            canonical_entity_id    uuid,
            source_updated_at      timestamptz,
            synced_at              timestamptz NOT NULL DEFAULT now(),
            archived_at            timestamptz,
            CONSTRAINT uq_connector_records_key UNIQUE (connection_id, dataset_key, external_id)
        );

        CREATE INDEX IF NOT EXISTS ix_connector_records_account
            ON shared.connector_records (account_id, platform_type, dataset_key);

        CREATE INDEX IF NOT EXISTS ix_connector_records_synced
            ON shared.connector_records (synced_at DESC);

        CREATE INDEX IF NOT EXISTS ix_connector_records_payload_gin
            ON shared.connector_records USING gin (payload_json);

        -- KEEP IN STEP with db/021_flexera_release_notes.sql
        CREATE TABLE IF NOT EXISTS shared.vendor_release_notes (
            id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            connection_id   uuid        REFERENCES shared.platform_connections(id) ON DELETE SET NULL,
            vendor          text        NOT NULL DEFAULT 'Flexera',
            url             text        NOT NULL,
            product_slug    text        NOT NULL DEFAULT '',
            product_name    text        NOT NULL DEFAULT '',
            page_slug       text        NOT NULL DEFAULT '',
            title           text        NOT NULL DEFAULT '',
            content_text    text        NOT NULL DEFAULT '',
            content_html    text        NOT NULL DEFAULT '',
            content_sha256  text        NOT NULL DEFAULT '',
            first_seen_at   timestamptz NOT NULL DEFAULT now(),
            last_checked_at timestamptz NOT NULL DEFAULT now(),
            last_changed_at timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT uq_vendor_release_notes_url UNIQUE (url)
        );

        CREATE INDEX IF NOT EXISTS ix_vendor_release_notes_product
            ON shared.vendor_release_notes (vendor, product_slug);

        CREATE INDEX IF NOT EXISTS ix_vendor_release_notes_changed
            ON shared.vendor_release_notes (last_changed_at DESC);

        CREATE TABLE IF NOT EXISTS platform.connection_secrets (
            connection_id      uuid        PRIMARY KEY REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
            ciphertext         bytea       NOT NULL,
            nonce              bytea       NOT NULL,
            auth_tag           bytea       NOT NULL,
            encryption_alg     text        NOT NULL DEFAULT 'AES-256-GCM',
            key_version        int         NOT NULL DEFAULT 1,
            updated_by_user_id uuid        REFERENCES shared.users(id),
            created_at         timestamptz NOT NULL DEFAULT now(),
            updated_at         timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT ck_connection_secrets_nonce_len CHECK (octet_length(nonce) = 12),
            CONSTRAINT ck_connection_secrets_tag_len CHECK (octet_length(auth_tag) = 16)
        );

        CREATE TABLE IF NOT EXISTS platform.connector_test_logs (
            id               uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            connection_id    uuid        REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
            platform_type    text        NOT NULL,
            test_mode        text        NOT NULL DEFAULT 'Saved',
            status           text        NOT NULL,
            http_status_code int,
            latency_ms       int         NOT NULL DEFAULT 0,
            message          text,
            triggered_by     text,
            tested_at        timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT ck_connector_test_logs_mode CHECK (test_mode IN ('Saved', 'Draft', 'ForceAll', 'Scheduled')),
            CONSTRAINT ck_connector_test_logs_status CHECK (status IN ('Succeeded', 'Failed', 'Blocked'))
        );

        CREATE INDEX IF NOT EXISTS ix_connector_test_logs_conn_tested
            ON platform.connector_test_logs (connection_id, tested_at DESC);

        CREATE TABLE IF NOT EXISTS platform.outbound_sync_jobs (
            id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            connection_id   uuid        NOT NULL REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
            source_app      text        NOT NULL,
            entity_table    text        NOT NULL,
            entity_id       uuid        NOT NULL,
            operation       text        NOT NULL,
            external_id     text,
            idempotency_key text        NOT NULL,
            payload_json    jsonb       NOT NULL DEFAULT '{}'::jsonb,
            status          text        NOT NULL DEFAULT 'Pending',
            retry_count     int         NOT NULL DEFAULT 0,
            max_retries     int         NOT NULL DEFAULT 5,
            next_attempt_at timestamptz NOT NULL DEFAULT now(),
            last_error      text,
            response_json   jsonb,
            created_at      timestamptz NOT NULL DEFAULT now(),
            processed_at    timestamptz,
            CONSTRAINT uq_outbound_sync_jobs_idempotency UNIQUE (idempotency_key),
            CONSTRAINT ck_outbound_sync_jobs_source_app CHECK (source_app IN ('samsync', 'orbit', 'admin', 'automation')),
            CONSTRAINT ck_outbound_sync_jobs_operation CHECK (operation IN ('Create', 'Update')),
            CONSTRAINT ck_outbound_sync_jobs_status CHECK (status IN ('Pending', 'Processing', 'Succeeded', 'Failed', 'DeadLetter', 'NotSent'))
        );

        CREATE INDEX IF NOT EXISTS ix_outbound_sync_jobs_poll
            ON platform.outbound_sync_jobs (status, next_attempt_at);

        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
                GRANT SELECT, INSERT, UPDATE, DELETE ON shared.connection_datasets, shared.connector_records TO role_admin_api;
                GRANT SELECT, INSERT, UPDATE, DELETE ON platform.connection_secrets TO role_admin_api;
                GRANT SELECT ON platform.connector_test_logs TO role_admin_api;
                GRANT SELECT, INSERT, UPDATE ON platform.outbound_sync_jobs TO role_admin_api;
                GRANT SELECT ON shared.vendor_release_notes TO role_admin_api;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
                GRANT SELECT, INSERT, UPDATE ON shared.vendor_release_notes TO role_auto_engine;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
                GRANT USAGE ON SCHEMA samsync, orbit TO role_auto_engine;
                GRANT SELECT, INSERT, UPDATE ON
                    shared.connection_datasets, shared.connector_records,
                    shared.accounts, shared.account_identifiers, shared.contacts, shared.cases,
                    shared.platform_connections,
                    samsync.master_servers,
                    orbit.platform_checks, orbit.signals, orbit.account_metrics_daily
                TO role_auto_engine;
                GRANT INSERT ON shared.audit_log TO role_auto_engine;
                GRANT SELECT ON platform.connection_secrets TO role_auto_engine;
                GRANT SELECT, INSERT ON platform.connector_test_logs TO role_auto_engine;
                GRANT SELECT, INSERT, UPDATE, DELETE ON platform.outbound_sync_jobs TO role_auto_engine;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
                GRANT SELECT ON shared.connection_datasets, shared.connector_records TO role_samsync_api;
                GRANT SELECT, INSERT ON platform.outbound_sync_jobs TO role_samsync_api;
                REVOKE ALL ON platform.connection_secrets FROM role_samsync_api;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
                GRANT SELECT ON shared.connection_datasets, shared.connector_records TO role_orbit_api;
                GRANT SELECT, INSERT ON platform.outbound_sync_jobs TO role_orbit_api;
                REVOKE ALL ON platform.connection_secrets FROM role_orbit_api;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
                GRANT SELECT ON shared.connection_datasets, shared.connector_records TO role_bi_ro;
                REVOKE ALL ON platform.connection_secrets FROM role_bi_ro;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_notify_engine') THEN
                REVOKE ALL ON platform.connection_secrets FROM role_notify_engine;
            END IF;

            REVOKE ALL ON platform.connection_secrets FROM PUBLIC;
        END
        $$;
        """;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetService<PlatformDbContext>();
            if (db is null) return;

            var conn = db.Database.GetDbConnection();
            if (conn.State != ConnectionState.Open)
            {
                await conn.OpenAsync(cancellationToken);
            }

            try
            {
                await using var connCmd = conn.CreateCommand();
                connCmd.CommandText = ConnectorSchemaBootstrapSql;
                await connCmd.ExecuteNonQueryAsync(cancellationToken);
                logger.LogInformation("Verified 012 connector platform schema (connection_datasets, connector_records, connection_secrets, test_logs, outbound_sync_jobs).");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Connector schema bootstrap (012) skipped or partially restricted; ensure db/012_connector_platform.sql is applied by DB admin.");
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AdminSchemaBootstrapService encountered an error verifying shared tables.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
