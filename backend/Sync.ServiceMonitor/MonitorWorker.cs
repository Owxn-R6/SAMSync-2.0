using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Sync.ServiceMonitor;

public sealed class MonitorWorker : BackgroundService
{
    private readonly IHostMetricsProbe _hostProbe;
    private readonly IServiceProbe _serviceProbe;
    private readonly IFolderProbe _folderProbe;
    private readonly IDatabaseProbe _databaseProbe;
    private readonly IHeartbeatClient? _fixedHeartbeatClient;
    private readonly IOptions<MonitorOptions>? _fixedOptions;
    private readonly IMonitorConfigProvider? _configProvider;
    private readonly Func<MonitorOptions, IHeartbeatClient>? _heartbeatFactory;
    private readonly ILogger<MonitorWorker> _logger;
    private readonly TimeProvider _clock;

    private MonitorOptions? _activeOptions;
    private IHeartbeatClient? _activeClient;
    private static readonly TimeSpan UpdateRetry = TimeSpan.FromSeconds(30);
    private readonly UpdateAgent? _updates;
    private readonly ISecretProtector? _protector;
    private string? _settingsError;

    public MonitorWorker(
        IHostMetricsProbe hostProbe,
        IServiceProbe serviceProbe,
        IFolderProbe folderProbe,
        IDatabaseProbe databaseProbe,
        IHeartbeatClient heartbeatClient,
        IOptions<MonitorOptions> options,
        ILogger<MonitorWorker> logger,
        TimeProvider? clock = null)
    {
        _hostProbe = hostProbe;
        _serviceProbe = serviceProbe;
        _folderProbe = folderProbe;
        _databaseProbe = databaseProbe;
        _fixedHeartbeatClient = heartbeatClient;
        _fixedOptions = options;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    public MonitorWorker(
        IHostMetricsProbe hostProbe,
        IServiceProbe serviceProbe,
        IFolderProbe folderProbe,
        IDatabaseProbe databaseProbe,
        IMonitorConfigProvider configProvider,
        Func<MonitorOptions, IHeartbeatClient> heartbeatFactory,
        ILogger<MonitorWorker> logger,
        TimeProvider? clock = null,
        UpdateAgent? updates = null,
        ISecretProtector? protector = null)
    {
        _updates = updates;
        _protector = protector;
        _hostProbe = hostProbe;
        _serviceProbe = serviceProbe;
        _folderProbe = folderProbe;
        _databaseProbe = databaseProbe;
        _configProvider = configProvider;
        _heartbeatFactory = heartbeatFactory;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        var opts = _configProvider?.GetCurrent() ?? _fixedOptions!.Value;
        if (!opts.IsConfigured(out var reason))
        {
            _logger.LogWarning(
                "Sync Service Monitor is not yet configured ({Reason}). Open Sync Service Monitor Configurator to complete setup.",
                reason);
            return;
        }

        var client = ResolveHeartbeatClient(opts);
        var now = _clock.GetUtcNow();
        var host = await _hostProbe.ProbeAsync(ct);
        var services = _serviceProbe.Probe(opts.Services ?? []);
        var folders = _folderProbe.Probe(opts.Folders ?? [], now);
        var database = await _databaseProbe.ProbeAsync(opts.Database, ct);

        var report = _updates?.Report();
        var payload = new HeartbeatPayload(
            ServerId: string.IsNullOrWhiteSpace(opts.ServerId) ? null : opts.ServerId.Trim(),
            AccountId: string.IsNullOrWhiteSpace(opts.AccountId) ? null : opts.AccountId.Trim(),
            ServerName: opts.ServerName.Trim(),
            Purpose: string.IsNullOrWhiteSpace(opts.Purpose) ? null : opts.Purpose.Trim(),
            OperatingSystem: host.OperatingSystem,
            CpuUsagePercent: host.CpuUsagePercent,
            RamUsageGb: host.RamUsageGb,
            RamTotalGb: host.RamTotalGb,
            Drives: host.Drives,
            Services: services,
            Folders: folders,
            Database: database,
            CheckedAt: now,
            Update: report,
            SettingsError: _settingsError);
        // No version from a console or development run: it cannot update itself
        payload = _updates is null ? payload : payload.Reporting(_updates.InstalledVersion, opts);

        await client.SendHeartbeatAsync(payload, ct);
        _logger.LogInformation("Sent Sync monitor heartbeat for {ServerName}.", payload.ServerName);

        if (_updates is not null && client is IUpdateClient updateClient)
        {
            _updates.HeartbeatAccepted(report);
            try
            {
                await CheckForUpdateAsync(updateClient, opts, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Could not check Sync for updates.");
            }
        }
    }

    private async Task CheckForUpdateAsync(IUpdateClient client, MonitorOptions opts, CancellationToken ct)
    {
        var response = await client.CheckForUpdateAsync(_updates!.InstalledVersion, opts.SettingsRevision, ct);
        if (response is null) return;

        if (_configProvider is not null && _protector is not null)
        {
            _settingsError = response.Settings?.Apply(_configProvider.ConfigPath, _protector);
            if (_settingsError is not null) _logger.LogWarning("Settings from Sync were not applied: {Reason}", _settingsError);
        }

        if (response.Update is { } offer) _updates.Offer(offer, client, ct);
    }

    private IHeartbeatClient ResolveHeartbeatClient(MonitorOptions opts)
    {
        if (_fixedHeartbeatClient is not null) return _fixedHeartbeatClient;

        if (_activeClient is null || !ReferenceEquals(_activeOptions, opts))
        {
            _activeOptions = opts;
            _activeClient = _heartbeatFactory!(opts);
        }

        return _activeClient;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var current = _configProvider?.GetCurrent() ?? _fixedOptions!.Value;
            var configured = current.IsConfigured(out _);
            var waitSeconds = configured ? Math.Max(10, current.IntervalSeconds) : 30;

            var delay = TimeSpan.FromSeconds(waitSeconds);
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
                // A waiting updater rolls back if no heartbeat gets through, so one network fault must not use up its wait
                if (_updates?.Installing == true && delay > UpdateRetry) delay = UpdateRetry;
                _logger.LogWarning(ex, "Sync monitor heartbeat failed; will retry in {IntervalSeconds}s.", delay.TotalSeconds);
            }

            try
            {
                await Task.Delay(delay, _clock, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
