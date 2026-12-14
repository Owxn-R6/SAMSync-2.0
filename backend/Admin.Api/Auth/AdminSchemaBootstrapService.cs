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
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AdminSchemaBootstrapService encountered an error verifying shared tables.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
