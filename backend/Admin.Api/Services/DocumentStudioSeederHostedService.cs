using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;

namespace Admin.Api.Services;

/// <summary>
/// Idempotently seeds the default Softcat theme, raster brand assets, 36+ PowerApps
/// reusable section blocks, and 6 document templates when PostgreSQL is configured.
/// Gracefully logs a warning if Postgres is unreachable (e.g., isolated test environments).
/// </summary>
public sealed class DocumentStudioSeederHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<DocumentStudioSeederHostedService> logger) : IHostedService
{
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

            await DefaultPowerAppsTemplateSeeder.SeedDatabaseAsync(db, cancellationToken);
            logger.LogInformation("Document Studio default themes, assets, sections, and templates verified.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "DocumentStudioSeederHostedService skipped seeding (PostgreSQL unreachable or schema not yet migrated).");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
