#nullable enable
using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.SnowAtlasHealth;

public static class SnowAtlasHealthServiceCollectionExtensions
{
    /// <summary>
    /// Adds the Snow Atlas connector (ORBIT's reader) and its health scorer. Call after AddConnectorPlatform.
    /// SNOW_ATLAS_REAL_TENANTS=true lets real tenants be read (off until the security sign-off).
    /// SNOW_ATLAS_LICENCES_ENABLED=true also reads their platform licences (off: the address isn't confirmed yet, issue #435).
    /// </summary>
    public static IServiceCollection AddSnowAtlasHealth(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = new SnowAtlasHealthOptions
        {
            AllowRealTenants = string.Equals(configuration["SNOW_ATLAS_REAL_TENANTS"]?.Trim(), "true", StringComparison.OrdinalIgnoreCase),
            ReadLicences = string.Equals(configuration["SNOW_ATLAS_LICENCES_ENABLED"]?.Trim(), "true", StringComparison.OrdinalIgnoreCase),
        };

        services.AddSingleton(options);
        services.AddSingleton<IConnectorAdapter>(sp => new SnowAtlasHealthAdapter(sp.GetRequiredService<OutboundUrlValidator>(), options));
        return services;
    }
}
