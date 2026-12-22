using SamSyncOrbit.SharedData.Auth;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Auth;

public sealed class CredentialBootstrapService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<CredentialBootstrapService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        // Who gets a first sign-in is per deployment, never kept in the repo. Comma-separated; env var Bootstrap__AdminEmails.
        var adminEmails = (configuration["Bootstrap:AdminEmails"] ?? "")
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (adminEmails.Length == 0)
        {
            logger.LogInformation("Bootstrap:AdminEmails not configured; skipping local credential bootstrap.");
            return;
        }

        var bootstrapPassword = configuration["AUTH_BOOTSTRAP_PASSWORD"];
        if (string.IsNullOrWhiteSpace(bootstrapPassword))
        {
            logger.LogInformation("AUTH_BOOTSTRAP_PASSWORD not configured; skipping local credential bootstrap.");
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetLivePlatformDb();
            if (db is null)
            {
                return;
            }

            var createdCount = 0;
            var now = DateTimeOffset.UtcNow;

            foreach (var email in adminEmails)
            {
                var user = await db.Users.AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Email == email, stoppingToken);

                if (user is null)
                {
                    // A new database has nobody in it yet
                    user = new SharedUser { Id = Guid.NewGuid(), FullName = email.Split('@')[0], Email = email, AppRole = Roles.Admin };
                    db.Users.Add(user);
                }
                else if (!user.IsActive || user.ArchivedAt != null)
                {
                    logger.LogWarning("Bootstrap user {UserId} is inactive or archived; skipping.", user.Id);
                    continue;
                }

                var exists = await db.LocalCredentials.AsNoTracking()
                    .AnyAsync(c => c.UserId == user.Id, stoppingToken);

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
                await db.SaveChangesAsync(stoppingToken);
                logger.LogInformation("Bootstrapped initial local credentials for {Count} user(s).", createdCount);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "CredentialBootstrapService failed during startup.");
        }
    }
}
