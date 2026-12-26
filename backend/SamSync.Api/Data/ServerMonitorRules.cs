using System.Text.RegularExpressions;
using SamSync.Api.Models;

namespace SamSync.Api.Data;

/// <summary>Validates server monitor heartbeats, sanitizes database error summaries, and computes monitor RAG.</summary>
public static partial class ServerMonitorRules
{
    public const int MaxServices = 50;
    public const int MaxFolders = 20;
    public const int MaxDrives = 20;
    public const int MaxDatabases = 10;
    private const int MaxNameLength = 200;
    private const int MaxPathLength = 500;
    private const int MaxErrorLength = 200;

    public sealed record EvaluationResult(
        string MonitorRag,
        List<ServerFolderStatus> Folders,
        ServerDatabaseStatus? Database);

    public static string? Validate(ServerHeartbeatRequest? req)
    {
        if (req is null) return "Heartbeat payload is required.";

        var serverId = req.ServerId?.Trim() ?? string.Empty;
        var serverName = req.ServerName?.Trim() ?? string.Empty;
        if (serverId.Length == 0 && serverName.Length == 0) return "ServerId or ServerName is required.";
        if (serverName.Length > MaxNameLength) return $"ServerName must be {MaxNameLength} characters or fewer.";
        if (serverId.Length > MaxNameLength) return $"ServerId must be {MaxNameLength} characters or fewer.";
        if ((req.AccountId?.Trim().Length ?? 0) > MaxNameLength) return $"AccountId must be {MaxNameLength} characters or fewer.";

        if (!string.IsNullOrWhiteSpace(req.Purpose) && !ServerValidation.Purposes.Contains(req.Purpose.Trim()))
        {
            return $"Purpose must be one of: {string.Join(", ", ServerValidation.Purposes)}.";
        }
        if ((req.OperatingSystem?.Length ?? 0) > MaxNameLength) return $"OperatingSystem must be {MaxNameLength} characters or fewer.";
        if (req.CpuUsagePercent is < 0 or > 100) return "CpuUsagePercent must be between 0 and 100.";
        if (double.IsNaN(req.RamUsageGb) || double.IsInfinity(req.RamUsageGb) || req.RamUsageGb is < 0 or > 65536)
        {
            return "RamUsageGb must be between 0 and 65536.";
        }
        if (req.RamTotalGb is < 0 or > 65536) return "RamTotalGb must be between 0 and 65536.";

        if ((req.Services?.Count ?? 0) > MaxServices) return $"Services must contain {MaxServices} items or fewer.";
        if ((req.Folders?.Count ?? 0) > MaxFolders) return $"Folders must contain {MaxFolders} items or fewer.";
        if ((req.Drives?.Count ?? 0) > MaxDrives) return $"Drives must contain {MaxDrives} items or fewer.";
        if ((req.Database?.Databases?.Count ?? 0) > MaxDatabases) return $"Databases must contain {MaxDatabases} items or fewer.";

        if (req.Drives is not null)
        {
            foreach (var d in req.Drives)
            {
                if (string.IsNullOrWhiteSpace(d.DriveName) || d.DriveName.Length > 100) return "DriveName must be 1 to 100 characters.";
                if (d.TotalGb < 0 || d.FreeGb < 0) return "Drive capacity values must be zero or greater.";
            }
        }

        if (req.Services is not null)
        {
            foreach (var s in req.Services)
            {
                if (string.IsNullOrWhiteSpace(s.ServiceName) || s.ServiceName.Length > MaxNameLength)
                {
                    return $"ServiceName must be 1 to {MaxNameLength} characters.";
                }
                if ((s.Status?.Length ?? 0) > 50) return "Service status must be 50 characters or fewer.";
            }
        }

        if (req.Folders is not null)
        {
            foreach (var f in req.Folders)
            {
                if (string.IsNullOrWhiteSpace(f.Path) || f.Path.Length > MaxPathLength)
                {
                    return $"Folder path must be 1 to {MaxPathLength} characters.";
                }
                if (f.FileCount < 0) return "Folder FileCount must be zero or greater.";
                if (f.OldestFileAgeMinutes is < 0) return "Folder OldestFileAgeMinutes must be zero or greater.";
            }
        }

        if (req.Database is not null)
        {
            if (req.Database.LatencyMs is < 0) return "Database LatencyMs must be zero or greater.";
            foreach (var db in req.Database.Databases ?? [])
            {
                if (string.IsNullOrWhiteSpace(db.Name) || db.Name.Length > MaxNameLength)
                {
                    return $"Database name must be 1 to {MaxNameLength} characters.";
                }
                if ((db.State?.Length ?? 0) > 50) return "Database state must be 50 characters or fewer.";
            }
        }

        return null;
    }

    public static EvaluationResult Evaluate(ServerHeartbeatRequest req, int ramTotalGb)
    {
        var rag = "Green";

        foreach (var svc in req.Services ?? [])
        {
            rag = Worst(rag, ServiceRag(svc.Status));
        }

        var folders = new List<ServerFolderStatus>(req.Folders?.Count ?? 0);
        foreach (var folder in req.Folders ?? [])
        {
            var status = FolderRag(folder);
            rag = Worst(rag, status);
            folders.Add(new ServerFolderStatus
            {
                Path = folder.Path.Trim(),
                FileCount = folder.FileCount,
                OldestFileAgeMinutes = folder.OldestFileAgeMinutes,
                IsErrorFolder = folder.IsErrorFolder,
                Status = status
            });
        }

        ServerDatabaseStatus? database = null;
        if (req.Database is not null)
        {
            var dbStatus = DatabaseRag(req.Database);
            rag = Worst(rag, dbStatus);
            database = new ServerDatabaseStatus
            {
                Reachable = req.Database.Reachable,
                LatencyMs = req.Database.LatencyMs,
                Status = dbStatus,
                Error = SanitizeDatabaseError(req.Database.Error),
                Databases = (req.Database.Databases ?? [])
                    .Select(d => new ServerDatabaseCheck { Name = d.Name.Trim(), State = d.State.Trim() })
                    .ToList()
            };
        }

        rag = Worst(rag, PerfRag(req.CpuUsagePercent, req.RamUsageGb, ramTotalGb, req.Drives));
        return new EvaluationResult(rag, folders, database);
    }

    public static string ApplyStaleness(string? storedMonitorRag, DateTimeOffset lastTelemetryAt, DateTimeOffset now)
    {
        var age = now - lastTelemetryAt;
        var staleness = age > TimeSpan.FromMinutes(30) ? "Red"
            : age > TimeSpan.FromMinutes(15) ? "Amber"
            : "Green";
        return Worst(NormalizeRag(storedMonitorRag), staleness);
    }

    public static string? SanitizeDatabaseError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error)) return null;

        var sanitized = SecretOrConnStringRegex().Replace(error, "[redacted]");
        sanitized = UriCredentialsRegex().Replace(sanitized, "://[redacted]@");
        sanitized = WhitespaceRegex().Replace(sanitized, " ").Trim();
        if (sanitized.Length == 0) return "Database connection error.";
        return sanitized.Length <= MaxErrorLength ? sanitized : sanitized[..MaxErrorLength];
    }

    private static string ServiceRag(string? status)
    {
        var s = status?.Trim() ?? string.Empty;
        if (string.Equals(s, "Running", StringComparison.OrdinalIgnoreCase)) return "Green";
        if (string.Equals(s, "StartPending", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "StopPending", StringComparison.OrdinalIgnoreCase))
        {
            return "Amber";
        }
        return "Red";
    }

    private static string FolderRag(ServerFolderStatus f)
    {
        string computed;
        if (f.IsErrorFolder)
        {
            computed = f.FileCount >= 100 ? "Red" : f.FileCount >= 10 ? "Amber" : "Green";
        }
        else
        {
            var age = f.OldestFileAgeMinutes ?? 0;
            computed = (age >= 240 || f.FileCount >= 2000) ? "Red"
                : (age >= 60 || f.FileCount >= 500) ? "Amber"
                : "Green";
        }

        // Preserve host-reported escalation (e.g. missing/inaccessible folder -> Red), never allow client downgrade.
        return Worst(computed, NormalizeRag(f.Status));
    }

    private static string DatabaseRag(ServerDatabaseStatus db)
    {
        if (!db.Reachable || (db.Databases ?? []).Any(d => !string.Equals(d.State?.Trim(), "ONLINE", StringComparison.OrdinalIgnoreCase)))
        {
            return "Red";
        }
        if ((db.LatencyMs ?? 0) >= 1000) return "Amber";
        return "Green";
    }

    private static string PerfRag(int cpuPct, double ramUsageGb, int ramTotalGb, IReadOnlyList<ServerDrive>? drives)
    {
        var rag = cpuPct >= 95 ? "Red" : cpuPct >= 85 ? "Amber" : "Green";

        if (ramTotalGb > 0)
        {
            var ramPct = (ramUsageGb / ramTotalGb) * 100.0;
            rag = Worst(rag, ramPct >= 95 ? "Red" : ramPct >= 85 ? "Amber" : "Green");
        }

        foreach (var d in drives ?? [])
        {
            if (d.TotalGb <= 0) continue;
            var freePct = (d.FreeGb * 100.0) / d.TotalGb;
            rag = Worst(rag, freePct <= 10 ? "Red" : freePct <= 15 ? "Amber" : "Green");
        }

        return rag;
    }

    public static string Worst(params string[] rags)
    {
        var worst = "Green";
        foreach (var r in rags)
        {
            if (string.Equals(r, "Red", StringComparison.OrdinalIgnoreCase)) return "Red";
            if (string.Equals(r, "Amber", StringComparison.OrdinalIgnoreCase)) worst = "Amber";
        }
        return worst;
    }

    private static string NormalizeRag(string? rag) => rag?.Trim() switch
    {
        "Red" => "Red",
        "Amber" => "Amber",
        _ => "Green"
    };

    [GeneratedRegex(@"(?i)\b(password|pwd|user\s*id|uid|secret|token|connection\s*string|data\s*source|server|initial\s*catalog|integrated\s*security|trusted_connection|trustservercertificate)\s*=\s*[^;\r\n]*")]
    private static partial Regex SecretOrConnStringRegex();

    [GeneratedRegex(@"://[^/\s@]+@")]
    private static partial Regex UriCredentialsRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
