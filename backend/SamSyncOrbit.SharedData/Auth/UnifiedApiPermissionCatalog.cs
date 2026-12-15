using System.Text.Json;

namespace SamSyncOrbit.SharedData.Auth;

public sealed record UnifiedApiResourceDescriptor(
    string Key,
    string Label,
    string Description,
    string App,
    bool SupportsWrite = true,
    bool SupportsDelete = true);

/// <summary>
/// Unified API client resource and scope catalog covering SAMSync, ORBIT, and Platform services.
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
        new("renewals", "Renewals", "Contract renewals & license schedules", "samsync"),
        new("consultancy", "Consultancy", "Consultancy projects, PO/SOW refs, and delivery status", "samsync"),
        new("tasks", "Consultancy Tasks", "Project tasks and effort tracking", "samsync"),
        new("documents", "Documents", "Healthcheck and Buildsheet records", "samsync"),
        new("servers", "Servers", "Master server specs, RAG status and telemetry", "samsync", SupportsWrite: true, SupportsDelete: false),
        new("cases", "Support Cases", "Support cases and assignment state", "samsync"),
        new("mappings", "ServiceNow Mappings", "ServiceNow account crosswalk mappings", "samsync"),
        new("bugs", "Bugs & Features", "Bug reports and feature requests", "samsync"),
        new("notes", "Timeline Notes", "Entity activity notes & timeline items", "samsync"),

        // ORBIT domain resources
        new("orbit_state", "ORBIT Overview State", "Live ORBIT dashboard state, analysts, and account summaries", "orbit", SupportsWrite: false, SupportsDelete: false),
        new("orbit_checks", "ORBIT Platform Checks", "Snow Atlas, SLM, and Aternity platform checks & triggers", "orbit", SupportsWrite: true, SupportsDelete: false),
        new("orbit_signals", "ORBIT Tech Health Signals", "Technical health signals, stale devices, and diagnostics", "orbit", SupportsWrite: true, SupportsDelete: false),
        new("orbit_engagement", "ORBIT Engagement & Plans", "Engagement snapshots, plans, outcomes, and QBR packs", "orbit", SupportsWrite: true, SupportsDelete: false),
        new("orbit_campaigns", "ORBIT Campaigns", "Campaign definitions and customer enrollments", "orbit", SupportsWrite: true, SupportsDelete: true),
        new("orbit_settings", "ORBIT Settings & Mutes", "ORBIT global config, account mutes, and lapsed archive", "orbit", SupportsWrite: true, SupportsDelete: false),
        new("orbit_exports", "ORBIT Exports & Reports", "Atlas user ZIPs, QBR emails, and PDF reports", "orbit", SupportsWrite: true, SupportsDelete: false),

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
