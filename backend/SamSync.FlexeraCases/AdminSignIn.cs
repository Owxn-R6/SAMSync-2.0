using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.SharedData;

namespace SamSync.FlexeraCases;

/// <summary>
/// The sign-in: from the engine with the job's own key (issue #666), or, while FLEXERA_JOB_KEY isn't set, from the
/// database with the job's own connection and secret store settings.
/// </summary>
public static class AdminSignIn
{
    /// <summary>Reads it with the job's own database and secret store settings (the automation engine's).</summary>
    public static async Task<(FlexeraCommunitySignIn? SignIn, string? Error)> FromEnvironmentAsync(CancellationToken ct)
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
            return await FlexeraCommunitySignIn.FindAsync(scope.ServiceProvider, id, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The type only: a database or key error's text can hold connection details
            return (null, $"Couldn't read the Flexera Community connection: {ex.GetType().Name}.");
        }
    }
}
