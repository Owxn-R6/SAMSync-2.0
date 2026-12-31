using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class ServerMonitorTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static ServerHeartbeatRequest BaseRequest() => new()
    {
        ServerName = "SC-SLM-01",
        Purpose = "SLM",
        OperatingSystem = "Windows Server 2022",
        CpuUsagePercent = 25,
        RamUsageGb = 8,
        RamTotalGb = 32,
        Drives = [new() { DriveName = "C:\\", TotalGb = 100, FreeGb = 50 }],
        Services = [new() { ServiceName = "SnowLicenseManagerWeb", Status = "Running" }],
        Folders = [new() { Path = @"C:\Snow\Data", FileCount = 10, OldestFileAgeMinutes = 5, IsErrorFolder = false }]
    };

    [Theory]
    [InlineData("Running", "Green")]
    [InlineData("StartPending", "Amber")]
    [InlineData("StopPending", "Amber")]
    [InlineData("Stopped", "Red")]
    [InlineData("NotFound", "Red")]
    public void Service_status_computes_expected_rag(string status, string expected)
    {
        var req = BaseRequest();
        req.Services = [new() { ServiceName = "Svc", Status = status }];
        Assert.Equal(expected, ServerMonitorRules.Evaluate(req, 32).MonitorRag);
    }

    [Theory]
    [InlineData(false, 499, 59, "Green", "Green")]
    [InlineData(false, 500, 10, "Green", "Amber")]
    [InlineData(false, 10, 60, "Green", "Amber")]
    [InlineData(false, 2000, 10, "Green", "Red")]
    [InlineData(false, 10, 240, "Green", "Red")]
    [InlineData(false, 0, 0, "Red", "Red")]
    [InlineData(true, 9, 500, "Green", "Green")]
    [InlineData(true, 10, 0, "Green", "Amber")]
    [InlineData(true, 100, 0, "Green", "Red")]
    public void Folder_thresholds_compute_expected_rag(bool isError, int count, int ageMinutes, string reported, string expected)
    {
        var req = BaseRequest();
        req.Folders = [new() { Path = @"C:\Queue", FileCount = count, OldestFileAgeMinutes = ageMinutes, IsErrorFolder = isError, Status = reported }];
        var eval = ServerMonitorRules.Evaluate(req, 32);
        Assert.Equal(expected, eval.MonitorRag);
        Assert.Equal(expected, eval.Folders[0].Status);
    }

    [Theory]
    [InlineData(true, 50, "ONLINE", "Green")]
    [InlineData(true, 1000, "ONLINE", "Amber")]
    [InlineData(true, 50, "RECOVERY_PENDING", "Red")]
    [InlineData(false, 50, "ONLINE", "Red")]
    public void Database_status_computes_expected_rag(bool reachable, int latencyMs, string state, string expected)
    {
        var req = BaseRequest();
        req.Database = new ServerDatabaseStatus
        {
            Reachable = reachable,
            LatencyMs = latencyMs,
            Databases = [new() { Name = "SnowLicenseManager", State = state }]
        };
        var eval = ServerMonitorRules.Evaluate(req, 32);
        Assert.Equal(expected, eval.MonitorRag);
        Assert.Equal(expected, eval.Database!.Status);
    }

    [Theory]
    [InlineData(84, 20, 50, "Green")]
    [InlineData(85, 20, 50, "Amber")]
    [InlineData(95, 20, 50, "Red")]
    [InlineData(20, 27.2, 50, "Amber")] // 85% of 32 GB
    [InlineData(20, 30.4, 50, "Red")]   // 95% of 32 GB
    [InlineData(20, 10, 15, "Amber")]   // 15% free
    [InlineData(20, 10, 10, "Red")]     // 10% free
    public void Performance_thresholds_compute_expected_rag(int cpu, double ramUsed, int freeGb, string expected)
    {
        var req = BaseRequest();
        req.CpuUsagePercent = cpu;
        req.RamUsageGb = ramUsed;
        req.Drives = [new() { DriveName = "C:\\", TotalGb = 100, FreeGb = freeGb }];
        Assert.Equal(expected, ServerMonitorRules.Evaluate(req, 32).MonitorRag);
    }

    [Theory]
    [InlineData("Green", 10, "Green")]
    [InlineData("Green", 16, "Amber")]
    [InlineData("Green", 31, "Red")]
    [InlineData("Amber", 31, "Red")]
    [InlineData("Red", 5, "Red")]
    public void Staleness_on_read_escalates_monitor_rag(string stored, int ageMinutes, string expected)
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(expected, ServerMonitorRules.ApplyStaleness(stored, now.AddMinutes(-ageMinutes), now));
    }

    [Fact]
    public void Validation_enforces_bounds_and_sanitizes_database_errors()
    {
        var tooManyServices = BaseRequest();
        tooManyServices.Services = Enumerable.Range(0, 51).Select(i => new ServerService { ServiceName = $"S{i}", Status = "Running" }).ToList();
        Assert.NotNull(ServerMonitorRules.Validate(tooManyServices));

        var tooManyFolders = BaseRequest();
        tooManyFolders.Folders = Enumerable.Range(0, 21).Select(i => new ServerFolderStatus { Path = $"C:\\F{i}" }).ToList();
        Assert.NotNull(ServerMonitorRules.Validate(tooManyFolders));

        var tooManyDrives = BaseRequest();
        tooManyDrives.Drives = Enumerable.Range(0, 21).Select(i => new ServerDrive { DriveName = $"D{i}:" }).ToList();
        Assert.NotNull(ServerMonitorRules.Validate(tooManyDrives));

        var tooManyDbs = BaseRequest();
        tooManyDbs.Database = new ServerDatabaseStatus
        {
            Reachable = true,
            Databases = Enumerable.Range(0, 11).Select(i => new ServerDatabaseCheck { Name = $"DB{i}", State = "ONLINE" }).ToList()
        };
        Assert.NotNull(ServerMonitorRules.Validate(tooManyDbs));

        var badCpu = BaseRequest();
        badCpu.CpuUsagePercent = 101;
        Assert.NotNull(ServerMonitorRules.Validate(badCpu));

        var badPurpose = BaseRequest();
        badPurpose.Purpose = "UnknownRole";
        Assert.NotNull(ServerMonitorRules.Validate(badPurpose));

        var sanitized = ServerMonitorRules.SanitizeDatabaseError(
            "Login failed for Server=sql.internal;User ID=sa;Password=SuperSecret123!;Initial Catalog=SLM\n" + new string('x', 250));
        Assert.NotNull(sanitized);
        Assert.DoesNotContain("SuperSecret123!", sanitized);
        Assert.DoesNotContain("sql.internal", sanitized);
        Assert.True(sanitized!.Length <= 200);
    }

    [Fact]
    public async Task Heartbeat_enforces_scope_and_role_and_updates_in_memory_servers()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });

        // ReadOnly/Support user cannot post heartbeat
        var supportClient = isolated.CreateClient();
        supportClient.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        supportClient.DefaultRequestHeaders.Add("X-Dev-Role", "Support");
        var forbidden = await supportClient.PostAsJsonAsync("/api/servers/heartbeat", new { serverId = "srv-001", cpuUsagePercent = 20, ramUsageGb = 8 });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // Seed API clients: one with servers:write, one with servers:read only
        var store = isolated.Services.GetRequiredService<InMemoryStore>();
        var writeSecret = "monitor-secret-write";
        var readSecret = "monitor-secret-read";
        store.ApiClients.Add(new SharedApiClient
        {
            Id = Guid.NewGuid(),
            ClientId = "cli-mon-write",
            Name = "Monitor Write",
            SecretHash = PasswordHashing.HashPassword(writeSecret),
            PermissionsJson = """{"servers":"write"}""",
            IsActive = true
        });
        store.ApiClients.Add(new SharedApiClient
        {
            Id = Guid.NewGuid(),
            ClientId = "cli-mon-read",
            Name = "Monitor Read",
            SecretHash = PasswordHashing.HashPassword(readSecret),
            PermissionsJson = """{"servers":"read"}""",
            IsActive = true
        });

        var anonClient = isolated.CreateClient();
        anonClient.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var readTokenResp = await anonClient.PostAsJsonAsync("/api/auth/token", new { client_id = "cli-mon-read", client_secret = readSecret });
        readTokenResp.EnsureSuccessStatusCode();
        var readToken = (await readTokenResp.Content.ReadFromJsonAsync<JsonObject>())!["access_token"]!.GetValue<string>();

        var apiClient = isolated.CreateClient();
        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", readToken);
        var scopeDenied = await apiClient.PostAsJsonAsync("/api/servers/heartbeat", new { serverId = "srv-001", cpuUsagePercent = 20, ramUsageGb = 8 });
        Assert.Equal(HttpStatusCode.Forbidden, scopeDenied.StatusCode);

        var writeTokenResp = await anonClient.PostAsJsonAsync("/api/auth/token", new { client_id = "cli-mon-write", client_secret = writeSecret });
        writeTokenResp.EnsureSuccessStatusCode();
        var writeToken = (await writeTokenResp.Content.ReadFromJsonAsync<JsonObject>())!["access_token"]!.GetValue<string>();

        apiClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", writeToken);

        // Match existing by ServerId
        var updateResp = await apiClient.PostAsJsonAsync("/api/servers/heartbeat", new
        {
            serverId = "srv-001",
            cpuUsagePercent = 88,
            ramUsageGb = 16.5,
            drives = new[] { new { driveName = "C:\\", totalGb = 120, freeGb = 40 } },
            services = new[] { new { serviceName = "SnowLicenseManagerWeb", status = "Running" } },
            folders = new[] { new { path = @"C:\Snow\Processing", fileCount = 12, oldestFileAgeMinutes = 3, isErrorFolder = false } }
        });
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updated = (await updateResp.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("Amber", (string?)updated["monitorRag"]);
        Assert.Equal(88, (int?)updated["cpuUsagePercent"]);

        // Auto-create when AccountId exists and ServerName is valid
        var createResp = await apiClient.PostAsJsonAsync("/api/servers/heartbeat", new
        {
            accountId = "acc-001",
            serverName = "SC-INV-NEW01",
            purpose = "Snow Inventory Server",
            operatingSystem = "Windows Server 2022",
            cpuUsagePercent = 15,
            ramUsageGb = 6,
            ramTotalGb = 16
        });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var created = (await createResp.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("SC-INV-NEW01", (string?)created["serverName"]);
        Assert.Equal("Green", (string?)created["monitorRag"]);

        // Servers never change customer: the same name sent for another customer is refused and noted on the server
        var wrong = await apiClient.PostAsJsonAsync("/api/servers/heartbeat", new { accountId = "acc-002", serverName = "SC-INV-NEW01", cpuUsagePercent = 15, ramUsageGb = 6 });
        Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);
        var kept = store.Servers.Single(x => x.ServerName == "SC-INV-NEW01");
        Assert.Equal("acc-001", kept.AccountId);
        Assert.Equal(ServerMonitorRules.WrongCustomer, kept.LastRejectedReason);
        var again = await apiClient.PostAsJsonAsync("/api/servers/heartbeat", new { accountId = "acc-001", serverName = "SC-INV-NEW01", cpuUsagePercent = 15, ramUsageGb = 6 });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task Postgres_repository_records_heartbeat_performance_log_and_staleness()
    {
        var options = new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"monitor-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SamSyncDbContext(options);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Health" });
        await db.SaveChangesAsync();

        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        var staleTime = DateTimeOffset.UtcNow.AddMinutes(-20);
        var result = await repo.RecordServerHeartbeatAsync(new ServerHeartbeatRequest
        {
            AccountId = accountId.ToString(),
            ServerName = "CH-DB-01",
            Purpose = "Snow DB",
            CpuUsagePercent = 20,
            RamUsageGb = 12,
            RamTotalGb = 64,
            CheckedAt = staleTime,
            Database = new ServerDatabaseStatus
            {
                Reachable = true,
                LatencyMs = 15,
                Databases = [new() { Name = "SnowLicenseManager", State = "ONLINE" }]
            }
        });

        Assert.Equal(ServerMutationStatus.Success, result.Status);
        Assert.Equal("Amber", result.Server!.MonitorRag); // > 15m stale on read
        Assert.Single(await db.ServerPerformanceLogs.ToListAsync());

        var entity = await db.MasterServers.SingleAsync();
        Assert.Equal("Green", entity.MonitorRag); // stored RAG before staleness
        Assert.NotNull(entity.DatabaseJson);

        Assert.Null(result.Server.MonitorVersion);
        db.MonitorServers.Add(new SamMonitorServer { ServerId = entity.Id, AgentVersion = "2.1.57", IntervalSeconds = 300 });
        await db.SaveChangesAsync();
        var server = Assert.Single(await repo.GetServersAsync());
        Assert.Equal(("2.1.57", 300), (server.MonitorVersion, server.CheckInSeconds));
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
