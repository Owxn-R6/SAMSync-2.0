using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #140: the live/demo data switch fails closed and never mixes the two databases.</summary>
public sealed class DataModeTests
{
    private const string Live = "Host=live.invalid;Database=samsync_orbit_dev";
    private const string Demo = "Host=live.invalid;Database=samsync_orbit_demo";

    private static async Task<(int status, string? header, string? mode)> RunMiddleware(Func<CancellationToken, Task<string?>> read)
    {
        var services = new ServiceCollection()
            .AddSingleton(new DataModeReader(read))
            .AddScoped<ActiveDataMode>()
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Response.Body = new MemoryStream();
        string? seen = null;
        var middleware = new DataModeMiddleware(c =>
        {
            seen = c.RequestServices.GetRequiredService<ActiveDataMode>().Current;
            return Task.CompletedTask;
        }, NullLogger<DataModeMiddleware>.Instance);
        await middleware.InvokeAsync(context);
        return (context.Response.StatusCode, context.Response.Headers[DataModeMiddleware.Header].FirstOrDefault(), seen);
    }

    [Theory]
    [InlineData("live")]
    [InlineData("demo")]
    public async Task Middleware_sets_the_request_mode_from_the_switch(string mode)
    {
        var (status, header, seen) = await RunMiddleware(_ => Task.FromResult<string?>(mode));
        Assert.Equal(200, status);
        Assert.Equal(mode, header);
        Assert.Equal(mode, seen);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("staging")]
    public async Task Middleware_refuses_with_503_when_the_mode_is_missing_or_unknown(string? stored)
    {
        var (status, _, seen) = await RunMiddleware(_ => Task.FromResult(stored));
        Assert.Equal(503, status);
        Assert.Null(seen);
    }

    [Fact]
    public async Task Middleware_refuses_with_503_when_the_live_database_is_unreachable()
    {
        var (status, _, seen) = await RunMiddleware(_ => throw new TimeoutException());
        Assert.Equal(503, status);
        Assert.Null(seen);
    }

    [Fact]
    public void An_unresolved_request_mode_fails_closed()
    {
        var active = new ActiveDataMode();
        Assert.Throws<DataModeUnavailableException>(() => active.Current);
        Assert.Throws<DataModeUnavailableException>(() => active.Set("staging"));
    }

    private static ServiceProvider Registered(string? demoConnection)
        => new ServiceCollection().AddSharedPostgresWithDemoMode(Live, demoConnection).BuildServiceProvider();

    [Fact]
    public void Customer_data_follows_the_mode_but_sign_in_always_uses_live()
    {
        using var services = Registered(Demo);
        using (var scope = services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ActiveDataMode>().Set(DataModes.Demo);
            Assert.Equal(SharedDataServiceCollectionExtensions.Capped(Demo), scope.ServiceProvider.GetRequiredService<SamSyncDbContext>().Database.GetConnectionString());
            Assert.Equal(SharedDataServiceCollectionExtensions.Capped(Live), scope.ServiceProvider.GetLivePlatformDb()!.Database.GetConnectionString());
        }
        using (var scope = services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ActiveDataMode>().Set(DataModes.Live);
            Assert.Equal(SharedDataServiceCollectionExtensions.Capped(Live), scope.ServiceProvider.GetRequiredService<SamSyncDbContext>().Database.GetConnectionString());
        }
    }

    [Fact]
    public void Demo_mode_without_a_demo_database_or_without_a_resolved_mode_never_falls_back_to_live()
    {
        using var services = Registered(demoConnection: null);
        using (var scope = services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ActiveDataMode>().Set(DataModes.Demo);
            Assert.Throws<DataModeUnavailableException>(() => scope.ServiceProvider.GetRequiredService<SamSyncDbContext>());
        }
        using (var scope = services.CreateScope())
        {
            Assert.Throws<DataModeUnavailableException>(() => scope.ServiceProvider.GetRequiredService<SamSyncDbContext>());
        }
    }

    private static SamSyncDbContext InMemory(string name)
        => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(name).Options);

    [Fact]
    public async Task Staff_mirror_leaves_the_made_up_demo_staff_alone()
    {
        var seed = Guid.Parse($"{DemoUserMirror.SeedStaffIdPrefix}01");
        var real = Guid.NewGuid();
        await using var live = InMemory($"live-{Guid.NewGuid():N}");
        await using var demo = InMemory($"demo-{Guid.NewGuid():N}");
        live.Users.AddRange(new SharedUser { Id = seed, FullName = "Old Seed", Email = "seed@dev.example", IsActive = false, ArchivedAt = DateTimeOffset.UtcNow },
            new SharedUser { Id = real, FullName = "Real Person", Email = "real@corp.example", IsActive = false, ArchivedAt = DateTimeOffset.UtcNow });
        demo.Users.AddRange(new SharedUser { Id = seed, FullName = "Made Up", Email = "seed@dev.example" },
            new SharedUser { Id = real, FullName = "Real Person", Email = "real@corp.example" });
        await live.SaveChangesAsync();
        await demo.SaveChangesAsync();

        Assert.Equal(1, await DemoUserMirror.SyncAsync(live, demo));

        var kept = await demo.Users.AsNoTracking().SingleAsync(u => u.Id == seed);
        Assert.Equal(("Made Up", true, null), (kept.FullName, kept.IsActive, kept.ArchivedAt));
        Assert.False((await demo.Users.AsNoTracking().SingleAsync(u => u.Id == real)).IsActive);
    }

    [Fact]
    public async Task Staff_mirror_copies_people_but_never_credentials_and_live_wins_an_email_clash()
    {
        var id = Guid.NewGuid();
        await using var live = InMemory($"live-{Guid.NewGuid():N}");
        await using var demo = InMemory($"demo-{Guid.NewGuid():N}");
        live.Users.Add(new SharedUser { Id = id, FullName = "Real Person", Email = "real@corp.example", AppRole = "Lead" });
        live.LocalCredentials.Add(new SharedLocalCredential { UserId = id, PasswordHash = "secret-hash" });
        var madeUp = new SharedUser { Id = Guid.NewGuid(), FullName = "Made Up", Email = "real@corp.example" };
        demo.Users.Add(madeUp);
        await live.SaveChangesAsync();
        await demo.SaveChangesAsync();

        Assert.Equal(1, await DemoUserMirror.SyncAsync(live, demo));
        Assert.Equal(0, await DemoUserMirror.SyncAsync(live, demo));

        var copied = await demo.Users.AsNoTracking().SingleAsync(u => u.Id == id);
        Assert.Equal(("Real Person", "real@corp.example", "Lead"), (copied.FullName, copied.Email, copied.AppRole));
        Assert.Empty(demo.LocalCredentials);
        Assert.EndsWith("@demo.invalid", (await demo.Users.AsNoTracking().SingleAsync(u => u.Id == madeUp.Id)).Email);
    }

    [Fact]
    public async Task Reference_mirror_copies_and_updates_live_rows_and_keeps_demo_only_ones()
    {
        await using var live = InMemory($"live-{Guid.NewGuid():N}");
        await using var demo = InMemory($"demo-{Guid.NewGuid():N}");
        var product = new SharedProduct { Id = Guid.NewGuid(), ProductName = "Core" };
        live.Products.Add(product);
        live.DocumentTemplates.Add(new DocumentTemplate { Id = Guid.NewGuid(), TemplateKey = "hc", Name = "Healthcheck", DocumentType = "Custom" });
        live.CalendarScheduleRules.Add(new SamCalendarScheduleRule { Id = Guid.NewGuid(), Name = "QBR" });
        var demoOnly = new SharedProduct { Id = Guid.NewGuid(), ProductName = "Demo only" };
        demo.Products.Add(demoOnly);
        await live.SaveChangesAsync();
        await demo.SaveChangesAsync();

        Assert.Equal(3, await DemoReferenceMirror.SyncAsync(live, demo));
        Assert.Equal(0, await DemoReferenceMirror.SyncAsync(live, demo));
        product.ProductName = "Core 2";
        live.Products.Update(product);
        await live.SaveChangesAsync();
        Assert.Equal(1, await DemoReferenceMirror.SyncAsync(live, demo));

        Assert.Equal(["Core 2", "Demo only"], (await demo.Products.AsNoTracking().Select(p => p.ProductName).ToListAsync()).Order());
        Assert.Equal("hc", (await demo.DocumentTemplates.AsNoTracking().SingleAsync()).TemplateKey);
        Assert.Single(demo.CalendarScheduleRules);
    }
}
