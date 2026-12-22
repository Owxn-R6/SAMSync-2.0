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

    private const string DocumentGeneratorSchemaBootstrapSql = """
        CREATE TABLE IF NOT EXISTS shared.document_assets (
            id                 uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            asset_key          text        NOT NULL UNIQUE,
            name               text        NOT NULL,
            file_name          text        NOT NULL,
            content_type       text        NOT NULL,
            size_bytes         int         NOT NULL,
            sha256             text        NOT NULL,
            width_px           int,
            height_px          int,
            content_bytes      bytea       NOT NULL,
            created_at         timestamptz NOT NULL DEFAULT now(),
            created_by_user_id uuid        REFERENCES shared.users(id),
            updated_at         timestamptz NOT NULL DEFAULT now(),
            archived_at        timestamptz,
            CONSTRAINT ck_document_assets_content_type CHECK (content_type IN ('image/png', 'image/jpeg', 'image/webp')),
            CONSTRAINT ck_document_assets_size_bytes CHECK (size_bytes BETWEEN 1 AND 2097152),
            CONSTRAINT ck_document_assets_bytes_len CHECK (octet_length(content_bytes) BETWEEN 1 AND 2097152)
        );

        CREATE TABLE IF NOT EXISTS shared.document_themes (
            id                         uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            slug                       text        NOT NULL UNIQUE,
            name                       text        NOT NULL,
            description                text        NOT NULL DEFAULT '',
            primary_color              text        NOT NULL DEFAULT '#6b3f6b',
            secondary_color            text        NOT NULL DEFAULT '#4a254a',
            accent_color               text        NOT NULL DEFAULT '#8b5a8b',
            text_color                 text        NOT NULL DEFAULT '#1f2937',
            muted_color                text        NOT NULL DEFAULT '#555555',
            font_family                text        NOT NULL DEFAULT '"Avenir Next LT Pro", "Segoe UI", Arial, sans-serif',
            header_logo_asset_id       uuid        REFERENCES shared.document_assets(id) ON DELETE SET NULL,
            cover_background_asset_id  uuid        REFERENCES shared.document_assets(id) ON DELETE SET NULL,
            custom_css                 text        NOT NULL DEFAULT '',
            header_html                text        NOT NULL DEFAULT '',
            footer_html                text        NOT NULL DEFAULT '',
            is_default                 boolean     NOT NULL DEFAULT false,
            is_active                  boolean     NOT NULL DEFAULT true,
            created_at                 timestamptz NOT NULL DEFAULT now(),
            created_by_user_id         uuid        REFERENCES shared.users(id),
            updated_at                 timestamptz NOT NULL DEFAULT now(),
            updated_by_user_id         uuid        REFERENCES shared.users(id),
            archived_at                timestamptz
        );

        CREATE TABLE IF NOT EXISTS shared.document_section_blocks (
            id                   uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            section_key          text        NOT NULL UNIQUE,
            module_key           text        NOT NULL,
            variant              text        NOT NULL DEFAULT 'Shared',
            title                text        NOT NULL,
            description          text        NOT NULL DEFAULT '',
            sort_order           int         NOT NULL DEFAULT 0,
            legacy_tag           text,
            visibility_rule_json jsonb       NOT NULL DEFAULT '{}'::jsonb,
            blocks_json          jsonb       NOT NULL DEFAULT '[]'::jsonb,
            is_system            boolean     NOT NULL DEFAULT false,
            is_active            boolean     NOT NULL DEFAULT true,
            created_at           timestamptz NOT NULL DEFAULT now(),
            created_by_user_id   uuid        REFERENCES shared.users(id),
            updated_at           timestamptz NOT NULL DEFAULT now(),
            updated_by_user_id   uuid        REFERENCES shared.users(id),
            archived_at          timestamptz,
            CONSTRAINT ck_document_section_blocks_variant CHECK (variant IN ('Shared', 'Healthcheck', 'BuildSheet', 'Consultancy', 'Orbit'))
        );

        CREATE INDEX IF NOT EXISTS ix_document_section_blocks_module
            ON shared.document_section_blocks (module_key, sort_order);

        CREATE TABLE IF NOT EXISTS shared.document_templates (
            id                   uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            template_key         text        NOT NULL UNIQUE,
            name                 text        NOT NULL,
            document_type        text        NOT NULL,
            target_app           text        NOT NULL DEFAULT 'samsync',
            description          text        NOT NULL DEFAULT '',
            theme_id             uuid        REFERENCES shared.document_themes(id) ON DELETE SET NULL,
            version              int         NOT NULL DEFAULT 1,
            status               text        NOT NULL DEFAULT 'Draft',
            is_default           boolean     NOT NULL DEFAULT false,
            schema_json          jsonb       NOT NULL DEFAULT '{}'::jsonb,
            published_at         timestamptz,
            published_by_user_id uuid        REFERENCES shared.users(id),
            created_at           timestamptz NOT NULL DEFAULT now(),
            created_by_user_id   uuid        REFERENCES shared.users(id),
            updated_at           timestamptz NOT NULL DEFAULT now(),
            updated_by_user_id   uuid        REFERENCES shared.users(id),
            archived_at          timestamptz,
            CONSTRAINT ck_document_templates_type CHECK (document_type IN (
                'Classic Snow Healthcheck',
                'Classic Snow BuildSheet',
                'Atlas Healthcheck',
                'Atlas Buildsheet',
                'Standard Consultancy',
                'Statement of Work',
                'ORBIT QBR Pack',
                'Custom'
            )),
            CONSTRAINT ck_document_templates_target_app CHECK (target_app IN ('samsync', 'orbit', 'shared')),
            CONSTRAINT ck_document_templates_status CHECK (status IN ('Draft', 'Published', 'Archived'))
        );

        CREATE INDEX IF NOT EXISTS ix_document_templates_status_app
            ON shared.document_templates (status, target_app);

        CREATE TABLE IF NOT EXISTS shared.document_snapshots (
            id                   uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
            source_app           text        NOT NULL DEFAULT 'samsync',
            document_id          uuid,
            account_id           uuid        REFERENCES shared.accounts(id) ON DELETE SET NULL,
            template_id          uuid        REFERENCES shared.document_templates(id) ON DELETE SET NULL,
            template_version     int         NOT NULL DEFAULT 1,
            version_number       int         NOT NULL DEFAULT 1,
            title                text        NOT NULL,
            status               text        NOT NULL DEFAULT 'Draft',
            is_frozen            boolean     NOT NULL DEFAULT false,
            data_snapshot_json   jsonb       NOT NULL DEFAULT '{}'::jsonb,
            rendered_html        text        NOT NULL,
            rendered_html_sha256 text        NOT NULL,
            pdf_blob_uri         text,
            pdf_size_bytes       bigint,
            generated_file_id    uuid        REFERENCES platform.generated_files(id) ON DELETE SET NULL,
            created_at           timestamptz NOT NULL DEFAULT now(),
            created_by_user_id   uuid        REFERENCES shared.users(id),
            created_by_email     text,
            CONSTRAINT ck_document_snapshots_source_app CHECK (source_app IN ('samsync', 'orbit', 'admin')),
            CONSTRAINT ck_document_snapshots_status CHECK (status IN ('Draft', 'Final')),
            CONSTRAINT uq_document_snapshots_doc_version UNIQUE (source_app, document_id, version_number)
        );

        CREATE INDEX IF NOT EXISTS ix_document_snapshots_doc_created
            ON shared.document_snapshots (document_id, created_at DESC);

        DO $$
        BEGIN
            IF to_regclass('samsync.documents') IS NOT NULL THEN
                ALTER TABLE samsync.documents
                    ADD COLUMN IF NOT EXISTS template_id        uuid  REFERENCES shared.document_templates(id) ON DELETE SET NULL,
                    ADD COLUMN IF NOT EXISTS custom_fields_json jsonb NOT NULL DEFAULT '{}'::jsonb,
                    ADD COLUMN IF NOT EXISTS frozen_snapshot_id uuid  REFERENCES shared.document_snapshots(id) ON DELETE SET NULL;

                CREATE INDEX IF NOT EXISTS ix_documents_template_id
                    ON samsync.documents (template_id);
            END IF;

            IF to_regclass('platform.generated_files') IS NOT NULL THEN
                ALTER TABLE platform.generated_files
                    DROP CONSTRAINT IF EXISTS ck_generated_files_type;
                ALTER TABLE platform.generated_files
                    ADD CONSTRAINT ck_generated_files_type
                    CHECK (artifact_type IN (
                        'HealthcheckPdf',
                        'OrbitReportPdf',
                        'QbrPack',
                        'AtlasUsersZip',
                        'BuildsheetPdf',
                        'CustomDocumentPdf'
                    ));
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
                GRANT SELECT, INSERT, UPDATE, DELETE ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates,
                    shared.document_snapshots
                TO role_admin_api;
                GRANT SELECT, INSERT, UPDATE ON platform.generated_files TO role_admin_api;
                GRANT INSERT ON shared.audit_log TO role_admin_api;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_samsync_api') THEN
                GRANT SELECT ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates
                TO role_samsync_api;
                GRANT SELECT, INSERT, UPDATE ON shared.document_snapshots, platform.generated_files TO role_samsync_api;
                REVOKE INSERT, UPDATE, DELETE ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates
                FROM role_samsync_api;
                REVOKE DELETE ON shared.document_snapshots, platform.generated_files FROM role_samsync_api;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_orbit_api') THEN
                GRANT SELECT ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates
                TO role_orbit_api;
                GRANT SELECT, INSERT, UPDATE ON shared.document_snapshots, platform.generated_files TO role_orbit_api;
                REVOKE INSERT, UPDATE, DELETE ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates
                FROM role_orbit_api;
                REVOKE DELETE ON shared.document_snapshots, platform.generated_files FROM role_orbit_api;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_bi_ro') THEN
                GRANT SELECT ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates,
                    shared.document_snapshots
                TO role_bi_ro;
                REVOKE INSERT, UPDATE, DELETE ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates,
                    shared.document_snapshots
                FROM role_bi_ro;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_notify_engine') THEN
                REVOKE INSERT, UPDATE, DELETE ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates,
                    shared.document_snapshots
                FROM role_notify_engine;
            END IF;

            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
                REVOKE INSERT, UPDATE, DELETE ON
                    shared.document_assets,
                    shared.document_themes,
                    shared.document_section_blocks,
                    shared.document_templates
                FROM role_auto_engine;
            END IF;

            REVOKE INSERT, UPDATE, DELETE ON
                shared.document_assets,
                shared.document_themes,
                shared.document_section_blocks,
                shared.document_templates
            FROM PUBLIC;
            REVOKE DELETE ON shared.document_snapshots FROM PUBLIC;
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

            try
            {
                await using var docCmd = conn.CreateCommand();
                docCmd.CommandText = DocumentGeneratorSchemaBootstrapSql;
                await docCmd.ExecuteNonQueryAsync(cancellationToken);
                logger.LogInformation("Verified 013 document generator schema (document_assets, document_themes, document_section_blocks, document_templates, document_snapshots).");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Document generator schema bootstrap (013) skipped or partially restricted; ensure db/013_document_generator.sql is applied by DB admin.");
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AdminSchemaBootstrapService encountered an error verifying shared tables.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
