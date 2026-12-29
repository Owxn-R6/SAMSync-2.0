namespace SamSyncOrbit.SharedData;

/// <summary>Owner rule: Sync never sends anything to ServiceNow. Every place that sends to a typed address asks here.</summary>
public static class ServiceNowHosts
{
    public const string Refused = "Refused: Sync never sends to ServiceNow";

    /// <summary>True for a ServiceNow host, URL or email address.</summary>
    public static bool IsServiceNow(string? hostUrlOrEmail)
    {
        var value = hostUrlOrEmail?.Trim() ?? string.Empty;
        var host = Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host) ? uri.Host
            : value[(value.LastIndexOf('@') + 1)..];
        host = host.TrimEnd('.').ToLowerInvariant();
        return host.EndsWith("service-now.com", StringComparison.Ordinal) ||
               host.EndsWith("servicenow.com", StringComparison.Ordinal) ||
               host.EndsWith("servicenowservices.com", StringComparison.Ordinal);
    }
}
