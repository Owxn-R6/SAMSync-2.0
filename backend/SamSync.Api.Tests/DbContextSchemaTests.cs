using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issues #33 and #579: each context maps only its own schemas; orbit.* belongs to OrbitDbContext.</summary>
public sealed class DbContextSchemaTests
{
    private const string Fake = "Host=localhost";

    private static DbContextOptions<T> Options<T>() where T : DbContext => new DbContextOptionsBuilder<T>().UseSharedPostgres(Fake).Options;

    private static IEnumerable<string?> Schemas(DbContext db) => db.Model.GetEntityTypes().Select(e => e.GetSchema()).Distinct().Order();

    [Fact]
    public void Each_context_maps_only_its_schemas()
    {
        using var shared = new SharedDbContext(Options<SharedDbContext>());
        using var platform = new PlatformDbContext(Options<PlatformDbContext>());
        using var samsync = new SamSyncDbContext(Options<SamSyncDbContext>());
        using var orbit = OrbitDbContext.On(samsync);

        Assert.Equal(["shared"], Schemas(shared));
        Assert.Equal(["platform", "shared"], Schemas(platform));
        Assert.Equal(["platform", "samsync", "shared"], Schemas(samsync));
        Assert.Equal(["orbit"], Schemas(orbit));
    }

    [Fact]
    public void Demo_mode_wiring_hands_libraries_the_same_context_as_the_app()
    {
        using var provider = new ServiceCollection().AddSharedPostgresWithDemoMode(Fake, null).BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<ActiveDataMode>().Set(DataModes.Live);

        Assert.Same(scope.ServiceProvider.GetRequiredService<SamSyncDbContext>(), scope.ServiceProvider.GetRequiredService<PlatformDbContext>());
        Assert.Same(scope.ServiceProvider.GetLiveSamSyncDb(), scope.ServiceProvider.GetLivePlatformDb());
    }
}
