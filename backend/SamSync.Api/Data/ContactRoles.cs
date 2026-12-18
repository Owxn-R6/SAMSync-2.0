namespace SamSync.Api.Data;

/// <summary>
/// Each account's Main and Backup contact (Rob, 18 Dec 2026). Shown on SAMSync's account page and on ORBIT's customer page.
/// Main: the contact ServiceNow has as the account's primary contact; when ServiceNow has none (or SAMSync doesn't have that contact),
/// the one ticked as lead contact in SAMSync. Backup: of the others, the one changed most recently (ServiceNow's time when the sync has it,
/// otherwise when SAMSync last saved them), so there's someone else to try when the main contact can't be reached. Never picked by hand.
/// With no Main there's no Backup either.
/// KEEP IN STEP with the contacts part of Build in orbit/src/Orbit.Web/SamSyncCustomers.cs.
/// </summary>
public static class ContactRoles
{
    public const string Main = "Main";
    public const string Backup = "Backup";

    /// <summary>One contact on an account, as much as the rule needs.</summary>
    public sealed record Person(string Id, string Name, bool IsLead, string? ServiceNowId, DateTimeOffset? ChangedAt);

    /// <summary>The Main and Backup contact's ids for one account's contacts (null when there's none).</summary>
    public static (string? Main, string? Backup) Pick(IReadOnlyList<Person> people, string? serviceNowPrimaryId)
    {
        var main = string.IsNullOrWhiteSpace(serviceNowPrimaryId)
            ? null
            : people.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.ServiceNowId) && string.Equals(p.ServiceNowId, serviceNowPrimaryId, StringComparison.Ordinal));
        main ??= people.FirstOrDefault(p => p.IsLead);
        if (main is null) return (null, null);

        var backup = people
            .Where(p => p.Id != main.Id)
            .OrderByDescending(p => p.ChangedAt ?? DateTimeOffset.MinValue)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return (main.Id, backup?.Id);
    }

    /// <summary>ServiceNow's primary contact (a contact's sys_id) from a staged ServiceNow account record. With sysparm_display_value=all
    /// a reference arrives as {"value": sys_id, "display_value": name}; otherwise it's the sys_id itself.</summary>
    public static string? PrimaryFromPayload(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(payloadJson);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("primary_contact", out var p)) return null;
            var v = p.ValueKind switch
            {
                System.Text.Json.JsonValueKind.String => p.GetString(),
                System.Text.Json.JsonValueKind.Object when p.TryGetProperty("value", out var inner) && inner.ValueKind == System.Text.Json.JsonValueKind.String => inner.GetString(),
                _ => null
            };
            return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
