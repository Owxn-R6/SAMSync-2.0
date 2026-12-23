using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors;

public static class ConnectorPlatformServiceCollectionExtensions
{
    public static IServiceCollection AddConnectorSecretStore(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(configuration);

        var keyVaultUrl = configuration["KEY_VAULT_URL"]?.Trim();
        var pgConnection = configuration.GetConnectionString("Default")?.Trim();

        if (!string.IsNullOrEmpty(keyVaultUrl))
        {
            services.TryAddSingleton<IKeyVaultSecretClient>(_ => new AzureKeyVaultSecretClient(keyVaultUrl));
            services.TryAddScoped<IConnectorSecretStore, KeyVaultConnectorSecretStore>();
        }
        else if (!string.IsNullOrEmpty(pgConnection))
        {
            services.TryAddScoped<IConnectorSecretStore, EncryptedPostgresConnectorSecretStore>();
        }
        else
        {
            services.TryAddSingleton<IConnectorSecretStore, InMemoryConnectorSecretStore>();
        }

        return services;
    }

    public static IServiceCollection AddConnectorPlatform(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddConnectorSecretStore(configuration);

        services.TryAddSingleton<IDnsResolver, SystemDnsResolver>();
        services.TryAddSingleton<OutboundUrlValidator>();
        services.TryAddSingleton<IConnectorHttpClientFactory, ValidatedSocketsHttpClientFactory>();

        services.AddSingleton<IConnectorAdapter, ServiceNowConnectorAdapter>();
        services.AddSingleton<IConnectorAdapter, SnowSlmConnectorAdapter>();
        services.AddSingleton<IConnectorAdapter, AternityConnectorAdapter>();
        services.AddSingleton<IConnectorAdapter, FlexeraCcoConnectorAdapter>();
        services.AddSingleton<IConnectorAdapter, XensamConnectorAdapter>();
        services.AddSingleton<IConnectorAdapter>(sp =>
            new FlexeraDocsConnectorAdapter(
                sp.GetRequiredService<OutboundUrlValidator>(),
                sp.GetRequiredService<IConnectorHttpClientFactory>()));
        services.AddSingleton<IConnectorAdapter>(sp =>
            new FlexeraCommunityConnectorAdapter(
                sp.GetRequiredService<OutboundUrlValidator>(),
                sp.GetRequiredService<IConnectorHttpClientFactory>()));
        services.AddSingleton<IConnectorAdapter>(sp =>
            new GenericRestOAuth2ConnectorAdapter(
                sp.GetRequiredService<OutboundUrlValidator>(),
                sp.GetRequiredService<IConnectorHttpClientFactory>(),
                "CustomRest"));
        services.AddSingleton<IConnectorAdapter>(sp =>
            new GenericRestOAuth2ConnectorAdapter(
                sp.GetRequiredService<OutboundUrlValidator>(),
                sp.GetRequiredService<IConnectorHttpClientFactory>(),
                "FlexeraOne"));

        services.AddSingleton<IConnectorAdapter, SmtpConnectorAdapter>();
        services.AddSingleton<IConnectorAdapter, NotificationWebhookConnectorAdapter>();
        services.AddSingleton<IConnectorAdapter, OutgoingWebhookConnectorAdapter>();
        services.AddSingleton<IConnectorAdapter, AzureOpenAiConnectorAdapter>();

        services.TryAddSingleton<IConnectorAdapterRegistry, ConnectorAdapterRegistry>();

        return services;
    }
}
