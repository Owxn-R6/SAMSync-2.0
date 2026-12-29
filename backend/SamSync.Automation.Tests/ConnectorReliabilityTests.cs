using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #672: one failure per connection per run, the timed retry of an open circuit, and re-read rows.</summary>
public sealed class ConnectorReliabilityTests
{
    private static async Task<Guid> SeedAsync(AutomationTestHostFactory factory, string platform, params string[] datasets)
    {
        var id = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = id, PlatformType = platform, ConnectionName = "C", BaseUrl = "https://demo.example.com",
            AuthMode = "BearerToken", RateLimitRpm = 600, IsEnabled = true
        });
        foreach (var key in datasets)
        {
            db.ConnectionDatasets.Add(new SharedConnectionDataset { Id = Guid.NewGuid(), ConnectionId = id, DatasetKey = key, IsEnabled = true });
        }
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<SharedPlatformConnection> ConnectionAsync(AutomationTestHostFactory factory, Action<SharedPlatformConnection>? change = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var conn = await db.PlatformConnections.SingleAsync();
        change?.Invoke(conn);
        await db.SaveChangesAsync();
        return conn;
    }

    [Fact]
    public async Task A_run_counts_one_failure_and_an_open_circuit_is_retried_after_thirty_minutes()
    {
        var calls = 0;
        var status = HttpStatusCode.InternalServerError;
        using var factory = new AutomationTestHostFactory(_ =>
        {
            calls++;
            return AutomationTestHostFactory.JsonResponse(new { items = Array.Empty<object>() }, status);
        });
        var id = await SeedAsync(factory, "CustomRest", "a", "b", "c");
        var worker = factory.Services.GetRequiredService<ConnectorSyncWorker>();

        await worker.PollConnectionAsync(id);
        Assert.Equal(1, (await ConnectionAsync(factory)).ConsecutiveFailures);

        // Open and not yet due: nothing is called
        await ConnectionAsync(factory, c => { c.CircuitState = "Open"; c.ConsecutiveFailures = 5; c.CircuitOpenedAt = DateTimeOffset.UtcNow.AddMinutes(-29); });
        calls = 0;
        Assert.Equal("Blocked", (await worker.PollConnectionAsync(id))!.Status);
        Assert.Equal(0, calls);

        // Due: one try, which fails and opens it again for another wait
        await ConnectionAsync(factory, c => c.CircuitOpenedAt = DateTimeOffset.UtcNow.AddMinutes(-31));
        await worker.PollConnectionAsync(id);
        var reopened = await ConnectionAsync(factory);
        Assert.Equal(1, calls);
        Assert.Equal("Open", reopened.CircuitState);
        Assert.True(reopened.CircuitOpenedAt > DateTimeOffset.UtcNow.AddMinutes(-1));

        // Due again and working: closed, and the rest of the run goes ahead
        status = HttpStatusCode.OK;
        calls = 0;
        await ConnectionAsync(factory, c => c.CircuitOpenedAt = DateTimeOffset.UtcNow.AddMinutes(-31));
        Assert.True((await worker.PollConnectionAsync(id))!.Succeeded);
        Assert.Equal(3, calls);
        Assert.Equal("Closed", (await ConnectionAsync(factory)).CircuitState);
    }

    [Fact]
    public async Task Rows_read_again_because_of_the_overlap_are_left_unchanged()
    {
        using var factory = new AutomationTestHostFactory(_ => AutomationTestHostFactory.JsonResponse(new
        {
            result = new[]
            {
                new { sys_id = "a", number = "CS1", sys_updated_on = "2026-12-01 10:00:00" },
                new { sys_id = "b", number = "CS2", sys_updated_on = "2026-12-01 10:00:00" }
            }
        }));
        var id = await SeedAsync(factory, "ServiceNow", "cases");
        var worker = factory.Services.GetRequiredService<ConnectorSyncWorker>();

        var first = await worker.PollConnectionAsync(id);
        var second = await worker.PollConnectionAsync(id);

        Assert.Equal(2, first!.InsertedCount);
        Assert.Equal((0, 0, 2), (second!.InsertedCount, second.UpdatedCount, second.UnchangedCount));
        using var scope = factory.Services.CreateScope();
        Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<SamSyncDbContext>().ConnectorRecords.CountAsync());
    }
}
