using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Connectors;

/// <summary>A connection set up in the Admin console, with its saved sign-in (only read when it's switched on).</summary>
public sealed record AdminConnection(SharedPlatformConnection Connection, ConnectorCredentials? Credentials);

public static class AdminConnections
{
    /// <summary>
    /// The connection an app or job uses for one platform: a switched-on one first, then one with a sign-in, then the oldest.
    /// Null means none has been added (or there's no database), the only case where a caller may fall back to its old
    /// environment variables. A switched-off connection is returned, so switching it off really stops the feature.
    /// Throws when a saved sign-in can't be read, so a broken secret store is never mistaken for "not set up".
    /// </summary>
    public static async Task<AdminConnection?> FindAsync(
        IServiceProvider services, string platformType, Guid? connectionId = null, CancellationToken ct = default)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null) return null;

        var connection = await db.PlatformConnections.AsNoTracking()
            .Where(c => c.PlatformType == platformType && c.ArchivedAt == null && (connectionId == null || c.Id == connectionId))
            .OrderByDescending(c => c.IsEnabled).ThenByDescending(c => c.HasCredentials).ThenBy(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (connection is null) return null;
        if (!connection.IsEnabled || !connection.HasCredentials) return new AdminConnection(connection, null);

        var credentials = await services.GetRequiredService<IConnectorSecretStore>()
            .GetAsync(connection.Id, connection.KeyVaultSecretRef, ct)
            ?? throw new InvalidOperationException($"The saved sign-in of the {platformType} connection couldn't be read.");
        return new AdminConnection(connection, credentials);
    }
}
