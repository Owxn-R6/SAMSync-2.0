namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #141: the fixed list of support case categories. The AI summary picks exactly one pair, so the same kind of
/// case always gets the same label for reports, trends and QBRs. Users may correct it from the same list.
/// Framed for the support team: functionality issues and helping users use the tool, not compliance judgements.
/// </summary>
public static class CaseCategories
{
    public const string Separator = " > ";
    public const string SetByAi = "AI";
    public const string SetByUser = "User";

    public static readonly IReadOnlyList<(string Category, string[] Subcategories)> All =
    [
        ("Agents & inventory", ["Agent not reporting or scanning", "Agent install or deployment", "Agent upgrade or new version request", "Low or incorrect inventory numbers", "Linux, Mac or Unix agents"]),
        ("Connectors & integrations", ["SaaS connector", "Virtualisation connector", "Cloud connector", "Integration Manager, Intune, AD or API"]),
        ("Software recognition", ["Add application locally", "SRS or cloud app recognition request", "Missing or incorrect recognition", "Categorisation or deny list"]),
        ("Licence management features", ["Licence or agreement data not showing correctly", "Metrics or licence calculations not working as expected", "Help setting up agreements, entitlements or metrics", "Platform licence keys or capacity"]),
        ("User access", ["New user or account", "Remove user or leaver", "Password reset or login problem", "SSO or certificate", "Role or permission change"]),
        ("Platform health", ["Portal down or not loading", "Data update job failed or overran", "Server monitoring alert", "Service stopped", "Platform upgrade or migration"]),
        ("Reporting & data", ["Scheduled or exported reports", "Report request", "Data quality (duplicates, archiving, quarantine)", "Configuration change"]),
        ("Product guidance", ["How-to or product question", "Health check follow-up", "Decommissioning"]),
        ("Other", ["Out of scope (quotes, purchases, compliance positions)", "Uncategorised"]),
    ];

    /// <summary>Every "Category > Subcategory" pair: the only values the AI may return.</summary>
    public static IEnumerable<string> Pairs => All.SelectMany(c => c.Subcategories.Select(s => c.Category + Separator + s));

    /// <summary>A pair from the list, or both blank (no category).</summary>
    public static bool IsValid(string? category, string? subcategory)
        => (string.IsNullOrWhiteSpace(category) && string.IsNullOrWhiteSpace(subcategory))
           || All.Any(c => c.Category == category && c.Subcategories.Contains(subcategory));
}
