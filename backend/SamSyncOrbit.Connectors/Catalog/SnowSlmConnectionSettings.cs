using System.Text.Json;
using System.Text.RegularExpressions;

namespace SamSyncOrbit.Connectors.Catalog;

public static class SnowSlmDatasets
{
    public const string TechnicalHealth = "technical_health";
    public const string Customers = "customers";
    public const string HealthMetrics = "health_metrics";
}

/// <summary>
/// Per-connection settings for Snow License Manager (SLM 9 / SPE), stored in shared.platform_connections.metadata_json.
/// Missing or out-of-range values fall back to safe defaults matching Snow Atlas (70% within 7 days).
/// </summary>
public sealed partial record SnowSlmConnectionSettings(
    int TargetPct,
    int ReportingDays,
    bool ReadLicences,
    int MaxPages,
    int MaxCustomers,
    bool UseFormatQuery,
    string CustomersPath,
    string ComputersPath,
    string UsersPath,
    string ApplicationsPath,
    string LicensesPath)
{
    public const int DefaultTargetPct = 70;
    public const int DefaultReportingDays = 7;
    public const int DefaultMaxPages = 10;
    public const int DefaultMaxCustomers = 50;

    public const string DefaultCustomersPath = "/api/customers";
    public const string DefaultComputersPath = "/api/customers/{cid}/computers";
    public const string DefaultUsersPath = "/api/customers/{cid}/users";
    public const string DefaultApplicationsPath = "/api/customers/{cid}/applications";
    public const string DefaultLicensesPath = "/api/customers/{cid}/licenses";

    public static readonly int[] AllowedReportingDays = [7, 14, 30];

    public static SnowSlmConnectionSettings Read(string? metadataJson)
    {
        var target = DefaultTargetPct;
        var days = DefaultReportingDays;
        var readLicences = false;
        var maxPages = DefaultMaxPages;
        var maxCustomers = DefaultMaxCustomers;
        var useFormatQuery = true;
        var customersPath = DefaultCustomersPath;
        var computersPath = DefaultComputersPath;
        var usersPath = DefaultUsersPath;
        var applicationsPath = DefaultApplicationsPath;
        var licensesPath = DefaultLicensesPath;

        if (!string.IsNullOrWhiteSpace(metadataJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(metadataJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var root = doc.RootElement;
                    if (TryGetInt(root, "targetPct", out var tv) && tv is >= 1 and <= 100) target = tv;
                    if (TryGetInt(root, "reportingDays", out var dv) && Array.IndexOf(AllowedReportingDays, dv) >= 0) days = dv;
                    if (TryGetBool(root, "readLicences", out var rl)) readLicences = rl;
                    if (TryGetInt(root, "maxPages", out var mp) && mp is >= 1 and <= 50) maxPages = mp;
                    if (TryGetInt(root, "maxCustomers", out var mc) && mc is >= 1 and <= 200) maxCustomers = mc;
                    if (TryGetBool(root, "useFormatQuery", out var uf)) useFormatQuery = uf;

                    customersPath = ReadSafePath(root, "customersPath", DefaultCustomersPath, requireCidPlaceholder: false);
                    computersPath = ReadSafePath(root, "computersPath", DefaultComputersPath, requireCidPlaceholder: true);
                    usersPath = ReadSafePath(root, "usersPath", DefaultUsersPath, requireCidPlaceholder: true);
                    applicationsPath = ReadSafePath(root, "applicationsPath", DefaultApplicationsPath, requireCidPlaceholder: true);
                    licensesPath = ReadSafePath(root, "licensesPath", DefaultLicensesPath, requireCidPlaceholder: true);
                }
            }
            catch (JsonException)
            {
                // Fall back to safe defaults on malformed metadata JSON
            }
        }

        return new SnowSlmConnectionSettings(
            TargetPct: target,
            ReportingDays: days,
            ReadLicences: readLicences,
            MaxPages: maxPages,
            MaxCustomers: maxCustomers,
            UseFormatQuery: useFormatQuery,
            CustomersPath: customersPath,
            ComputersPath: computersPath,
            UsersPath: usersPath,
            ApplicationsPath: applicationsPath,
            LicensesPath: licensesPath);
    }

    public static bool IsValidCustomerId(string? cid)
        => !string.IsNullOrWhiteSpace(cid) && CustomerIdRegex().IsMatch(cid.Trim());

    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Trim();
        if (!p.StartsWith('/') || p.StartsWith("//", StringComparison.Ordinal)) return false;
        if (p.Contains("://", StringComparison.Ordinal) || p.Contains("..", StringComparison.Ordinal)) return false;
        if (p.Contains('\\') || p.Contains('?') || p.Contains('#')) return false;
        return true;
    }

    public static string FormatCustomerPath(string template, string customerId)
        => template.Replace("{cid}", Uri.EscapeDataString(customerId.Trim()), StringComparison.OrdinalIgnoreCase);

    private static string ReadSafePath(JsonElement root, string name, string fallback, bool requireCidPlaceholder)
    {
        if (TryGetString(root, name, out var raw) && IsSafeRelativePath(raw))
        {
            var trimmed = raw.Trim().TrimEnd('/');
            if (trimmed.Length == 0) return fallback;
            if (requireCidPlaceholder && !trimmed.Contains("{cid}", StringComparison.OrdinalIgnoreCase))
            {
                return fallback;
            }
            return trimmed;
        }
        return fallback;
    }

    private static bool TryGetInt(JsonElement root, string name, out int value)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Number &&
                prop.Value.TryGetInt32(out value))
            {
                return true;
            }
        }
        value = 0;
        return false;
    }

    private static bool TryGetBool(JsonElement root, string name, out bool value)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                value = prop.Value.GetBoolean();
                return true;
            }
        }
        value = false;
        return false;
    }

    private static bool TryGetString(JsonElement root, string name, out string value)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.String)
            {
                var s = prop.Value.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    value = s;
                    return true;
                }
            }
        }
        value = string.Empty;
        return false;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex CustomerIdRegex();
}
