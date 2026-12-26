using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Sync.ServiceMonitor;

public sealed class MonitorWorker(
    IHostMetricsProbe hostProbe,
    IServiceProbe serviceProbe,
    IFolderProbe folderProbe,
    IDatabaseProbe databaseProbe,
    IHeartbeatClient heartbeatClient,
    IOptions<MonitorOptions> options,
    ILogger<MonitorWorker> logger,
    TimeProvider? clock = null) : BackgroundService
{
    private readonly MonitorOptions _options = options.Value;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task RunOnceAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var host = await hostProbe.ProbeAsync(ct);
        var services = serviceProbe.Probe(_options.Services);
        var folders = folderProbe.Probe(_options.Folders, now);
        var database = await databaseProbe.ProbeAsync(_options.Database, ct);

        var payload = new HeartbeatPayload(
            ServerId: string.IsNullOrWhiteSpace(_options.ServerId) ? null : _options.ServerId.Trim(),
            AccountId: string.IsNullOrWhiteSpace(_options.AccountId) ? null : _options.AccountId.Trim(),
            ServerName: _options.ServerName.Trim(),
            Purpose: string.IsNullOrWhiteSpace(_options.Purpose) ? null : _options.Purpose.Trim(),
            OperatingSystem: host.OperatingSystem,
            CpuUsagePercent: host.CpuUsagePercent,
            RamUsageGb: host.RamUsageGb,
            RamTotalGb: host.RamTotalGb,
            Drives: host.Drives,
            Services: services,
            Folders: folders,
            Database: database,
            CheckedAt: now);

        await heartbeatClient.SendHeartbeatAsync(payload, ct);
        logger.LogInformation("Sent Sync monitor heartbeat for {ServerName}.", payload.ServerName);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(10, _options.IntervalSeconds));
        using var timer = new PeriodicTimer(interval);

        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Sync monitor heartbeat failed; will retry in {IntervalSeconds}s.", interval.TotalSeconds);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
