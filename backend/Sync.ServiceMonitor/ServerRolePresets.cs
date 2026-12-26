namespace Sync.ServiceMonitor;

public sealed record DiscoveredService(string ServiceName, string DisplayName, string Status, bool IsSnowOrSqlRelated);

public sealed record ServerRolePreset(
    string Purpose,
    string[] DefaultServices,
    string[] ServiceMatchPrefixes,
    FolderWatchOptions[] DefaultFolders,
    bool EnableDatabaseProbeByDefault,
    string[] DefaultDatabases);

public static class ServerRolePresets
{
    public static readonly IReadOnlyList<string> AllPurposes =
    [
        "SLM",
        "Snow Inventory Server",
        "Snow DB",
        "Snow Gateway",
        "SIM",
        "Snow Extender"
    ];

    private static readonly IReadOnlyDictionary<string, ServerRolePreset> Presets =
        new Dictionary<string, ServerRolePreset>(StringComparer.OrdinalIgnoreCase)
        {
            ["SLM"] = new(
                "SLM",
                ["SnowLicenseManagerWeb", "SnowLicenseManagerUpdateService", "SnowLicenseManagerEventWarehouse"],
                ["SnowLicenseManager", "SnowUpdateService", "SnowDataUpdate"],
                [
                    new() { Path = @"C:\Program Files\Snow Software\Snow License Manager\Services\DataUpdate\Incoming", IsErrorFolder = false },
                    new() { Path = @"C:\Program Files\Snow Software\Snow License Manager\Services\DataUpdate\Error", IsErrorFolder = true }
                ],
                false,
                []),
            ["Snow Inventory Server"] = new(
                "Snow Inventory Server",
                ["SnowInventoryServer5"],
                ["SnowInventory"],
                [
                    new() { Path = @"C:\ProgramData\SnowSoftware\Inventory\Server\Incoming", IsErrorFolder = false },
                    new() { Path = @"C:\ProgramData\SnowSoftware\Inventory\Server\Error", IsErrorFolder = true }
                ],
                false,
                []),
            ["Snow DB"] = new(
                "Snow DB",
                ["MSSQLSERVER"],
                ["MSSQL", "SQLAgent", "SQLSERVERAGENT"],
                [],
                true,
                ["SnowLicenseManager", "SnowInventory"]),
            ["Snow Gateway"] = new(
                "Snow Gateway",
                ["SnowGateway"],
                ["SnowGateway"],
                [
                    new() { Path = @"C:\ProgramData\SnowSoftware\Gateway\Incoming", IsErrorFolder = false },
                    new() { Path = @"C:\ProgramData\SnowSoftware\Gateway\Error", IsErrorFolder = true }
                ],
                false,
                []),
            ["SIM"] = new(
                "SIM",
                ["SnowIntegrationManager"],
                ["SnowIntegration", "SnowConnector"],
                [],
                false,
                []),
            ["Snow Extender"] = new(
                "Snow Extender",
                ["SnowExtender"],
                ["SnowExtender"],
                [],
                false,
                [])
        };

    public static ServerRolePreset GetPreset(string? purpose)
    {
        if (!string.IsNullOrWhiteSpace(purpose) && Presets.TryGetValue(purpose.Trim(), out var preset))
        {
            return preset;
        }
        return Presets["SLM"];
    }

    public static string[] ResolvePresetServices(string? purpose, IReadOnlyList<DiscoveredService>? installed)
    {
        var preset = GetPreset(purpose);
        if (installed is { Count: > 0 })
        {
            var matched = installed
                .Where(svc => preset.ServiceMatchPrefixes.Any(prefix =>
                    svc.ServiceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    || svc.DisplayName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                .Select(svc => svc.ServiceName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (matched.Length > 0) return matched;
        }

        return [.. preset.DefaultServices];
    }

    public static FolderWatchOptions[] CloneDefaultFolders(string? purpose) =>
        GetPreset(purpose).DefaultFolders
            .Select(f => new FolderWatchOptions { Path = f.Path, IsErrorFolder = f.IsErrorFolder })
            .ToArray();

    public static bool IsSnowOrSqlService(string serviceName, string displayName)
    {
        return ContainsAny(serviceName, "Snow", "MSSQL", "SQLServer", "SQLAgent", "Flexera")
            || ContainsAny(displayName, "Snow", "SQL Server", "Flexera");
    }

    private static bool ContainsAny(string value, params string[] terms)
    {
        foreach (var term in terms)
        {
            if (value.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
