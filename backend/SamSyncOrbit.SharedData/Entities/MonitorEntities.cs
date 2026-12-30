namespace SamSyncOrbit.SharedData.Entities;

/// <summary>A signed Sync Service Monitor release an Admin fetched (db/166). The manifest bytes are what was signed.</summary>
public sealed class SamMonitorRelease
{
    public string Version { get; set; } = string.Empty;
    public string CommitSha { get; set; } = string.Empty;
    public string MsiSha256 { get; set; } = string.Empty;
    public long MsiSize { get; set; }
    public byte[] Manifest { get; set; } = [];
    public string KeyId { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;
    public DateTimeOffset BuiltAt { get; set; }
    /// <summary>Downloaded, Testing, Released or Superseded. At most one is Testing or Released.</summary>
    public string State { get; set; } = "Downloaded";
    public bool Paused { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}

/// <summary>One server's monitor: what it last reported, and what an Admin asked of it (db/166).</summary>
public sealed class SamMonitorServer
{
    public Guid ServerId { get; set; }
    public string? AgentVersion { get; set; }
    public int? IntervalSeconds { get; set; }
    public int AppliedRevision { get; set; }
    public string? UpdateVersion { get; set; }
    public string? UpdateState { get; set; }
    public string? UpdateError { get; set; }
    public string? SettingsError { get; set; }
    public DateTimeOffset? ReportedAt { get; set; }
    public bool TestGroup { get; set; }
    /// <summary>The version last offered to this server: a finished update state for any other is ignored.</summary>
    public string? OfferedVersion { get; set; }
    public string? InstallNowVersion { get; set; }
    /// <summary>The version that failed or rolled back here: not offered again until Retry.</summary>
    public string? FailedVersion { get; set; }
    public string? SettingsJson { get; set; }
    public int SettingsRevision { get; set; }
}

/// <summary>A customer whose servers aren't sent monitor updates (db/166).</summary>
public sealed class SamMonitorUpdatesOff
{
    public Guid AccountId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
