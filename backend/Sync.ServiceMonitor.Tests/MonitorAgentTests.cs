using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sync.ServiceMonitor;
using Xunit;

namespace Sync.ServiceMonitor.Tests;

public sealed class MonitorAgentTests
{
    [Fact]
    public void FolderQueueProbe_evaluates_real_temp_directories_and_missing_directories()
    {
        var root = Path.Combine(Path.GetTempPath(), $"sync-mon-test-{Guid.NewGuid():N}");
        var activeDir = Path.Combine(root, "active");
        var errorDir = Path.Combine(root, "error");
        var missingDir = Path.Combine(root, "missing");
        Directory.CreateDirectory(activeDir);
        Directory.CreateDirectory(errorDir);

        try
        {
            var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

            var oldFile = Path.Combine(activeDir, "item1.xml");
            File.WriteAllText(oldFile, "x");
            File.SetLastWriteTimeUtc(oldFile, now.AddMinutes(-90).UtcDateTime);

            for (var i = 0; i < 12; i++)
            {
                File.WriteAllText(Path.Combine(errorDir, $"err-{i}.xml"), "err");
            }

            var probe = new FolderQueueProbe();
            var results = probe.Probe(
                [
                    new FolderWatchOptions { Path = activeDir, IsErrorFolder = false },
                    new FolderWatchOptions { Path = errorDir, IsErrorFolder = true },
                    new FolderWatchOptions { Path = missingDir, IsErrorFolder = false }
                ],
                now);

            Assert.Equal(3, results.Count);
            Assert.Equal(1, results[0].FileCount);
            Assert.Equal(90, results[0].OldestFileAgeMinutes);
            Assert.Equal("Amber", results[0].Status);

            Assert.Equal(12, results[1].FileCount);
            Assert.True(results[1].IsErrorFolder);
            Assert.Equal("Amber", results[1].Status);

            Assert.Equal("Red", results[2].Status);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void HeartbeatClient_rejects_plain_http_unless_explicitly_allowed_for_dev()
    {
        var opts = Options.Create(new MonitorOptions
        {
            SyncBaseUrl = "http://sync.example.com",
            AllowInsecureHttpForDev = false,
            ClientId = "cli-1",
            ClientSecret = "secret",
            ServerName = "SLM-01"
        });

        Assert.Throws<InvalidOperationException>(() => new HeartbeatClient(new HttpClient(), opts));
    }

    [Fact]
    public async Task HeartbeatClient_caches_bearer_token_and_refreshes_on_unauthorized()
    {
        var tokenCalls = 0;
        var heartbeatCalls = 0;
        string? lastPayloadJson = null;

        var handler = new StubHandler(async req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/auth/token")
            {
                tokenCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""{"access_token":"tok-{{tokenCalls}}","expires_in":3600}""", Encoding.UTF8, "application/json")
                };
            }

            if (req.RequestUri!.AbsolutePath == "/api/servers/heartbeat")
            {
                heartbeatCalls++;
                lastPayloadJson = await req.Content!.ReadAsStringAsync();
                if (heartbeatCalls == 2)
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"id":"srv-1","serverName":"SLM-01"}""", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = new HeartbeatClient(
            new HttpClient(handler),
            Options.Create(new MonitorOptions
            {
                SyncBaseUrl = "https://sync.example.com",
                ClientId = "cli-1",
                ClientSecret = "secret",
                AccountId = "acc-001",
                ServerName = "SLM-01",
                Purpose = "SLM"
            }));

        var payload = new HeartbeatPayload(
            ServerId: null,
            AccountId: "acc-001",
            ServerName: "SLM-01",
            Purpose: "SLM",
            OperatingSystem: "Windows Server 2022",
            CpuUsagePercent: 22,
            RamUsageGb: 10.5,
            RamTotalGb: 32,
            Drives: [new DrivePayload("C:\\", 120, 60)],
            Services: [new ServiceStatusPayload("SnowLicenseManagerWeb", "Running")],
            Folders: [],
            Database: null,
            CheckedAt: DateTimeOffset.UtcNow);

        // First call fetches token + posts heartbeat
        await client.SendHeartbeatAsync(payload, CancellationToken.None);
        Assert.Equal(1, tokenCalls);
        Assert.Equal(1, heartbeatCalls);

        // Second call reuses cached token, gets 401, refreshes token, retries
        await client.SendHeartbeatAsync(payload, CancellationToken.None);
        Assert.Equal(2, tokenCalls);
        Assert.Equal(3, heartbeatCalls);

        using var doc = JsonDocument.Parse(lastPayloadJson!);
        Assert.Equal("SLM-01", doc.RootElement.GetProperty("serverName").GetString());
        Assert.Equal(22, doc.RootElement.GetProperty("cpuUsagePercent").GetInt32());
    }

    [Fact]
    public async Task MonitorWorker_tick_runs_all_probes_and_sends_heartbeat()
    {
        var sender = new RecordingHeartbeatClient();
        var worker = new MonitorWorker(
            new FakeHostProbe(),
            new FakeServiceProbe(),
            new FakeFolderProbe(),
            new FakeDatabaseProbe(),
            sender,
            Options.Create(new MonitorOptions
            {
                SyncBaseUrl = "https://sync.example.com",
                ClientId = "cli-1",
                ClientSecret = "sec",
                AccountId = "acc-1",
                ServerName = "DB-01",
                Purpose = "Snow DB",
                Services = ["MSSQLSERVER"],
                Folders = [new FolderWatchOptions { Path = "C:\\Q", IsErrorFolder = false }],
                Database = new DatabaseProbeOptions { ConnectionString = "Server=localhost;", Databases = ["SnowLicenseManager"] }
            }),
            NullLogger<MonitorWorker>.Instance);

        await worker.RunOnceAsync(CancellationToken.None);

        Assert.NotNull(sender.LastPayload);
        Assert.Equal("DB-01", sender.LastPayload!.ServerName);
        Assert.Equal(35, sender.LastPayload.CpuUsagePercent);
        Assert.Single(sender.LastPayload.Services);
        Assert.Single(sender.LastPayload.Folders);
        Assert.NotNull(sender.LastPayload.Database);
        Assert.True(sender.LastPayload.Database!.Reachable);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request);
    }

    private sealed class RecordingHeartbeatClient : IHeartbeatClient
    {
        public HeartbeatPayload? LastPayload { get; private set; }
        public Task SendHeartbeatAsync(HeartbeatPayload payload, CancellationToken ct)
        {
            LastPayload = payload;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHostProbe : IHostMetricsProbe
    {
        public Task<HostMetrics> ProbeAsync(CancellationToken ct)
            => Task.FromResult(new HostMetrics(35, 16.0, 64, [new DrivePayload("C:\\", 200, 100)], "Windows Server 2022"));
    }

    private sealed class FakeServiceProbe : IServiceProbe
    {
        public IReadOnlyList<ServiceStatusPayload> Probe(IReadOnlyList<string> serviceNames)
            => serviceNames.Select(s => new ServiceStatusPayload(s, "Running")).ToList();
    }

    private sealed class FakeFolderProbe : IFolderProbe
    {
        public IReadOnlyList<FolderStatusPayload> Probe(IReadOnlyList<FolderWatchOptions> folders, DateTimeOffset now)
            => folders.Select(f => new FolderStatusPayload(f.Path, 2, 1, f.IsErrorFolder, "Green")).ToList();
    }

    private sealed class FakeDatabaseProbe : IDatabaseProbe
    {
        public Task<DatabaseStatusPayload?> ProbeAsync(DatabaseProbeOptions? options, CancellationToken ct)
            => Task.FromResult<DatabaseStatusPayload?>(new DatabaseStatusPayload(true, 12, "Green", null, [new DatabaseCheckPayload("SnowLicenseManager", "ONLINE")]));
    }
}
