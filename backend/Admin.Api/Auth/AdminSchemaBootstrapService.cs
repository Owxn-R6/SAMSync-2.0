using System.Data;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace Admin.Api.Auth;

/// <summary>
/// Idempotently ensures shared.page_overrides, shared.custom_pages, and
/// shared.impersonation_handoffs exist on PostgreSQL startup.
/// </summary>
public sealed class AdminSchemaBootstrapService(
    IServiceScopeFactory scopeFactory,
    ILogger<AdminSchemaBootstrapService> logger) : IHostedService
{
    private const string BootstrapSql = """
        CREATE TABLE IF NOT EXISTS shared.page_overrides (
            app_key     text NOT NULL,
            route_path  text NOT NULL,
            title       text NOT NULL DEFAULT '',
            description text NOT NULL DEFAULT '',
            custom_html text NOT NULL DEFAULT '',
            updated_by  text NOT NULL DEFAULT '',
            updated_at  timestamptz NOT NULL DEFAULT now(),
            PRIMARY KEY (app_key, route_path),
            CONSTRAINT ck_shared_page_overrides_app_key CHECK (app_key IN ('samsync', 'orbit'))
        );

        CREATE TABLE IF NOT EXISTS shared.custom_pages (
            app_key      text NOT NULL,
            slug         text NOT NULL,
            title        text NOT NULL,
            description  text NOT NULL DEFAULT '',
            html_content text NOT NULL DEFAULT '',
            updated_by   text NOT NULL DEFAULT '',
            updated_at   timestamptz NOT NULL DEFAULT now(),
            PRIMARY KEY (app_key, slug),
            CONSTRAINT ck_shared_custom_pages_app_key CHECK (app_key IN ('samsync', 'orbit'))
        );

        CREATE TABLE IF NOT EXISTS shared.impersonation_handoffs (
            id                       uuid PRIMARY KEY DEFAULT gen_random_uuid(),
            nonce                    text NOT NULL UNIQUE,
            admin_user_id            uuid NOT NULL REFERENCES shared.users(id),
            target_user_id           uuid NOT NULL REFERENCES shared.users(id),
            target_app               text NOT NULL,
            impersonation_session_id uuid NOT NULL,
            expires_at               timestamptz NOT NULL,
            consumed_at              timestamptz,
            created_at               timestamptz NOT NULL DEFAULT now(),
            CONSTRAINT ck_impersonation_handoffs_target_app CHECK (target_app IN ('samsync', 'orbit'))
        );

        CREATE INDEX IF NOT EXISTS ix_impersonation_handoffs_expires_at
            ON shared.impersonation_handoffs (expires_at);

        CREATE INDEX IF NOT EXISTS ix_impersonation_handoffs_nonce
            ON shared.impersonation_handoffs (nonce);

        DO $$
        BEGIN
            IF to_regclass('samsync.page_overrides') IS NOT NULL THEN
                INSERT INTO shared.page_overrides (app_key, route_path, title, description, custom_html, updated_by, updated_at)
                SELECT 'samsync', route_path, title, description, custom_html, updated_by, updated_at
                FROM samsync.page_overrides
                ON CONFLICT (app_key, route_path) DO NOTHING;
            END IF;

            IF to_regclass('samsync.custom_pages') IS NOT NULL THEN
                INSERT INTO shared.custom_pages (app_key, slug, title, description, html_content, updated_by, updated_at)
                SELECT 'samsync', slug, title, description, html_content, updated_by, updated_at
                FROM samsync.custom_pages
                ON CONFLICT (app_key, slug) DO NOTHING;
            END IF;
        END
        $$;

        ALTER TABLE shared.audit_log DROP CONSTRAINT IF EXISTS ck_audit_log_source_app;
        ALTER TABLE shared.audit_log
            ADD CONSTRAINT ck_audit_log_source_app
            CHECK (source_app IN ('samsync', 'orbit', 'admin', 'automation', 'notification'));
        """;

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
                'CustomRest'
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
            CHECK (case_source IN ('ServiceNow', 'VendorEmail', 'HOT', 'Internal'));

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
            CONSTRAINT ck_outbound_sync_jobs_status CHECK (status IN ('Pending', 'Processing', 'Succeeded', 'Failed', 'DeadLetter'))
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

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = BootstrapSql;
            await cmd.ExecuteNonQueryAsync(cancellationToken);
            logger.LogInformation("Verified shared Page Studio, impersonation handoff schema, and audit_log source_app constraint.");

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
