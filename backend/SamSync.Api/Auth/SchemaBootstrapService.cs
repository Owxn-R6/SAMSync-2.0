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
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "SchemaBootstrapService encountered an error creating tables.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
