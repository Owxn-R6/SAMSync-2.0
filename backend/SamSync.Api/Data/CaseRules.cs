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
}
