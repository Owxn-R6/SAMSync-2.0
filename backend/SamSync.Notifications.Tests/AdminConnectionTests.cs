using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Notifications;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Notifications.Tests;

/// <summary>Email comes only from the Admin console's connection (issue #28); the webhook also from its old variable while there is none.</summary>
public sealed class AdminConnectionTests
{
    private static readonly IConfiguration Env = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["SMTP_HOST"] = "old.example.test", // no longer read
        ["NOTIFICATION_WEBHOOK_URL"] = "https://old.example.test/hook",
    }).Build();

    private static ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        var name = $"conn-{Guid.NewGuid():N}";
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddSingleton<IConnectorSecretStore, InMemoryConnectorSecretStore>();
        return services.BuildServiceProvider();
    }

    private static async Task Add(ServiceProvider p, string type, string url, ConnectorCredentials? creds, bool enabled = true)
    {
        using var scope = p.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var connection = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), PlatformType = type, ConnectionName = type, BaseUrl = url, AuthMode = "None",
            TenantOrSiteKey = "alerts@example.test", IsEnabled = enabled, HasCredentials = creds is not null,
        };
        db.PlatformConnections.Add(connection);
        await db.SaveChangesAsync();
        if (creds is not null) await p.GetRequiredService<IConnectorSecretStore>().SaveAsync(connection.Id, null, creds, null);
    }

    private static SmtpNotificationChannel Smtp(ServiceProvider p)
        => new(NullLogger<SmtpNotificationChannel>.Instance, p.GetRequiredService<IServiceScopeFactory>());

    private static WebhookNotificationChannel Webhook(ServiceProvider p)
        => new(null!, Env, NullLogger<WebhookNotificationChannel>.Instance, p.GetRequiredService<IServiceScopeFactory>());

    [Fact]
    public async Task WithNoConnection_EmailIsOff_AndOnlyTheWebhookVariableStillWorks()
    {
        using var p = Provider();
        Assert.Null(await Smtp(p).SettingsAsync());
        Assert.False(await Smtp(p).IsConfiguredAsync());
        Assert.False(await new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance).IsConfiguredAsync());
        Assert.True(await Webhook(p).IsConfiguredAsync());
    }

    [Fact]
    public async Task TheAdminConnection_WinsOverTheVariables()
    {
        using var p = Provider();
        await Add(p, "Smtp", "smtp://mail.example.test:2525", new ConnectorCredentials(Username: "u", Password: "p"));
        Assert.Equal(new SmtpSettings("mail.example.test", 2525, "u", "p", "alerts@example.test", true), await Smtp(p).SettingsAsync());
    }

    [Fact]
    public async Task ASwitchedOffConnection_TurnsTheChannelOff_InsteadOfFallingBack()
    {
        using var p = Provider();
        await Add(p, "Smtp", "smtp://mail.example.test", null, enabled: false);
        await Add(p, "NotificationWebhook", "https://hooks.example.test", new ConnectorCredentials(ApiKey: "https://hooks.example.test/x"), enabled: false);
        Assert.False(await Smtp(p).IsConfiguredAsync());
        Assert.False(await Webhook(p).IsConfiguredAsync());
    }
}
