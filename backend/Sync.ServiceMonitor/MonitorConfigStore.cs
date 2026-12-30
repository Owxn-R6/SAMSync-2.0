using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sync.ServiceMonitor;

public interface IMonitorConfigProvider
{
    string ConfigPath { get; }
    MonitorOptions GetCurrent();
}

public sealed class MonitorConfigFileProvider(
    string configPath,
    ISecretProtector? protector = null,
    MonitorOptions? fallback = null) : IMonitorConfigProvider
{
    private readonly ISecretProtector _protector = protector ?? new WindowsDpapiSecretProtector();
    private readonly object _lock = new();
    private DateTime _lastWriteUtc = DateTime.MinValue;
    private MonitorOptions _cached = fallback ?? new MonitorOptions();

    public string ConfigPath { get; } = configPath;

    public MonitorOptions GetCurrent()
    {
        lock (_lock)
        {
            if (!File.Exists(ConfigPath))
            {
                return _cached;
            }

            var writeUtc = File.GetLastWriteTimeUtc(ConfigPath);
            if (writeUtc != _lastWriteUtc)
            {
                _cached = MonitorConfigStore.Load(ConfigPath, _protector);
                _lastWriteUtc = writeUtc;
            }
            return _cached;
        }
    }
}

public static class MonitorConfigStore
{
    public const string DefaultWindowsConfigPath = @"C:\ProgramData\Sync\ServiceMonitor\config.json";
    public const string ConfigPathEnvVar = "SYNC_MONITOR_CONFIG_PATH";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string ResolveConfigPath(string[]? args = null)
    {
        if (args is { Length: > 0 })
        {
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--config", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    return Path.GetFullPath(args[i + 1].Trim());
                }
            }
        }

        var envPath = Environment.GetEnvironmentVariable(ConfigPathEnvVar);
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            return Path.GetFullPath(envPath.Trim());
        }

        if (OperatingSystem.IsWindows())
        {
            return DefaultWindowsConfigPath;
        }

        var local = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        return local;
    }

    public static MonitorOptions Load(string path, ISecretProtector? protector = null)
    {
        if (!File.Exists(path)) return new MonitorOptions();
        var json = File.ReadAllText(path);
        var doc = JsonSerializer.Deserialize<ConfigEnvelope>(json, JsonOptions);
        var opts = doc?.Monitor ?? new MonitorOptions();

        var secretProtector = protector ?? new WindowsDpapiSecretProtector();
        if (!string.IsNullOrEmpty(opts.ClientSecret))
        {
            opts.ClientSecret = secretProtector.Unprotect(opts.ClientSecret);
        }
        if (opts.Database is not null && !string.IsNullOrEmpty(opts.Database.ConnectionString))
        {
            opts.Database.ConnectionString = secretProtector.Unprotect(opts.Database.ConnectionString);
        }

        opts.Services ??= [];
        opts.Folders ??= [];
        return opts;
    }

    public static void Save(string path, MonitorOptions options, ISecretProtector? protector = null)
    {
        var fullPath = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            if (OperatingSystem.IsWindows())
            {
                ApplyDirectoryAclWindows(dir);
            }
        }

        var secretProtector = protector ?? new WindowsDpapiSecretProtector();
        var copy = CloneForSave(options, secretProtector);
        // Revisions are counted per server: set up as another one, this starts again from nothing.
        // The caller's object is cleared too, so saving it a second time cannot bring the old number back.
        if (File.Exists(fullPath) && !SameServer(fullPath, copy.ServerId))
        {
            options.SettingsRevision = copy.SettingsRevision = 0;
        }
        var envelope = new ConfigEnvelope { Monitor = copy };
        var json = JsonSerializer.Serialize(envelope, JsonOptions);

        var tempPath = fullPath + ".tmp";
        File.WriteAllText(tempPath, json);
        if (OperatingSystem.IsWindows())
        {
            ApplyFileAclWindows(tempPath);
        }
        File.Move(tempPath, fullPath, overwrite: true);
        if (OperatingSystem.IsWindows())
        {
            ApplyFileAclWindows(fullPath);
        }
    }

    private static bool SameServer(string path, string? serverId)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<ConfigEnvelope>(File.ReadAllText(path), JsonOptions)?.Monitor?.ServerId;
            return string.Equals(saved?.Trim() ?? "", serverId ?? "", StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static MonitorOptions ImportSetupBundle(string bundleJson, MonitorOptions? existing = null)
    {
        var envelope = JsonSerializer.Deserialize<SetupBundleEnvelope>(bundleJson, JsonOptions)
            ?? throw new InvalidOperationException("Setup config file is empty or invalid JSON.");
        var incoming = envelope.Monitor
            ?? throw new InvalidOperationException("Setup config file is missing the 'Monitor' section.");

        var target = existing is null ? new MonitorOptions() : ClonePlain(existing);
        if (!string.IsNullOrWhiteSpace(incoming.SyncBaseUrl)) target.SyncBaseUrl = incoming.SyncBaseUrl.Trim();
        if (!string.IsNullOrWhiteSpace(incoming.ClientId)) target.ClientId = incoming.ClientId.Trim();
        if (!string.IsNullOrWhiteSpace(incoming.ClientSecret)) target.ClientSecret = incoming.ClientSecret.Trim();
        if (!string.IsNullOrWhiteSpace(incoming.ServerId)) target.ServerId = incoming.ServerId.Trim();
        if (incoming.AccountId is not null) target.AccountId = string.IsNullOrWhiteSpace(incoming.AccountId) ? null : incoming.AccountId.Trim();
        if (!string.IsNullOrWhiteSpace(incoming.ServerName)) target.ServerName = incoming.ServerName.Trim();
        if (!string.IsNullOrWhiteSpace(incoming.Purpose)) target.Purpose = incoming.Purpose.Trim();
        if (incoming.IntervalSeconds > 0) target.IntervalSeconds = incoming.IntervalSeconds;
        if (incoming.Services is { Length: > 0 })
        {
            target.Services = incoming.Services
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        if (incoming.Folders is { Length: > 0 })
        {
            target.Folders = incoming.Folders
                .Where(f => !string.IsNullOrWhiteSpace(f.Path))
                .Select(f => new FolderWatchOptions { Path = f.Path.Trim(), IsErrorFolder = f.IsErrorFolder })
                .ToArray();
        }

        return target;
    }

    private static MonitorOptions CloneForSave(MonitorOptions src, ISecretProtector protector) => new()
    {
        SyncBaseUrl = src.SyncBaseUrl?.Trim() ?? string.Empty,
        AllowInsecureHttpForDev = src.AllowInsecureHttpForDev,
        ClientId = src.ClientId?.Trim() ?? string.Empty,
        ClientSecret = string.IsNullOrWhiteSpace(src.ClientSecret) ? string.Empty : protector.Protect(src.ClientSecret.Trim()),
        AccountId = string.IsNullOrWhiteSpace(src.AccountId) ? null : src.AccountId.Trim(),
        ServerId = string.IsNullOrWhiteSpace(src.ServerId) ? null : src.ServerId.Trim(),
        ServerName = string.IsNullOrWhiteSpace(src.ServerName) ? Environment.MachineName : src.ServerName.Trim(),
        Purpose = string.IsNullOrWhiteSpace(src.Purpose) ? "SLM" : src.Purpose.Trim(),
        SettingsRevision = src.SettingsRevision,
        IntervalSeconds = Math.Max(10, src.IntervalSeconds),
        Services = (src.Services ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray(),
        Folders = (src.Folders ?? [])
            .Where(f => !string.IsNullOrWhiteSpace(f.Path))
            .Select(f => new FolderWatchOptions { Path = f.Path.Trim(), IsErrorFolder = f.IsErrorFolder })
            .ToArray(),
        Database = src.Database is null || string.IsNullOrWhiteSpace(src.Database.ConnectionString)
            ? null
            : new DatabaseProbeOptions
            {
                ConnectionString = protector.Protect(src.Database.ConnectionString.Trim()),
                Databases = (src.Database.Databases ?? [])
                    .Where(d => !string.IsNullOrWhiteSpace(d))
                    .Select(d => d.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                TimeoutSeconds = Math.Clamp(src.Database.TimeoutSeconds, 1, 30)
            }
    };

    private static MonitorOptions ClonePlain(MonitorOptions src) => new()
    {
        SyncBaseUrl = src.SyncBaseUrl,
        AllowInsecureHttpForDev = src.AllowInsecureHttpForDev,
        ClientId = src.ClientId,
        ClientSecret = src.ClientSecret,
        AccountId = src.AccountId,
        ServerId = src.ServerId,
        ServerName = src.ServerName,
        Purpose = src.Purpose,
        SettingsRevision = src.SettingsRevision,
        IntervalSeconds = src.IntervalSeconds,
        Services = [.. (src.Services ?? [])],
        Folders = (src.Folders ?? []).Select(f => new FolderWatchOptions { Path = f.Path, IsErrorFolder = f.IsErrorFolder }).ToArray(),
        Database = src.Database is null
            ? null
            : new DatabaseProbeOptions
            {
                ConnectionString = src.Database.ConnectionString,
                Databases = [.. (src.Database.Databases ?? [])],
                TimeoutSeconds = src.Database.TimeoutSeconds
            }
    };

    [SupportedOSPlatform("windows")]
    private static void ApplyDirectoryAclWindows(string directoryPath)
    {
        var info = new DirectoryInfo(directoryPath);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(systemSid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(adminsSid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void ApplyFileAclWindows(string filePath)
    {
        var info = new FileInfo(filePath);
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        security.AddAccessRule(new FileSystemAccessRule(systemSid, FileSystemRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(adminsSid, FileSystemRights.FullControl, AccessControlType.Allow));
        info.SetAccessControl(security);
    }

    private sealed class ConfigEnvelope
    {
        public MonitorOptions Monitor { get; set; } = new();
    }

    private sealed class SetupBundleEnvelope
    {
        public int SchemaVersion { get; set; } = 1;
        public MonitorOptions? Monitor { get; set; }
    }
}
