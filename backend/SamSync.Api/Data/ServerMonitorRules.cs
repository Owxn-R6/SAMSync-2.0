using System.Text.RegularExpressions;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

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

    public const string UnknownServerId = "The heartbeat sent a server ID that Sync doesn't know. Download the agent config again.";
    public const string WrongCustomer = "This monitor named a server that belongs to another customer. Check the customer in its config, or download the agent config again.";
    public const string WrongServer = "This monitor's sign-in is for one server, and it reported as another. Make a new setup file for this server.";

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

        if (req.AgentVersion is not null && MonitorRules.ParseVersion(req.AgentVersion) is null) return "AgentVersion must be a version number.";
        if (req.SettingsRevision is < 0) return "SettingsRevision must be zero or greater.";
        if (req.IntervalSeconds is < 1 or > 86400) return "IntervalSeconds must be 1 to 86400.";
        if (req.Update is { } update && (MonitorRules.ParseVersion(update.Version) is null || !MonitorRules.UpdateStates.Contains(update.State)))
        {
            return "Update needs a version number and a known state.";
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
        var staleness = age > SamSyncOrbit.SharedData.Entities.SamMasterServer.LateAfter ? "Red"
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

    public static List<string> DescribeIssues(MasterServer server, DateTimeOffset now)
    {
        var issues = new List<string>();
        var hasTelemetry = !string.IsNullOrWhiteSpace(server.LastTelemetryAt)
            && DateTimeOffset.TryParse(server.LastTelemetryAt, out _);

        if (hasTelemetry && DateTimeOffset.TryParse(server.LastTelemetryAt, out var at))
        {
            var age = now - at;
            if (age > TimeSpan.FromMinutes(30))
            {
                issues.Add($"Monitor offline (no heartbeat for {(int)Math.Floor(age.TotalMinutes)}m)");
            }
            else if (age > TimeSpan.FromMinutes(15))
            {
                issues.Add($"Monitor check-in stale ({(int)Math.Floor(age.TotalMinutes)}m ago)");
            }
        }

        foreach (var svc in server.Services ?? [])
        {
            if (!string.Equals(svc.Status?.Trim(), "Running", StringComparison.OrdinalIgnoreCase))
            {
                issues.Add($"Service {svc.ServiceName}: {svc.Status}");
            }
        }

        foreach (var folder in server.Folders ?? [])
        {
            if (folder.Status is "Red" or "Amber")
            {
                var kind = folder.IsErrorFolder ? "Error" : "Queue";
                var agePart = folder.OldestFileAgeMinutes is int ageMin ? $", oldest {ageMin}m" : string.Empty;
                issues.Add($"{kind} folder {folder.Path}: {folder.FileCount} files{agePart} ({folder.Status})");
            }
        }

        if (server.Database is { } db)
        {
            if (!db.Reachable)
            {
                issues.Add(string.IsNullOrWhiteSpace(db.Error)
                    ? "Database probe unreachable"
                    : $"Database probe unreachable: {db.Error}");
            }
            else
            {
                foreach (var d in db.Databases ?? [])
                {
                    if (!string.Equals(d.State?.Trim(), "ONLINE", StringComparison.OrdinalIgnoreCase))
                    {
                        issues.Add($"Database {d.Name}: {d.State}");
                    }
                }
                if ((db.LatencyMs ?? 0) >= 1000)
                {
                    issues.Add($"Database latency {db.LatencyMs} ms");
                }
            }
        }

        if (hasTelemetry || server.CpuUsagePercent > 0 || server.RamUsageGb > 0)
        {
            if (server.CpuUsagePercent >= 85)
            {
                issues.Add($"High CPU usage ({server.CpuUsagePercent}%)");
            }
            if (server.RamGb > 0 && (server.RamUsageGb / server.RamGb) * 100.0 >= 85.0)
            {
                issues.Add($"High RAM usage ({server.RamUsageGb:0.#}/{server.RamGb} GB)");
            }
            foreach (var d in server.Drives ?? [])
            {
                if (d.TotalGb <= 0) continue;
                var freePct = (d.FreeGb * 100.0) / d.TotalGb;
                if (freePct <= 15.0)
                {
                    issues.Add($"Low disk space on {d.DriveName} ({d.FreeGb} GB / {d.TotalGb} GB free)");
                }
            }
        }

        if (server.HardwareSpecStatus is "Amber" or "Red")
        {
            issues.Add($"Hardware spec RAG: {server.HardwareSpecStatus}");
        }
        if (server.ApplicationVersionStatus is "Amber" or "Red")
        {
            issues.Add($"Application version RAG: {server.ApplicationVersionStatus}");
        }

        return issues;
    }

    public static int RagRank(string? rag) => rag?.Trim() switch
    {
        "Red" => 2,
        "Amber" => 1,
        _ => 0
    };

    public static bool IsWorseRag(string? previousRag, string? nextRag)
        => RagRank(nextRag) > RagRank(previousRag);

    public static SyncMonitorSetupBundle BuildSetupBundle(MasterServer server, string baseUrl)
    {
        var services = (server.Services ?? [])
            .Select(s => s.ServiceName?.Trim())
            .Where(s => !string.IsNullOrEmpty(s))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (services.Count == 0)
        {
            services = DefaultServicesForPurpose(server.Purpose);
        }

        var folders = (server.Folders ?? [])
            .Where(f => !string.IsNullOrWhiteSpace(f.Path))
            .Select(f => new SyncMonitorSetupFolder { Path = f.Path.Trim(), IsErrorFolder = f.IsErrorFolder })
            .ToList();
        if (folders.Count == 0)
        {
            folders = DefaultFoldersForPurpose(server.Purpose);
        }

        var isSpe = string.Equals(server.HostingType, "SPE", StringComparison.OrdinalIgnoreCase);
        return new SyncMonitorSetupBundle
        {
            SchemaVersion = 1,
            Monitor = new SyncMonitorSetupMonitor
            {
                SyncBaseUrl = baseUrl.TrimEnd('/'),
                ServerId = server.Id,
                AccountId = isSpe || string.IsNullOrWhiteSpace(server.AccountId) ? null : server.AccountId,
                ServerName = server.ServerName,
                Purpose = server.Purpose,
                HostingType = isSpe ? "SPE" : "Dedicated",
                SpeEnvironment = isSpe ? server.SpeEnvironment : null,
                IntervalSeconds = 300,
                Services = services,
                Folders = folders,
                Database = null
            }
        };
    }

    public static List<EstateSpeEnvironmentSummary> BuildSpeSummaries(
        IReadOnlyList<MasterServer> servers,
        IReadOnlyList<Account> accounts)
    {
        var envs = servers
            .Where(s => s.HostingType == "SPE" && !string.IsNullOrWhiteSpace(s.SpeEnvironment))
            .Select(s => s.SpeEnvironment!)
            .Concat(accounts
                .Where(a => !a.IsRetired)
                .SelectMany(a => a.SpeEnvironmentsOf())
                .Where(ServerValidation.SpeEnvironments.Contains))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(e => e, StringComparer.Ordinal)
            .ToList();

        var summaries = new List<EstateSpeEnvironmentSummary>(envs.Count);
        foreach (var env in envs)
        {
            var envServers = servers
                .Where(s => s.HostingType == "SPE" && s.SpeEnvironment == env)
                .OrderBy(s => s.ServerName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var impactedMap = new Dictionary<string, ServerImpactedAccount>(StringComparer.Ordinal);
            foreach (var a in accounts.Where(a => !a.IsRetired && a.IsOnSpe(env)))
            {
                impactedMap[a.Id] = new ServerImpactedAccount { Id = a.Id, Name = a.Name, IsHotCustomer = a.IsHotCustomer };
            }
            foreach (var s in envServers)
            {
                foreach (var imp in s.ImpactedAccounts)
                {
                    impactedMap[imp.Id] = imp;
                }
            }

            var worst = "Green";
            foreach (var s in envServers)
            {
                if (!string.IsNullOrWhiteSpace(s.MonitorRag)) worst = Worst(worst, s.MonitorRag);
                worst = Worst(worst, s.HardwareSpecStatus, s.ApplicationVersionStatus);
            }

            summaries.Add(new EstateSpeEnvironmentSummary
            {
                SpeEnvironment = env,
                WorstRag = worst,
                ServerCount = envServers.Count,
                CustomerCount = impactedMap.Count,
                ActiveIssueCount = envServers.Sum(s => s.ActiveIssues.Count),
                Servers = envServers.Select(s => s.ServerName).ToList(),
                ImpactedAccounts = impactedMap.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList()
            });
        }

        return summaries;
    }

    public static EstateSnowAtlasTenant BuildSnowAtlasTenant(
        Account account,
        SnowAtlasSummary summary,
        OrbitTechnicalHealth? orbit)
    {
        var reading = summary.Reading;
        var extenders = reading?.Extenders ?? [];
        var connectors = reading?.Connectors ?? [];
        var connectorAlerts = new List<string>();
        foreach (var c in connectors)
        {
            var sync = c.Sync?.Trim() ?? string.Empty;
            var badSync = sync.Contains("error", StringComparison.OrdinalIgnoreCase)
                || sync.Contains("fail", StringComparison.OrdinalIgnoreCase)
                || sync.Contains("warn", StringComparison.OrdinalIgnoreCase);
            var hasProblemMessage = !string.IsNullOrWhiteSpace(c.Message)
                && !string.Equals(sync, "Synced", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sync, "OK", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sync, "Running", StringComparison.OrdinalIgnoreCase);
            if (badSync || hasProblemMessage)
            {
                connectorAlerts.Add(string.IsNullOrWhiteSpace(c.Message)
                    ? $"{c.Name}: {sync}"
                    : $"{c.Name}: {c.Message}");
            }
        }

        var orbitRag = orbit?.Score is null ? null : orbit.Band switch
        {
            "green" => "Green",
            "amber" => "Amber",
            "red" => "Red",
            _ => null
        };

        var reasons = new List<string>();
        // The demo's made-up connection is always off, so that nothing polls it. KEEP IN STEP with DemoFeed.ConnectionName
        if (summary.Connection is { Enabled: false, Name: not "Demo feed (made up)" })
        {
            reasons.Add("Connection disabled");
        }
        if (summary.Status == SnowAtlasReader.NoReading)
        {
            reasons.Add("No reading yet");
        }
        else if (summary.Status == SnowAtlasReader.NoConnection)
        {
            reasons.Add("No Snow Atlas connection");
        }
        else if (summary.Status == SnowAtlasReader.Unavailable)
        {
            reasons.Add("Readings unavailable");
        }

        if (reading is not null && reading.Problems.Count > 0)
        {
            reasons.Add($"Read errors: {string.Join(", ", reading.Problems)}");
        }

        var redExtenders = extenders.Count(x => string.Equals(x.State, "red", StringComparison.OrdinalIgnoreCase));
        var amberExtenders = extenders.Count(x => string.Equals(x.State, "amber", StringComparison.OrdinalIgnoreCase));
        if (redExtenders > 0) reasons.Add($"{redExtenders} extender{(redExtenders == 1 ? "" : "s")} red");
        if (amberExtenders > 0) reasons.Add($"{amberExtenders} extender{(amberExtenders == 1 ? "" : "s")} amber");
        if (connectorAlerts.Count > 0) reasons.Add($"{connectorAlerts.Count} connector alert{(connectorAlerts.Count == 1 ? "" : "s")}");
        if (orbitRag is "Red" or "Amber") reasons.Add($"ORBIT health: {orbitRag}");

        return new EstateSnowAtlasTenant
        {
            AccountId = account.Id,
            AccountName = account.Name,
            PlatformLocation = account.AllPlatforms().FirstOrDefault(p => p.Platform == "Snow Atlas")?.Location ?? account.PlatformLocation,
            IsHotCustomer = account.IsHotCustomer,
            SamSupportOwner = account.SamSupportOwner,
            SamSupportOwnerUserId = account.SamSupportOwnerUserId,
            OrbitScore = orbitRag is null ? null : orbit!.Score,
            OrbitRag = orbitRag,
            OrbitCheckedAt = orbitRag is null ? null : orbit!.CheckedAt,
            Status = summary.Status,
            ConnectionName = summary.Connection?.Name,
            ConnectionEnabled = summary.Connection?.Enabled,
            LastTestStatus = summary.Connection?.LastTestStatus,
            CheckedAt = reading?.CheckedAt.ToString("O"),
            ActiveDevices = reading?.Total,
            ReportingDevices = reading?.Reporting,
            ReportingPct = reading?.ReportingPct,
            TargetPct = reading?.TargetPct,
            Unseen90Days = reading?.Old90,
            NewestScan = reading?.NewestScan,
            Extenders = extenders
                .Select(e => new EstateSnowAtlasExtender(e.Name, e.Status, e.Release, e.LastHeartbeat, e.Disabled, e.State))
                .ToList(),
            ConnectorCount = connectors.Count,
            FailingConnectorCount = connectorAlerts.Count,
            ConnectorAlerts = connectorAlerts,
            ReadProblems = reading?.Problems ?? [],
            NeedsAttention = reasons.Count > 0,
            AttentionReasons = reasons
        };
    }

    public static bool IsSlmPlatform(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform)) return false;
        var p = platform.Trim();
        return string.Equals(p, "SLM", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "SPE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "SnowSLM", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "Snow SLM", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "SLM / SPE", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, "Snow License Manager", StringComparison.OrdinalIgnoreCase);
    }

    public static EstateSnowSlmTenant BuildSnowSlmTenant(
        Account account,
        SnowSlmSummary summary,
        OrbitTechnicalHealth? orbit,
        bool? isSpeShared = null,
        string? speEnvironment = null)
    {
        var reading = summary.Reading;
        var orbitRag = orbit?.Score is null ? null : orbit.Band switch
        {
            "green" => "Green",
            "amber" => "Amber",
            "red" => "Red",
            _ => null
        };

        var reasons = new List<string>();
        if (summary.Connection is { Enabled: false })
        {
            reasons.Add("Connection disabled");
        }
        if (summary.Status == SnowSlmReader.NoReading)
        {
            reasons.Add("No reading yet");
        }
        else if (summary.Status == SnowSlmReader.NoConnection)
        {
            reasons.Add("No Snow SLM connection");
        }
        else if (summary.Status == SnowSlmReader.Unavailable)
        {
            reasons.Add("Readings unavailable");
        }

        if (reading is not null && reading.Problems.Count > 0)
        {
            reasons.Add($"Read errors: {string.Join(", ", reading.Problems)}");
        }
        if (orbitRag is "Red" or "Amber")
        {
            reasons.Add($"ORBIT health: {orbitRag}");
        }

        var ownSpe = account.SpeEnvironmentsOf().FirstOrDefault(ServerValidation.SpeEnvironments.Contains);
        var isSpe = isSpeShared ?? account.AllPlatforms().Any(p => string.Equals(p.Platform, "SPE", StringComparison.OrdinalIgnoreCase));
        // The SLM tile shows the SLM or SPE platform, which needn't be the main one
        var slm = account.AllPlatforms().FirstOrDefault(p => IsSlmPlatform(p.Platform));
        var resolvedEnv = !string.IsNullOrWhiteSpace(speEnvironment)
            ? speEnvironment.Trim()
            : isSpe ? ownSpe : null;

        return new EstateSnowSlmTenant
        {
            AccountId = account.Id,
            AccountName = account.Name,
            Platform = slm?.Platform ?? account.Platform,
            PlatformLocation = slm?.Location ?? account.PlatformLocation ?? string.Empty,
            IsHotCustomer = account.IsHotCustomer,
            SamSupportOwner = account.SamSupportOwner,
            SamSupportOwnerUserId = account.SamSupportOwnerUserId,
            OrbitScore = orbitRag is null ? null : orbit!.Score,
            OrbitRag = orbitRag,
            OrbitCheckedAt = orbitRag is null ? null : orbit!.CheckedAt,
            Status = summary.Status,
            ConnectionName = summary.Connection?.Name,
            ConnectionEnabled = summary.Connection?.Enabled,
            LastTestStatus = summary.Connection?.LastTestStatus,
            IsSpeShared = isSpe,
            SpeEnvironment = resolvedEnv,
            CheckedAt = reading?.CheckedAt.ToString("O"),
            CustomerId = reading?.CustomerId,
            CustomerName = reading?.CustomerName,
            ActiveDevices = reading?.Total,
            InactiveDevices = reading?.Inactive,
            QuarantinedDevices = reading?.Quarantined,
            ReportingDevices = reading?.Reporting,
            ReportingDays = reading?.ReportingDays,
            ReportingPct = reading?.ReportingPct,
            TargetPct = reading?.TargetPct,
            Unseen90Days = reading?.Old90,
            NewestScan = reading?.NewestScan,
            UsersCount = reading?.UsersCount,
            ApplicationsCount = reading?.ApplicationsCount,
            LicencesCount = reading?.LicencesCount,
            AgentVersionsCount = reading?.Agents.Count ?? 0,
            AgentsChecked = reading?.AgentsChecked,
            AgentsSampled = reading?.AgentsSampled ?? false,
            ReadProblems = reading?.Problems ?? [],
            NeedsAttention = reasons.Count > 0,
            AttentionReasons = reasons
        };
    }

    private static List<string> DefaultServicesForPurpose(string? purpose) => purpose switch
    {
        "SLM" => ["SnowLicenseManagerWeb", "SnowLicenseManagerUpdateService", "SnowLicenseManagerEventWarehouse"],
        "Snow Inventory Server" => ["SnowInventoryServer5"],
        "Snow DB" => ["MSSQLSERVER"],
        "Snow Gateway" => ["SnowGateway"],
        "SIM" => ["SnowIntegrationManager"],
        "Snow Extender" => ["SnowExtender"],
        _ => []
    };

    private static List<SyncMonitorSetupFolder> DefaultFoldersForPurpose(string? purpose) => purpose switch
    {
        "SLM" =>
        [
            new() { Path = @"C:\Program Files\Snow Software\Snow License Manager\Services\DataUpdate\Incoming", IsErrorFolder = false },
            new() { Path = @"C:\Program Files\Snow Software\Snow License Manager\Services\DataUpdate\Error", IsErrorFolder = true }
        ],
        "Snow Inventory Server" =>
        [
            new() { Path = @"C:\ProgramData\SnowSoftware\Inventory\Server\Incoming", IsErrorFolder = false },
            new() { Path = @"C:\ProgramData\SnowSoftware\Inventory\Server\Error", IsErrorFolder = true }
        ],
        "Snow Gateway" =>
        [
            new() { Path = @"C:\ProgramData\SnowSoftware\Gateway\Incoming", IsErrorFolder = false },
            new() { Path = @"C:\ProgramData\SnowSoftware\Gateway\Error", IsErrorFolder = true }
        ],
        _ => []
    };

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
