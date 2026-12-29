using System.Text.Json;

namespace Sync.ServiceMonitor;

public static class InstallCliRunner
{
    public static int Run(string[] args, ISecretProtector? protector = null, IReadOnlyList<DiscoveredService>? discoveredServices = null)
    {
        var kv = ParseArgs(args);
        var configPath = kv.TryGetValue("config", out var explicitPath) && !string.IsNullOrWhiteSpace(explicitPath)
            ? explicitPath.Trim()
            : MonitorConfigStore.ResolveConfigPath(args);

        var options = File.Exists(configPath)
            ? MonitorConfigStore.Load(configPath, protector)
            : new MonitorOptions();

        if (HasValue(kv, "import-file"))
        {
            var importFile = kv["import-file"]!.Trim().Trim('"');
            // Fail the install rather than finish with no sign-in because of a mistyped path
            if (!File.Exists(importFile)) throw new FileNotFoundException($"Setup file not found: {importFile}");
            var json = File.ReadAllText(importFile);
            options = MonitorConfigStore.ImportSetupBundle(json, options);
            // The installer always passes its own defaults (URL, name, type, interval); what the setup file says wins over them
            foreach (var key in SuppliedByFile(json)) kv.Remove(key);
        }

        if (HasValue(kv, "sync-url")) options.SyncBaseUrl = kv["sync-url"]!.Trim();
        if (HasValue(kv, "client-id")) options.ClientId = kv["client-id"]!.Trim();
        if (HasValue(kv, "client-secret")) options.ClientSecret = kv["client-secret"]!.Trim();
        if (HasValue(kv, "server-id")) options.ServerId = kv["server-id"]!.Trim();
        if (HasValue(kv, "account-id")) options.AccountId = kv["account-id"]!.Trim();
        if (HasValue(kv, "server-name")) options.ServerName = kv["server-name"]!.Trim();
        if (HasValue(kv, "purpose")) options.Purpose = kv["purpose"]!.Trim();

        if (HasValue(kv, "interval") && int.TryParse(kv["interval"], out var intervalSec) && intervalSec >= 10)
        {
            options.IntervalSeconds = intervalSec;
        }

        if (HasValue(kv, "allow-http") && TryParseBool(kv["allow-http"], out var allowHttp))
        {
            options.AllowInsecureHttpForDev = allowHttp;
        }

        var applyPreset = HasValue(kv, "apply-preset") && TryParseBool(kv["apply-preset"], out var p) && p;
        if (applyPreset)
        {
            var services = discoveredServices ?? WindowsServiceCatalog.ListInstalledServices();
            if (options.Services.Length == 0 || !HasValue(kv, "services"))
            {
                options.Services = ServerRolePresets.ResolvePresetServices(options.Purpose, services);
            }
            if (options.Folders.Length == 0)
            {
                options.Folders = ServerRolePresets.CloneDefaultFolders(options.Purpose);
            }
        }

        if (HasValue(kv, "services"))
        {
            options.Services = kv["services"]!
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        if (HasValue(kv, "enable-db") && TryParseBool(kv["enable-db"], out var enableDb))
        {
            if (!enableDb)
            {
                options.Database = null;
            }
            else
            {
                var sqlServer = HasValue(kv, "sql-server") ? kv["sql-server"]!.Trim() : "localhost";
                var databases = HasValue(kv, "sql-databases")
                    ? kv["sql-databases"]!.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    : ServerRolePresets.GetPreset("Snow DB").DefaultDatabases;

                options.Database = new DatabaseProbeOptions
                {
                    ConnectionString = $"Server={sqlServer};Integrated Security=True;Encrypt=True;TrustServerCertificate=False;",
                    Databases = databases,
                    TimeoutSeconds = 5
                };
            }
        }

        if (string.IsNullOrWhiteSpace(options.ServerName))
        {
            options.ServerName = Environment.MachineName;
        }

        MonitorConfigStore.Save(configPath, options, protector);
        return 0;
    }

    private static IEnumerable<string> SuppliedByFile(string json)
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["syncBaseUrl"] = "sync-url", ["clientId"] = "client-id", ["clientSecret"] = "client-secret", ["serverId"] = "server-id",
            ["accountId"] = "account-id", ["serverName"] = "server-name", ["purpose"] = "purpose", ["intervalSeconds"] = "interval",
        };
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var monitor = doc.RootElement.EnumerateObject().First(p => p.Name.Equals("monitor", StringComparison.OrdinalIgnoreCase)).Value;
        return monitor.EnumerateObject()
            .Where(p => keys.ContainsKey(p.Name) && p.Value.ValueKind != JsonValueKind.Null && !string.IsNullOrWhiteSpace(p.Value.ToString()))
            .Select(p => keys[p.Name])
            .ToList();
    }

    private static Dictionary<string, string?> ParseArgs(string[] args)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal)) continue;
            var key = arg[2..];
            if (string.IsNullOrWhiteSpace(key)) continue;

            var eq = key.IndexOf('=');
            if (eq > 0)
            {
                map[key[..eq]] = key[(eq + 1)..];
                continue;
            }

            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                map[key] = args[++i];
                // A path pasted with its quotes into the installer splits at its spaces; put it back together
                while (key.Equals("import-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    map[key] += " " + args[++i];
                }
            }
            else
            {
                map[key] = "true";
            }
        }
        return map;
    }

    private static bool HasValue(Dictionary<string, string?> map, string key)
        => map.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val);

    private static bool TryParseBool(string? value, out bool result)
    {
        result = false;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        if (v is "1" or "true" or "TRUE" or "yes" or "YES")
        {
            result = true;
            return true;
        }
        if (v is "0" or "false" or "FALSE" or "no" or "NO")
        {
            result = false;
            return true;
        }
        return bool.TryParse(v, out result);
    }
}
