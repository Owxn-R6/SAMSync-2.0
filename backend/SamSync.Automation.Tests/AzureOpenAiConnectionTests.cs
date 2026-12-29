using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Automation;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

public sealed class AzureOpenAiConnectionTests
{
    [Fact]
    public async Task TheAdminConnectionWins_TheSettingsAreOnlyAFallback()
    {
        var services = new ServiceCollection();
        var name = $"aoai-{Guid.NewGuid():N}";
        services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(name));
        services.ForwardPlatformDbContext();
        using var p = services.BuildServiceProvider();
        var env = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AzureOpenAI:Endpoint"] = "https://old.openai.azure.com/",
            ["AzureOpenAI:Deployment"] = "old",
        }).Build();
        var summarizer = new AzureOpenAiCaseSummarizer(null!, env, p.GetRequiredService<IServiceScopeFactory>());

        Assert.Equal(("https://old.openai.azure.com", "old"), await summarizer.TargetAsync());

        using var scope = p.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var connection = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), PlatformType = "AzureOpenAI", ConnectionName = "AI", AuthMode = "None",
            BaseUrl = "https://new.openai.azure.com", TenantOrSiteKey = "gpt", IsEnabled = true,
        };
        db.PlatformConnections.Add(connection);
        await db.SaveChangesAsync();
        Assert.Equal(("https://new.openai.azure.com", "gpt"), await summarizer.TargetAsync());

        connection.IsEnabled = false;
        await db.SaveChangesAsync();
        Assert.False(await summarizer.IsConfiguredAsync());
    }

    [Theory]
    [InlineData("https://name.openai.azure.com", true)]
    [InlineData("https://name.cognitiveservices.azure.com/", true)]
    [InlineData("http://name.openai.azure.com", false)]
    [InlineData("https://evil.example/?x=.openai.azure.com", false)]
    [InlineData("https://name.openai.azure.com.evil.example", false)]
    public void TheManagedIdentityTokenOnlyGoesToAzure(string url, bool allowed)
        => Assert.Equal(allowed, AzureOpenAiConnectorAdapter.IsAllowedEndpoint(url));
}
