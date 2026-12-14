using System.Data;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Auth;

/// <summary>
/// Idempotently ensures schema additions for shared.api_clients and PostgreSQL
/// Page Studio tables exist on startup without requiring manual SQL execution.
/// </summary>
public sealed class SchemaBootstrapService(
    IServiceScopeFactory scopeFactory,
    ILogger<SchemaBootstrapService> logger) : IHostedService
{
    private const string BootstrapSql = """
        CREATE TABLE IF NOT EXISTS shared.api_clients (
            id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
            name             text NOT NULL,
            description      text,
            client_id        text NOT NULL UNIQUE,
            secret_prefix    text NOT NULL,
            secret_hash      text NOT NULL,
            permissions_json jsonb NOT NULL DEFAULT '{}'::jsonb,
            is_active        boolean NOT NULL DEFAULT true,
            expires_at       timestamptz,
            last_used_at     timestamptz,
            last_used_ip     text,
            created_by_email text,
            created_at       timestamptz NOT NULL DEFAULT now(),
            updated_at       timestamptz NOT NULL DEFAULT now()
        );

        CREATE INDEX IF NOT EXISTS ix_api_clients_active_client_id
            ON shared.api_clients (is_active, client_id);

        CREATE TABLE IF NOT EXISTS samsync.page_overrides (
            route_path  text PRIMARY KEY,
            title       text NOT NULL DEFAULT '',
            description text NOT NULL DEFAULT '',
            custom_html text NOT NULL DEFAULT '',
            updated_by  text NOT NULL DEFAULT '',
            updated_at  timestamptz NOT NULL DEFAULT now()
        );

        CREATE TABLE IF NOT EXISTS samsync.custom_pages (
            slug         text PRIMARY KEY,
            title        text NOT NULL,
            description  text NOT NULL DEFAULT '',
            html_content text NOT NULL DEFAULT '',
            updated_by   text NOT NULL DEFAULT '',
            updated_at   timestamptz NOT NULL DEFAULT now()
        );

        CREATE TABLE IF NOT EXISTS samsync.calendar_schedule_rules (
            id                   uuid PRIMARY KEY DEFAULT gen_random_uuid(),
            name                 text NOT NULL,
            event_type           text NOT NULL,
            cadence_type         text NOT NULL,
            custom_interval_days integer,
            anchor_source        text NOT NULL,
            offset_days          integer NOT NULL DEFAULT 0,
            horizon_months       integer NOT NULL DEFAULT 24,
            description          text NOT NULL DEFAULT '',
            is_active            boolean NOT NULL DEFAULT true,
            created_at           timestamptz NOT NULL DEFAULT now(),
            updated_at           timestamptz NOT NULL DEFAULT now(),
            created_by_user_id   uuid REFERENCES shared.users(id),
            updated_by_user_id   uuid REFERENCES shared.users(id),
            CONSTRAINT ck_calendar_rule_event_type CHECK (event_type IN ('Healthcheck', 'QBR', 'Reminder', 'Consultancy', 'Custom')),
            CONSTRAINT ck_calendar_rule_cadence_type CHECK (cadence_type IN ('Quarterly', 'SemiAnnual', 'Annual', 'CustomDays')),
            CONSTRAINT ck_calendar_rule_anchor_source CHECK (anchor_source IN ('RenewalDate', 'LicenseEndDate', 'Manual')),
            CONSTRAINT ck_calendar_rule_horizon CHECK (horizon_months BETWEEN 1 AND 60),
            CONSTRAINT ck_calendar_rule_custom_days CHECK (custom_interval_days IS NULL OR custom_interval_days BETWEEN 1 AND 1825)
        );

        CREATE TABLE IF NOT EXISTS samsync.calendar_rule_account_settings (
            id                   uuid PRIMARY KEY DEFAULT gen_random_uuid(),
            rule_id              uuid NOT NULL REFERENCES samsync.calendar_schedule_rules(id) ON DELETE CASCADE,
            account_id           uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
            is_omitted           boolean NOT NULL DEFAULT false,
            custom_anchor_date   date,
            stagger_offset_days  integer NOT NULL DEFAULT 0,
            updated_at           timestamptz NOT NULL DEFAULT now(),
            updated_by_user_id   uuid REFERENCES shared.users(id),
            CONSTRAINT uq_calendar_rule_account UNIQUE (rule_id, account_id)
        );

        CREATE TABLE IF NOT EXISTS samsync.calendar_events (
            id                   uuid PRIMARY KEY DEFAULT gen_random_uuid(),
            rule_id              uuid REFERENCES samsync.calendar_schedule_rules(id) ON DELETE CASCADE,
            account_id           uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
            title                text NOT NULL,
            event_type           text NOT NULL,
            scheduled_date       date NOT NULL,
            occurrence_index     integer NOT NULL DEFAULT 0,
            status               text NOT NULL DEFAULT 'Planned',
            is_date_overridden   boolean NOT NULL DEFAULT false,
            notes                text NOT NULL DEFAULT '',
            created_at           timestamptz NOT NULL DEFAULT now(),
            updated_at           timestamptz NOT NULL DEFAULT now(),
            created_by_user_id   uuid REFERENCES shared.users(id),
            updated_by_user_id   uuid REFERENCES shared.users(id),
            CONSTRAINT ck_calendar_event_type CHECK (event_type IN ('Healthcheck', 'QBR', 'Reminder', 'Consultancy', 'Custom')),
            CONSTRAINT ck_calendar_event_status CHECK (status IN ('Planned', 'Confirmed', 'Completed', 'Cancelled'))
        );

        CREATE INDEX IF NOT EXISTS ix_calendar_events_scheduled_date
            ON samsync.calendar_events (scheduled_date);

        CREATE INDEX IF NOT EXISTS ix_calendar_events_account_date
            ON samsync.calendar_events (account_id, scheduled_date);

        CREATE INDEX IF NOT EXISTS ix_calendar_events_rule_account_occ
            ON samsync.calendar_events (rule_id, account_id, occurrence_index);

        INSERT INTO samsync.calendar_schedule_rules (
            id, name, event_type, cadence_type, custom_interval_days, anchor_source, offset_days, horizon_months, description, is_active
        )
        SELECT
            '10000000-0000-0000-0000-000000000101'::uuid,
            'Annual Healthcheck Pre-Planning',
            'Healthcheck',
            'Annual',
            NULL,
            'RenewalDate',
            -60,
            24,
            'Pre-plan annual Snow/SAM Healthcheck consultancy booking 60 days ahead of customer renewal date.',
            true
        WHERE NOT EXISTS (
            SELECT 1 FROM samsync.calendar_schedule_rules WHERE name = 'Annual Healthcheck Pre-Planning'
        );

        INSERT INTO samsync.calendar_schedule_rules (
            id, name, event_type, cadence_type, custom_interval_days, anchor_source, offset_days, horizon_months, description, is_active
        )
        SELECT
            '10000000-0000-0000-0000-000000000102'::uuid,
            'Quarterly Customer QBR',
            'QBR',
            'Quarterly',
            NULL,
            'LicenseEndDate',
            -14,
            24,
            'Quarterly Business Review pre-scheduled relative to each customer license expiry date.',
            true
        WHERE NOT EXISTS (
            SELECT 1 FROM samsync.calendar_schedule_rules WHERE name = 'Quarterly Customer QBR'
        );
        """;

    private const string DocumentGeneratorColumnsSql = """
        DO $$
        BEGIN
            IF to_regclass('samsync.documents') IS NOT NULL THEN
                IF to_regclass('shared.document_templates') IS NOT NULL THEN
                    ALTER TABLE samsync.documents
                        ADD COLUMN IF NOT EXISTS template_id uuid REFERENCES shared.document_templates(id) ON DELETE SET NULL;
                ELSE
                    ALTER TABLE samsync.documents
                        ADD COLUMN IF NOT EXISTS template_id uuid;
                END IF;

                ALTER TABLE samsync.documents
                    ADD COLUMN IF NOT EXISTS custom_fields_json jsonb NOT NULL DEFAULT '{}'::jsonb;

                IF to_regclass('shared.document_snapshots') IS NOT NULL THEN
                    ALTER TABLE samsync.documents
                        ADD COLUMN IF NOT EXISTS frozen_snapshot_id uuid REFERENCES shared.document_snapshots(id) ON DELETE SET NULL;
                ELSE
                    ALTER TABLE samsync.documents
                        ADD COLUMN IF NOT EXISTS frozen_snapshot_id uuid;
                END IF;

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
        END
        $$;
        """;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetService<PlatformDbContext>();
            if (db is null)
            {
                return;
            }

            var conn = db.Database.GetDbConnection();
            if (conn.State != ConnectionState.Open)
            {
                await conn.OpenAsync(cancellationToken);
            }

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = BootstrapSql;
            await cmd.ExecuteNonQueryAsync(cancellationToken);
            logger.LogInformation("Verified shared.api_clients and samsync Page Studio tables.");

            try
            {
                await using var docCmd = conn.CreateCommand();
                docCmd.CommandText = DocumentGeneratorColumnsSql;
                await docCmd.ExecuteNonQueryAsync(cancellationToken);
                logger.LogInformation("Verified samsync.documents Document Generator columns and platform.generated_files constraint.");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Document generator column bootstrap skipped or restricted; ensure db/013_document_generator.sql has been applied.");
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "SchemaBootstrapService encountered an error creating tables.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
