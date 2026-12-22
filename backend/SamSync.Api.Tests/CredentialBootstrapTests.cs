using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class CredentialBootstrapTests
{
    private static async Task<(int Users, int Credentials)> RunAsync(string adminEmails)
    {
        var name = Guid.NewGuid().ToString();
        await using var services = new ServiceCollection()
            .AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(name))
            .BuildServiceProvider();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AUTH_BOOTSTRAP_PASSWORD"] = "Temporary-Pass-123",
                ["Bootstrap:AdminEmails"] = adminEmails,
            })
            .Build();
        var service = new CredentialBootstrapService(
            services.GetRequiredService<IServiceScopeFactory>(), configuration, NullLogger<CredentialBootstrapService>.Instance);

        // Twice: a restart must not add anything again
        for (var i = 0; i < 2; i++)
        {
            await service.StartAsync(CancellationToken.None);
            await service.ExecuteTask!;
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        Assert.All(await db.Users.ToListAsync(), u => Assert.Equal(Roles.Admin, u.AppRole));
        return (await db.Users.CountAsync(), await db.LocalCredentials.CountAsync(c => c.MustChangePassword));
    }

    [Fact]
    public async Task Configured_emails_get_an_admin_account() =>
        Assert.Equal((2, 2), await RunAsync("first@example.com, second@example.com"));

    [Fact]
    public async Task Nothing_happens_when_no_emails_are_configured() =>
        Assert.Equal((0, 0), await RunAsync(""));
}
