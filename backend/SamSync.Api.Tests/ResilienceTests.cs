using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issues #28 and #29: database retries, ProblemDetails for unhandled errors, and a transactional outbox.</summary>
public sealed class ResilienceTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Fake = "Host=db.invalid;Database=x;Username=x;Password=x";

    [Fact]
    public void Every_platform_database_registration_retries()
    {
        var services = new ServiceCollection().AddSharedPostgres(Fake);
        var demoAware = new ServiceCollection().AddSharedPostgresWithDemoMode(Fake, null);
        using var pooled = services.BuildServiceProvider().CreateScope();
        using var switching = demoAware.BuildServiceProvider().CreateScope();
        switching.ServiceProvider.GetRequiredService<ActiveDataMode>().Set(DataModes.Live);

        Assert.All(new[]
        {
            pooled.ServiceProvider.GetRequiredService<PlatformDbContext>(),
            switching.ServiceProvider.GetRequiredService<PlatformDbContext>(),
            switching.ServiceProvider.GetLivePlatformDb()!,
        }, db => Assert.True(db.Database.CreateExecutionStrategy().RetriesOnFailure));
    }

    public class ThrowingRepository : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException("secret-detail Host=db.internal");
    }

    [Fact]
    public async Task An_unhandled_error_is_problem_details_without_the_exception()
    {
        await using var app = factory.WithWebHostBuilder(b =>
        {
            // #218: without a database the API only starts in local Development. UseExceptionHandler runs inside
            // the developer exception page, so this still checks that no exception text gets out.
            b.UseSetting("environment", "Development");
            b.ConfigureTestServices(s => s.AddScoped(_ => DispatchProxy.Create<ISamSyncRepository, ThrowingRepository>()));
        });
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");

        var res = await client.GetAsync("/api/accounts");

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("secret-detail", await res.Content.ReadAsStringAsync());
    }

    private sealed class SavedTogether : SaveChangesInterceptor
    {
        public List<Type[]> Saves { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var added = eventData.Context!.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).Select(e => e.Entity.GetType()).ToArray();
            if (added.Length > 0) Saves.Add(added);
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task The_outbox_event_is_saved_with_the_change_that_caused_it()
    {
        var saved = new SavedTogether();
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"outbox-{Guid.NewGuid():N}").AddInterceptors(saved).Options);
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null!);

        // #193 removed bugs and features, so this uses project create, which publishes the same way
        await repo.CreateProjectAsync(new ConsultancyProject { AccountId = Guid.NewGuid().ToString(), ProjectName = "p" }, "lead@example.test");

        var only = Assert.Single(saved.Saves);
        Assert.Contains(typeof(SamConsultancyProject), only);
        Assert.Contains(typeof(PlatformOutboxEvent), only);
    }
}
