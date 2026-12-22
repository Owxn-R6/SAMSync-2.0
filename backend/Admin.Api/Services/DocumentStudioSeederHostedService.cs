using Admin.Api.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;

namespace Admin.Api.Services;

/// <summary>
/// Idempotently seeds the default Softcat theme, raster brand assets, 36+ PowerApps
/// reusable section blocks, and 6 document templates when PostgreSQL is configured,
/// into the live database and, when ConnectionStrings__Demo is set, the demo database.
/// Gracefully logs a warning if either is unreachable (e.g., isolated test environments).
/// </summary>
public sealed class DocumentStudioSeederHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<DocumentStudioSeederHostedService> logger,
    DemoDatabase? demoDatabase = null) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await SeedAsync("live", () => scope.ServiceProvider.GetService<PlatformDbContext>(), cancellationToken);
        if (demoDatabase is not null)
        {
            await SeedAsync("demo", demoDatabase.Open, cancellationToken, dispose: true);
        }
    }

    private async Task SeedAsync(string database, Func<PlatformDbContext?> open, CancellationToken ct, bool dispose = false)
    {
        PlatformDbContext? db = null;
        try
        {
            db = open();
            if (db is null)
            {
                return;
            }

            await DefaultPowerAppsTemplateSeeder.SeedDatabaseAsync(db, ct);
            logger.LogInformation("Document Studio default themes, assets, sections, and templates verified ({Database} database).", database);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "DocumentStudioSeederHostedService skipped seeding the {Database} database (PostgreSQL unreachable or schema not yet migrated).",
                database);
        }
        finally
        {
            // The demo context isn't owned by the DI scope; the live one is.
            if (dispose && db is not null) await db.DisposeAsync();
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
