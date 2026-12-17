using System.Text.Json;

namespace SamSync.Api.Auth;

public sealed record ApiResourceDescriptor(
    string Key,
    string Label,
    string Description,
    bool SupportsWrite = true,
    bool SupportsDelete = true);

public static class ApiPermissionCatalog
{
    public const string LevelNone = "none";
    public const string LevelRead = "read";
    public const string LevelWrite = "write";
    public const string LevelAdmin = "admin";

    public static readonly IReadOnlyList<string> ValidLevels =
    [
        LevelNone,
        LevelRead,
        LevelWrite,
        LevelAdmin,
    ];

    public static readonly IReadOnlyList<ApiResourceDescriptor> Resources =
    [
        new("accounts", "Accounts", "Customer CRM profiles & managed service details"),
        new("renewals", "Renewals", "Contract renewals & license schedules"),
        new("consultancy", "Consultancy", "Consultancy projects, PO/SOW refs, and delivery status"),
        new("tasks", "Consultancy Tasks", "Project tasks and effort tracking"),
        new("documents", "Documents", "Healthcheck and Buildsheet records"),
        new("servers", "Servers", "Master server specs, RAG status and telemetry", SupportsWrite: true, SupportsDelete: false),
        new("cases", "Support Cases", "Support cases and assignment state"),
        new("mappings", "ServiceNow Mappings", "ServiceNow account crosswalk mappings"),
        new("bugs", "Bugs & Features", "Bug reports and feature requests"),
        new("pages", "Page Studio", "Built-in page overrides and custom HTML pages", SupportsWrite: true, SupportsDelete: true),
        new("notes", "Timeline Notes", "Entity activity notes & timeline items"),
        new("automation", "Automation Engine", "Automation rules, job triggers, and run logs", SupportsWrite: true, SupportsDelete: false),
        new("notifications", "Notifications", "Dispatch in-app/platform notifications", SupportsWrite: true, SupportsDelete: false),
        new("releases", "Vendor Releases", "Vendor product versions synced from release notes pages", SupportsWrite: true, SupportsDelete: false),
    ];

    private static readonly Dictionary<string, ApiResourceDescriptor> ResourceLookup =
        Resources.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Dictionary<string, string> NormalizePermissions(IReadOnlyDictionary<string, string>? requested)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (requested is null)
        {
            return result;
        }

        foreach (var (rawKey, rawLevel) in requested)
        {
            var key = rawKey?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(key) || !ResourceLookup.TryGetValue(key, out var desc))
            {
                continue;
            }

            var level = rawLevel?.Trim().ToLowerInvariant() ?? LevelNone;
            if (!ValidLevels.Contains(level, StringComparer.OrdinalIgnoreCase) || level == LevelNone)
            {
                continue;
            }

            if (!desc.SupportsWrite)
            {
                level = LevelRead;
            }
            else if (!desc.SupportsDelete && level == LevelAdmin)
            {
                level = LevelWrite;
            }

            result[desc.Key] = level;
        }

        return result;
    }

    public static Dictionary<string, string> DeserializePermissions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions);
            return NormalizePermissions(parsed);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static string SerializePermissions(IReadOnlyDictionary<string, string>? requested)
        => JsonSerializer.Serialize(NormalizePermissions(requested), JsonOptions);

    public static IReadOnlyList<string> ExpandScopes(IReadOnlyDictionary<string, string> permissions)
    {
        var scopes = new List<string>();
        foreach (var desc in Resources)
        {
            if (!permissions.TryGetValue(desc.Key, out var level))
            {
                continue;
            }

            switch (level)
            {
                case LevelRead:
                    scopes.Add($"{desc.Key}:read");
                    break;
                case LevelWrite:
                    scopes.Add($"{desc.Key}:read");
                    scopes.Add($"{desc.Key}:write");
                    break;
                case LevelAdmin:
                    scopes.Add($"{desc.Key}:read");
                    scopes.Add($"{desc.Key}:write");
                    scopes.Add($"{desc.Key}:delete");
                    break;
            }
        }

        return scopes;
    }
}
