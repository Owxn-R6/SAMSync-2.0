using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>The pieces ConnectorSyncWorker was split into, tested on their own.</summary>
public sealed class ConnectorSyncSplitTests
{
    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static ConnectorSyncSupport Support(string? internalKey = null, TimeProvider? time = null)
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["INTERNAL_SERVICE_KEY"] = internalKey })
            .Build();
        return new ConnectorSyncSupport(
            services.GetRequiredService<IServiceScopeFactory>(),
            new ConnectorAdapterRegistry([]),
            new NoHttpClientFactory(),
            config,
            NullLogger<ConnectorSyncWorker>.Instance,
            time);
    }

    private sealed class NoHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("No HTTP in these tests.");
    }

    private static PlatformDbContext NewDb()
        => new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"sync-split-{Guid.NewGuid():N}").Options);

    [Fact]
    public void ScrubMessage_removes_every_credential_and_the_internal_key_and_caps_the_length()
    {
        var support = Support(internalKey: "internal-key-123");
        var creds = new ConnectorCredentials(ClientSecret: "client-secret-abc", ApiKey: "api-key-def",
            CustomHeaders: new Dictionary<string, string> { ["X-Token"] = "header-value-ghi" });

        var scrubbed = support.ScrubMessage("client-secret-abc api-key-def header-value-ghi internal-key-123", creds);

        Assert.DoesNotContain("client-secret-abc", scrubbed);
        Assert.DoesNotContain("api-key-def", scrubbed);
        Assert.DoesNotContain("header-value-ghi", scrubbed);
        Assert.DoesNotContain("internal-key-123", scrubbed);
        Assert.Equal(2003, support.ScrubMessage(new string('x', 5000), null).Length);
    }

    [Fact]
    public async Task Rate_limit_is_per_connection_and_frees_up_after_a_minute()
    {
        await using var db = NewDb();
        var time = new ManualTime(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        var support = Support(time: time);
        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), RateLimitRpm = 2 };
        var other = new SharedPlatformConnection { Id = Guid.NewGuid(), RateLimitRpm = 2 };

        Assert.True(await support.TryAcquireRateLimitAsync(db, conn, default));
        Assert.True(await support.TryAcquireRateLimitAsync(db, conn, default));
        Assert.False(await support.TryAcquireRateLimitAsync(db, conn, default));
        Assert.True(await support.TryAcquireRateLimitAsync(db, other, default));

        time.Now = time.Now.AddSeconds(61);
        Assert.True(await support.TryAcquireRateLimitAsync(db, conn, default));
    }

    [Fact]
    public async Task Circuit_opens_on_the_fifth_failure_and_closes_on_success_with_an_audit_row_each_way()
    {
        await using var db = NewDb();
        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", CircuitState = "Closed" };
        var now = DateTimeOffset.UtcNow;

        for (var i = 1; i < ConnectorSyncWorker.CircuitOpenFailureThreshold; i++)
        {
            Assert.False(await ConnectorSyncSupport.RecordFailureAsync(db, null, conn, "boom", now, default));
        }
        Assert.Equal("Closed", conn.CircuitState);

        Assert.True(await ConnectorSyncSupport.RecordFailureAsync(db, null, conn, "boom", now, default));
        Assert.Equal("Open", conn.CircuitState);
        Assert.False(await ConnectorSyncSupport.RecordFailureAsync(db, null, conn, "boom", now, default));

        ConnectorSyncSupport.RecordSuccess(db, conn, now);
        Assert.Equal("Closed", conn.CircuitState);
        Assert.Equal(0, conn.ConsecutiveFailures);
        Assert.Null(conn.CircuitOpenedAt);

        var actions = db.ChangeTracker.Entries<SharedAuditLog>().Select(e => e.Entity.Action).ToList();
        Assert.Equal(["PlatformConnectionCircuitOpened", "PlatformConnectionCircuitClosed"], actions);
    }

    [Fact]
    public void Outbound_failure_backs_off_exponentially_then_dead_letters()
    {
        var processor = new OutboundSyncProcessor(Support());
        var now = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
        var job = new PlatformOutboundSyncJob { MaxRetries = 3 };

        processor.ApplyOutboundFailure(job, "", null, now);
        Assert.Equal(("Failed", 1, now.AddSeconds(30)), (job.Status, job.RetryCount, job.NextAttemptAt));
        Assert.Equal("Outbound push failed.", job.LastError);

        processor.ApplyOutboundFailure(job, "again", null, now);
        Assert.Equal(now.AddSeconds(60), job.NextAttemptAt);

        processor.ApplyOutboundFailure(job, "last", null, now);
        Assert.Equal("DeadLetter", job.Status);
        Assert.Equal(now, job.ProcessedAt);
    }

    [Theory]
    [InlineData(null, "cases")]
    [InlineData("shared.cases", "cases")]
    [InlineData("Contacts", "contacts")]
    [InlineData("shared.accounts", "accounts")]
    [InlineData(" custom_table ", "custom_table")]
    public void Outbound_dataset_key_follows_the_entity_table(string? table, string expected)
        => Assert.Equal(expected, OutboundSyncProcessor.ResolveOutboundDatasetKey(table));

    [Theory]
    [InlineData(null, null)]
    [InlineData("not json", null)]
    [InlineData("{\"a\":1}", null)]
    [InlineData("[]", null)]
    [InlineData("[\" number \", 5, \"\", \"sys_id\"]", "number,sys_id")]
    public void Selected_fields_keep_only_non_empty_strings(string? json, string? expected)
        => Assert.Equal(expected, ConnectorPoller.ParseSelectedFields(json) is { } list ? string.Join(",", list) : null);

    [Fact]
    public async Task Pushed_records_are_refused_for_platforms_the_poller_reads()
    {
        var poller = new ConnectorPoller(Support(), null!, new LocalJobLock());

        var result = await poller.IngestPushedAsync(new PushedRecordsRequest("ServiceNow", "cases", null, true, null, []));

        Assert.Equal(400, result.StatusCode);
    }

    [Fact]
    public async Task The_outbound_processor_with_the_real_ServiceNow_adapter_sends_nothing()
    {
        var connId = Guid.NewGuid();
        var calls = 0;
        using var factory = new AutomationTestHostFactory(_ =>
        {
            Interlocked.Increment(ref calls);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, serviceNowSending: false);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId, PlatformType = "ServiceNow", ConnectionName = "SN",
                BaseUrl = "https://never.service-now.com", AuthMode = "BearerToken", IsEnabled = true, CircuitState = "Closed"
            });
            db.OutboundSyncJobs.Add(new PlatformOutboundSyncJob
            {
                Id = Guid.NewGuid(), ConnectionId = connId, SourceApp = "samsync", EntityTable = "shared.cases",
                EntityId = Guid.NewGuid(), Operation = "Create", IdempotencyKey = "k-split",
                PayloadJson = "{}", Status = "Pending", NextAttemptAt = DateTimeOffset.UtcNow.AddSeconds(-5)
            });
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>()
                .SaveAsync(connId, null, new ConnectorCredentials(BearerToken: "tok"), null);
        }

        var sp = factory.Services;
        var processor = new OutboundSyncProcessor(new ConnectorSyncSupport(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<IConnectorAdapterRegistry>(),
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<ILogger<ConnectorSyncWorker>>()));

        var response = await processor.ProcessOutboundAsync();

        var job = Assert.Single(response.Jobs);
        Assert.Equal("NotSent", job.Status);
        Assert.Equal(0, response.FailedCount);
        Assert.Equal(0, calls);
        using var verify = factory.Services.CreateScope();
        Assert.Equal(0, (await verify.ServiceProvider.GetRequiredService<PlatformDbContext>().PlatformConnections.SingleAsync()).ConsecutiveFailures);
    }
}
