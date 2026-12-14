using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orbit.Api.Auth;
using Orbit.Api.Controllers;
using Orbit.Api.Data;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace Orbit.Api.Tests;

public sealed class AdversarialOrbitApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task ReadOnlyUser_WithDashboardHeader_AndActiveServiceNow_IsBlocked403_OnRaiseCaseAndPlanCase()
    {
        var spyDispatcher = new SpyOutboundSyncDispatcher();
        var fakeGateway = new FakeServiceNowGateway(Guid.NewGuid());

        using var customFactory = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IOutboundSyncDispatcher>();
                services.RemoveAll<IOrbitServiceNowGateway>();
                services.AddSingleton<IOutboundSyncDispatcher>(spyDispatcher);
                services.AddSingleton<IOrbitServiceNowGateway>(fakeGateway);
            });
        });

        var client = customFactory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dashboard", "1");
        client.DefaultRequestHeaders.Add("X-Dev-Role", Roles.ReadOnly);

        var raiseRes = await client.PostAsJsonAsync("/api/raise-case", new
        {
            key = "atlas:contoso-pharma",
            title = "Should be forbidden for ReadOnly"
        });
        Assert.Equal(HttpStatusCode.Forbidden, raiseRes.StatusCode);

        var planRes = await client.PostAsJsonAsync("/api/engagement/plan-case", new
        {
            id = "contoso-pharma",
            entryId = "plan-1",
            title = "Should be forbidden for ReadOnly"
        });
        Assert.Equal(HttpStatusCode.Forbidden, planRes.StatusCode);

        Assert.Empty(spyDispatcher.Requests);
        Assert.Equal(0, fakeGateway.CreatedCount);
    }

    [Fact]
    public async Task AdminUser_WithoutDashboardHeader_IsRejected403_OnRaiseCaseAndPlanCase()
    {
        var spyDispatcher = new SpyOutboundSyncDispatcher();
        var fakeGateway = new FakeServiceNowGateway(Guid.NewGuid());

        using var customFactory = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IOutboundSyncDispatcher>();
                services.RemoveAll<IOrbitServiceNowGateway>();
                services.AddSingleton<IOutboundSyncDispatcher>(spyDispatcher);
                services.AddSingleton<IOrbitServiceNowGateway>(fakeGateway);
            });
        });

        var client = customFactory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", Roles.Admin);

        var raiseRes = await client.PostAsJsonAsync("/api/raise-case", new { key = "atlas:contoso-pharma", title = "CSRF probe" });
        Assert.Equal(HttpStatusCode.Forbidden, raiseRes.StatusCode);

        var planRes = await client.PostAsJsonAsync("/api/engagement/plan-case", new { id = "contoso-pharma", entryId = "e1" });
        Assert.Equal(HttpStatusCode.Forbidden, planRes.StatusCode);

        Assert.Empty(spyDispatcher.Requests);
        Assert.Equal(0, fakeGateway.CreatedCount);
    }

    private sealed class SpyOutboundSyncDispatcher : IOutboundSyncDispatcher
    {
        public List<OutboundSyncJobRequest> Requests { get; } = [];

        public Task<Guid> EnqueueAsync(OutboundSyncJobRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return Task.FromResult(Guid.NewGuid());
        }
    }

    private sealed class FakeServiceNowGateway(Guid connectionId) : IOrbitServiceNowGateway
    {
        public int CreatedCount { get; private set; }

        public Task<Guid?> FindActiveConnectionIdAsync(Guid? accountId, CancellationToken ct = default)
            => Task.FromResult<Guid?>(connectionId);

        public Task<Guid?> ResolveAccountIdAsync(string? key, string? name, CancellationToken ct = default)
            => Task.FromResult<Guid?>(null);

        public Task<Guid> CreateLocalCaseAsync(Guid? accountId, string shortDescription, string description, string priority, OrbitActor actor, CancellationToken ct = default)
        {
            CreatedCount++;
            return Task.FromResult(Guid.NewGuid());
        }
    }
}
