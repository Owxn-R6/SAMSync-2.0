using System.Text.Json;
using System.Text.RegularExpressions;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData.Messaging;

/// <summary>
/// A case as ServiceNow's sn_customerservice_case fields. Nothing here is sent: the result is stored for review (issue #21).
/// Every key is always present, "" when SAMSync has no value, so two readings of a case can be compared.
/// </summary>
public static class ServiceNowCaseFields
{
    public static Dictionary<string, string> From(SharedCase c, string? accountSysId, string? contactSysId, string? assignee) => new()
    {
        ["short_description"] = c.ShortDescription ?? "",
        ["description"] = c.Description ?? c.ShortDescription ?? "",
        ["account"] = accountSysId ?? "",
        ["contact"] = contactSysId ?? "",
        ["category"] = c.Category ?? "",
        ["subcategory"] = c.Subcategory ?? "",
        ["priority"] = Priority(c.Priority),
        ["state"] = State(c.State),
        ["assignment_group"] = c.AssignmentGroup ?? "",
        ["assigned_to"] = assignee ?? "",
        ["u_customer_ref"] = c.CustomerReference ?? "",
        ["close_notes"] = c.CloseNotes ?? "",
    };

    // KEEP IN STEP: the same pattern is in db/070, for ORBIT's and the health check advice's requests
    private static readonly Regex GroupCondition = new(@"(?:^|\^)(?:OR|NQ)?assignment_group(?:\.name)?(?:=|IN)(?!javascript:)([^\^]+)");

    /// <summary>
    /// The assignment groups (sys_ids or names) the ServiceNow cases dataset is filtered to, in the order its query names them.
    /// The first is the one a new case is given. Empty when the filter names none.
    /// </summary>
    public static IReadOnlyList<string> ConfiguredGroups(string? filterConfigJson)
    {
        if (string.IsNullOrWhiteSpace(filterConfigJson)) return [];
        using var doc = JsonDocument.Parse(filterConfigJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("query", out var q)
            || q.ValueKind != JsonValueKind.String) return [];
        return GroupCondition.Matches(q.GetString()!)
            .SelectMany(m => m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct()
            .ToList();
    }

    // The reverse of the sync's mapping (ConnectorUpsertPipeline): "P2" is ServiceNow's 2
    private static string Priority(string? p) => p is ['P' or 'p', var digit, ..] && char.IsDigit(digit) ? digit.ToString() : p ?? "";

    // ServiceNow's state labels. Only "Awaiting Customer" is named differently there
    private static string State(string state) => state == "Awaiting Customer" ? "Awaiting Info" : state;
}
