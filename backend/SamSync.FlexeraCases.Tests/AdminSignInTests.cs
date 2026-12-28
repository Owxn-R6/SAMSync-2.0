using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.FlexeraCases.Tests;

public sealed class AdminSignInTests
{
    [Fact]
    public async Task TheAdminSignInWins_AndTheVariablesAreOnlyAFallback()
    {
        var services = new ServiceCollection();
        var name = $"flex-{Guid.NewGuid():N}";
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddSingleton<IConnectorSecretStore, InMemoryConnectorSecretStore>();
        using var p = services.BuildServiceProvider();
        using var scope = p.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var env = new Dictionary<string, string?>
        {
            ["FLEXERA_COMMUNITY_USERNAME"] = "old@example.com",
            ["FLEXERA_COMMUNITY_PASSWORD"] = "old-pass",
            ["AUTO_ENGINE_URL"] = "https://engine.example",
        };

        // No connection, then one without a sign-in: the variables
        Assert.Equal((null, null), await FlexeraCommunitySignIn.FindAsync(scope.ServiceProvider, null, default));
        var connection = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), PlatformType = "FlexeraCommunity", ConnectionName = "Cases", AuthMode = "None", IsEnabled = true,
        };
        db.PlatformConnections.Add(connection);
        await db.SaveChangesAsync();
        Assert.Equal((null, null), await FlexeraCommunitySignIn.FindAsync(scope.ServiceProvider, null, default));

        await p.GetRequiredService<IConnectorSecretStore>().SaveAsync(connection.Id, null, new ConnectorCredentials(Username: "new@example.com", Password: "new-pass"), null);
        connection.HasCredentials = true;
        await db.SaveChangesAsync();
        var (signIn, error) = await FlexeraCommunitySignIn.FindAsync(scope.ServiceProvider, null, default);
        Assert.Null(error);
        Assert.DoesNotContain("new-pass", signIn!.ToString());
        var settings = JobSettings.FromEnvironment(k => env.GetValueOrDefault(k), signIn).Settings!;
        Assert.Equal(("new@example.com", "new-pass", connection.Id), (settings.Username, settings.Password, settings.ConnectionId!.Value));

        // Switched off means off, not "use the old sign-in"
        connection.IsEnabled = false;
        await db.SaveChangesAsync();
        Assert.NotNull((await FlexeraCommunitySignIn.FindAsync(scope.ServiceProvider, null, default)).Error);
    }
}
