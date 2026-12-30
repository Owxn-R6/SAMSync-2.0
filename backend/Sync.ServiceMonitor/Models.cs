namespace Sync.ServiceMonitor;

public sealed class MonitorOptions
{
    public const string SectionName = "Monitor";

    public string SyncBaseUrl { get; set; } = string.Empty;
    public bool AllowInsecureHttpForDev { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string? AccountId { get; set; }
    public string? ServerId { get; set; }
    public string ServerName { get; set; } = Environment.MachineName;
    public string Purpose { get; set; } = "SLM";
    public int IntervalSeconds { get; set; } = 300;
    public string[] Services { get; set; } = [];
    public FolderWatchOptions[] Folders { get; set; } = [];
    public DatabaseProbeOptions? Database { get; set; }
    /// <summary>Last settings revision taken from Sync; 0 = never. Kept with the settings so a rollback restores both.</summary>
    public int SettingsRevision { get; set; }

    public Uri ValidateBaseUrl()
    {
        if (!Uri.TryCreate(SyncBaseUrl?.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("Monitor:SyncBaseUrl must be a valid HTTP/HTTPS URL.");
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !AllowInsecureHttpForDev)
        {
            throw new InvalidOperationException("Monitor:SyncBaseUrl must use https:// unless AllowInsecureHttpForDev is true.");
        }

        return uri;
    }

    public void Validate()
    {
        ValidateBaseUrl();
        if (string.IsNullOrWhiteSpace(ClientId) || string.IsNullOrWhiteSpace(ClientSecret))
        {
            throw new InvalidOperationException("Monitor:ClientId and Monitor:ClientSecret are required.");
        }
        if (string.IsNullOrWhiteSpace(ServerId) && string.IsNullOrWhiteSpace(ServerName))
        {
            throw new InvalidOperationException("Monitor:ServerId or Monitor:ServerName is required.");
        }
        if (IntervalSeconds <= 0)
        {
            throw new InvalidOperationException("Monitor:IntervalSeconds must be greater than zero.");
        }
    }

    public bool IsConfigured(out string? reason)
    {
        try
        {
            Validate();
            reason = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            reason = ex.Message;
            return false;
        }
    }
}

public sealed class FolderWatchOptions
{
    public string Path { get; set; } = string.Empty;
    public bool IsErrorFolder { get; set; }
}

public sealed class DatabaseProbeOptions
{
    public string ConnectionString { get; set; } = string.Empty;
    public string[] Databases { get; set; } = [];
    public int TimeoutSeconds { get; set; } = 5;
}

public sealed record DrivePayload(string DriveName, int TotalGb, int FreeGb);
public sealed record ServiceStatusPayload(string ServiceName, string Status);
public sealed record FolderStatusPayload(string Path, int FileCount, int? OldestFileAgeMinutes, bool IsErrorFolder, string Status);
public sealed record DatabaseCheckPayload(string Name, string State);
public sealed record DatabaseStatusPayload(bool Reachable, int? LatencyMs, string Status, string? Error, IReadOnlyList<DatabaseCheckPayload> Databases);
public sealed record HostMetrics(int CpuUsagePercent, double RamUsageGb, int RamTotalGb, IReadOnlyList<DrivePayload> Drives, string OperatingSystem);

public sealed record HeartbeatPayload(
    string? ServerId,
    string? AccountId,
    string ServerName,
    string? Purpose,
    string? OperatingSystem,
    int CpuUsagePercent,
    double RamUsageGb,
    int? RamTotalGb,
    IReadOnlyList<DrivePayload> Drives,
    IReadOnlyList<ServiceStatusPayload> Services,
    IReadOnlyList<FolderStatusPayload> Folders,
    DatabaseStatusPayload? Database,
    DateTimeOffset CheckedAt,
    string? AgentVersion = null,
    int? SettingsRevision = null,
    int? IntervalSeconds = null,
    UpdateReport? Update = null,
    string? SettingsError = null)
{
    /// <summary>What Sync stores from every heartbeat: left out, it records 0 and empty. Values come from the saved config.</summary>
    public HeartbeatPayload Reporting(string agentVersion, MonitorOptions saved) => this with
    {
        AgentVersion = agentVersion,
        SettingsRevision = saved.SettingsRevision,
        IntervalSeconds = Math.Max(10, saved.IntervalSeconds),
    };
}
