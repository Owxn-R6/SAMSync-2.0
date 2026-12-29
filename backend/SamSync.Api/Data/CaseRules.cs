using SamSync.Api.Models;

namespace SamSync.Api.Data;

/// <summary>
/// "Is Vendor Case" rules, shared by the Postgres and in-memory repositories.
/// A vendor case (e.g. Flexera) is never a ServiceNow case: it has no ServiceNow ID and is never written to ServiceNow.
/// ServiceNow details are only ever filled in by the ServiceNow sync, so a request can't set them, and where a case
/// came from a sync (or is already linked to ServiceNow) the tick can't be changed by hand.
/// KEEP IN STEP with vendorLocked in frontend/src/pages/CaseDetailPage.tsx.
/// </summary>
public static class CaseRules
{
    public const string Internal = "Internal";

    public static bool VendorTickLocked(string? caseSource, string? serviceNowId) =>
        string.Equals(caseSource, "ServiceNow", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(caseSource, "Flexera", StringComparison.OrdinalIgnoreCase) ||
        !string.IsNullOrWhiteSpace(serviceNowId);

    /// <summary>
    /// Issue #693: why a save may not go through, when it changes a field the next sync would write over: ServiceNow owns
    /// state and assignee, Flexera owns state only. Null when it can. KEEP IN STEP with frontend/src/data/caseSync.ts.
    /// </summary>
    public static string? SyncOwnedChange(SupportCase existing, SupportCase updated)
    {
        var serviceNow = string.Equals(existing.CaseSource, "ServiceNow", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrWhiteSpace(existing.ServiceNowId);
        var owner = serviceNow ? "in ServiceNow" : string.Equals(existing.CaseSource, "Flexera", StringComparison.OrdinalIgnoreCase) ? "by Flexera" : null;
        if (owner is null) return null;
        // Issue #703: a value the user didn't change may be older than the sync's: keep the stored one
        if (updated.Loaded is { } loaded)
        {
            if (updated.State == loaded.State && updated.IsActive == loaded.IsActive)
                (updated.State, updated.IsActive) = (existing.State!, existing.IsActive);
            if (serviceNow && updated.AssignedUserId == loaded.AssignedUserId)
                updated.AssignedUserId = existing.AssignedUserId;
        }
        // A blank state means unchanged. IsActive follows the state, so it can't be used to close or reopen either.
        if ((!string.IsNullOrWhiteSpace(updated.State) && updated.State.Trim() != existing.State?.Trim()) || updated.IsActive != existing.IsActive)
            return $"State is managed {owner} and can't be changed here.";
        if (serviceNow && !string.Equals(updated.AssignedUserId ?? "", existing.AssignedUserId ?? "", StringComparison.OrdinalIgnoreCase))
            return "Assigned user is managed in ServiceNow and can't be changed here.";
        return null;
    }
}
