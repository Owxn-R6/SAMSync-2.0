using System.Text.Json;

namespace SamSyncOrbit.SharedData.Auth;

public sealed record UnifiedApiResourceDescriptor(
    string Key,
    string Label,
    string Description,
    string App,
    bool SupportsWrite = true,
    bool SupportsDelete = true,
    string? GrantScope = null);

/// <summary>
/// The one API client resource and scope catalog: the Admin console grants from it and SAMSync.Api expands tokens from it.
/// A resource grants `key:read`, `key:write`, `key:delete` by level. One with a GrantScope is an on/off grant of that one
/// scope (saved as level read), for rights that are not part of a level, such as retiring an account.
/// </summary>
public static class UnifiedApiPermissionCatalog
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

    public static readonly IReadOnlyList<UnifiedApiResourceDescriptor> Resources =
    [
        // SAMSync domain resources
        new("accounts", "Accounts", "Customer CRM profiles & managed service details", "samsync"),
        new("accounts_retire", "Retire Customers", "Retire a customer when the customer leaves, or reinstate it", "samsync", SupportsWrite: false, SupportsDelete: false, GrantScope: "accounts:retire"),
        new("accounts_lists", "Customer People Lists", "Add or remove names on the customer people lists", "samsync", SupportsWrite: false, SupportsDelete: false, GrantScope: "accounts:lists"),
        new("renewals", "Renewals", "Contract renewals & license schedules", "samsync"),
        new("consultancy", "Consultancy", "Consultancy projects, PO/SOW refs, and delivery status", "samsync"),
        new("consultancy_finance", "Consultancy Finance", "See revenue and gross profit on consultancy projects", "samsync", SupportsWrite: false, SupportsDelete: false, GrantScope: "consultancy:finance"),
        new("tasks", "Consultancy Tasks", "Project tasks and effort tracking", "samsync"),
        new("documents", "Documents", "Healthcheck and Buildsheet records", "samsync"),
        new("servers", "Servers", "Master server specs, RAG status and telemetry", "samsync", SupportsWrite: true, SupportsDelete: false),
        new("servers_heartbeat", "Server Heartbeat", "For server monitors: report a server's health and nothing else", "samsync", SupportsWrite: false, SupportsDelete: false, GrantScope: "servers:heartbeat"),
        new("cases", "Support Cases", "Support cases and assignment state", "samsync"),
        new("mappings", "ServiceNow Mappings", "ServiceNow account crosswalk mappings", "samsync"),
        new("notes", "Timeline Notes", "Entity activity notes & timeline items", "samsync"),
        // Deleting an event needs calendar:write, so there is no Admin level.
        new("calendar", "Calendar", "Calendar events", "samsync", SupportsWrite: true, SupportsDelete: false),
        new("calendar_manage", "Calendar Rules", "Create and change the calendar rules", "samsync", SupportsWrite: false, SupportsDelete: false, GrantScope: "calendar:manage"),
        new("releases", "Vendor Releases", "Vendor product versions synced from release notes pages", "samsync", SupportsWrite: true, SupportsDelete: false),
        new("reporting", "Custom Reports", "Power BI-style custom report definitions", "samsync", SupportsWrite: true, SupportsDelete: true),

        // Shared Platform resources
        new("pages", "Page Studio", "Built-in page overrides and custom HTML pages", "platform", SupportsWrite: true, SupportsDelete: true),
        new("automation", "Automation Engine", "Automation rules, job triggers, and run logs", "platform", SupportsWrite: true, SupportsDelete: false),
        new("notifications", "Notifications", "Dispatch in-app/platform notifications", "platform", SupportsWrite: true, SupportsDelete: false),
    ];

    private static readonly Dictionary<string, UnifiedApiResourceDescriptor> ResourceLookup =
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

            if (desc.GrantScope is not null)
            {
                scopes.Add(desc.GrantScope);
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
