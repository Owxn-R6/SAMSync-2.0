using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #33: PlatformDbContext holds shared.*, samsync.* and platform.* only; orbit.* belongs to OrbitDbContext.</summary>
public sealed class PlatformDbContextSchemaTests
{
    [Fact]
    public void Platform_context_maps_no_orbit_tables_and_orbit_context_maps_only_them()
    {
        using var platform = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres("Host=localhost").Options);
        Assert.All(platform.Model.GetEntityTypes(), e => Assert.Contains(e.GetSchema(), new[] { "shared", "samsync", "platform" }));

        using var orbit = OrbitDbContext.On(platform);
        Assert.All(orbit.Model.GetEntityTypes(), e => Assert.Equal("orbit", e.GetSchema()));
    }
}
