using Xunit;
using Admin.Api.Controllers;
using Admin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;

namespace Admin.Api.Tests;

public class DocumentStudioSeederTests
{
    private static DbContextOptions<PlatformDbContext> InMemory() =>
        new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"seed-{Guid.NewGuid():N}").Options;

    private static async Task<int> SeedAndCountLiveAsync(DemoDatabase demo)
    {
        var live = InMemory();
        await using var services = new ServiceCollection()
            .AddScoped(_ => new PlatformDbContext(live))
            .BuildServiceProvider();
        await new DocumentStudioSeederHostedService(
            services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<DocumentStudioSeederHostedService>.Instance,
            demo).StartAsync(default);
        await using var db = new PlatformDbContext(live);
        return await db.DocumentTemplates.CountAsync();
    }

    [Fact]
    public async Task SeedsDemoDatabaseAsWellAsLive()
    {
        var demo = InMemory();

        var liveCount = await SeedAndCountLiveAsync(new DemoDatabase(() => new PlatformDbContext(demo)));

        await using var db = new PlatformDbContext(demo);
        Assert.NotEqual(0, liveCount);
        Assert.Equal(liveCount, await db.DocumentTemplates.CountAsync());
    }

    [Fact]
    public async Task DemoFailureDoesNotStopStartupOrLiveSeeding()
    {
        var liveCount = await SeedAndCountLiveAsync(new DemoDatabase(() => throw new InvalidOperationException("demo down")));

        Assert.NotEqual(0, liveCount);
    }
}
