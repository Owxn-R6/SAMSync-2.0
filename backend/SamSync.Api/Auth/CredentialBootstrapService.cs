using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Auth;

public sealed class CredentialBootstrapService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<CredentialBootstrapService> logger) : IHostedService
{
    private static readonly string[] BootstrapEmails =
    [
        "OwenHa@softcat.com",
        "RobinHi@softcat.com",
    ];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var bootstrapPassword = configuration["AUTH_BOOTSTRAP_PASSWORD"];
        if (string.IsNullOrWhiteSpace(bootstrapPassword))
        {
            logger.LogInformation("AUTH_BOOTSTRAP_PASSWORD not configured; skipping local credential bootstrap.");
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<PlatformDbContext>();
            if (db is null)
            {
                return;
            }

            var createdCount = 0;
            var now = DateTimeOffset.UtcNow;

            foreach (var email in BootstrapEmails)
            {
                var user = await db.Users.AsNoTracking()
                    .FirstOrDefaultAsync(
                        u => u.Email == email && u.IsActive && u.ArchivedAt == null,
                        cancellationToken);

                if (user is null)
                {
                    logger.LogWarning("Bootstrap user {Email} not found in shared.users.", email);
                    continue;
                }

                var exists = await db.LocalCredentials.AsNoTracking()
                    .AnyAsync(c => c.UserId == user.Id, cancellationToken);

                if (exists)
                {
                    continue;
                }

                db.LocalCredentials.Add(new SharedLocalCredential
                {
                    UserId = user.Id,
                    PasswordHash = PasswordHashing.HashPassword(bootstrapPassword),
                    MustChangePassword = true,
                    FailedAttempts = 0,
                    PasswordUpdatedAt = now,
                    UpdatedAt = now,
                });
                createdCount++;
            }

            if (createdCount > 0)
            {
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Bootstrapped initial local credentials for {Count} user(s).", createdCount);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CredentialBootstrapService failed during startup.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
