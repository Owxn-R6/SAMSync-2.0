using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.SharedData;

namespace SamSync.FlexeraCases;

/// <summary>The Flexera Community sign-in saved on the Admin console's "Support cases" connection.</summary>
public sealed record AdminSignIn(Guid ConnectionId, string Username, string Password)
{
    public override string ToString() => $"AdminSignIn {{ ConnectionId = {ConnectionId} }}";

    /// <summary>Both null: the connection has no sign-in yet (or the job has no database), so there is nothing to sign in with.</summary>
    public static async Task<(AdminSignIn? SignIn, string? Error)> FindAsync(IServiceProvider services, Guid? connectionId, CancellationToken ct)
    {
        var admin = await AdminConnections.FindAsync(services, FlexeraCommunityConnectorAdapter.Platform, connectionId, ct);
        if (admin is null) return (null, null);
        if (!admin.Connection.IsEnabled) return (null, "The Flexera Community connection is switched off in the Admin console.");
        if (admin.Credentials is not { } saved) return (null, null);
        return string.IsNullOrWhiteSpace(saved.Username) || string.IsNullOrEmpty(saved.Password)
            ? (null, "The Flexera Community connection needs both a username and a password.")
            : (new AdminSignIn(admin.Connection.Id, saved.Username.Trim(), saved.Password), null);
    }

    /// <summary>Reads it with the job's own database and secret store settings (the automation engine's).</summary>
    public static async Task<(AdminSignIn? SignIn, string? Error)> FromEnvironmentAsync(CancellationToken ct)
    {
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var database = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(database)) return (null, null);

        var services = new ServiceCollection();
        services.AddPlatformPostgres(database);
        services.AddConnectorSecretStore(configuration);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        Guid? id = Guid.TryParse(configuration["FLEXERA_CONNECTION_ID"], out var parsed) ? parsed : null;
        try
        {
            return await FindAsync(scope.ServiceProvider, id, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The type only: a database or key error's text can hold connection details
            return (null, $"Couldn't read the Flexera Community connection: {ex.GetType().Name}.");
        }
    }
}
