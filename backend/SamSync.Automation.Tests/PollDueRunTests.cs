using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>The poller's curl gives up after 120 seconds and retries. A slow read must still be saved, and never run twice at once.</summary>
public sealed class PollDueRunTests
{
    [Fact]
    public async Task A_read_outlives_the_caller_giving_up_and_a_second_call_meanwhile_does_nothing()
    {
        var connId = Guid.NewGuid();
        var dsId = Guid.NewGuid();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var reads = 0;

        using var factory = new AutomationTestHostFactory(req =>
        {
            if (req.RequestUri!.PathAndQuery.StartsWith("/api/now/table/sn_customerservice_case", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref reads);
                entered.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(30)), "never released");
                return AutomationTestHostFactory.JsonResponse(new { result = Array.Empty<object>() });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId,
                PlatformType = "ServiceNow",
                ConnectionName = "Slow SN",
                BaseUrl = "https://slow.service-now.com",
                AuthMode = "BearerToken",
                CircuitState = "Closed",
                IsEnabled = true,
            });
            db.ConnectionDatasets.Add(new SharedConnectionDataset
            {
                Id = dsId,
                ConnectionId = connId,
                DatasetKey = "cases",
                DisplayName = "Cases",
                Direction = "Inbound",
                TargetSchema = "shared",
                TargetTable = "cases",
                PollingIntervalMinutes = 5,
                IsEnabled = true,
            });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>()
                .SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "tok"), null);
        }

        var client = factory.CreateClient();
        using var giveUp = new CancellationTokenSource();
        var first = client.PostAsync("/api/connectors/poll-due", null, giveUp.Token);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(30)), "the first run never started its read");

        // The caller gives up, like curl after 120 seconds, and its retry arrives while the read is still going.
        giveUp.Cancel();
        var retry = await (await client.PostAsync("/api/connectors/poll-due", null)).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(0, (int?)retry!["dueDatasetCount"]);
        Assert.False(release.IsSet);

        release.Set();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        DateTimeOffset? polledAt = null;
        while (polledAt is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
            using var scope = factory.Services.CreateScope();
            polledAt = (await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().ConnectionDatasets.AsNoTracking().SingleAsync(d => d.Id == dsId)).LastPolledAt;
        }

        Assert.NotNull(polledAt);
        Assert.Equal(1, reads);
    }

    [Fact]
    public void The_engine_refuses_to_start_in_Azure_without_an_internal_key()
    {
        using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var inAzure = factory.WithWebHostBuilder(b => b.UseSetting("CONTAINER_APP_NAME", "ca-auto-engine-dev"));

        var ex = Assert.ThrowsAny<Exception>(() => inAzure.CreateClient());
        Assert.Contains("INTERNAL_SERVICE_KEY", ex.ToString(), StringComparison.Ordinal);
    }
}
