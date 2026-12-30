namespace SamSync.Api.Models;

/// <summary>A product that can be added to an account. Set and vendor come from here, not from the browser.</summary>
public sealed record CatalogProduct(string ProductName, string ProductSet, string ProductVendor);

/// <summary>
/// The products offered in the account screen's Product Name dropdown (list supplied 2026-12-15).
/// Product names must be unique (shared.products.uq_products_product_name), so a product that is sold as
/// both an Atlas Connector and a SIM Connector carries its set in brackets.
/// To add a product, add a line here; the frontend reads this list from GET /api/account-products/catalog.
/// </summary>
public static class ProductCatalog
{
    /// <summary>The managed service (db/163): a customer with an active one has Is Managed Service ticked. KEEP IN STEP with frontend/src/data/productPlatforms.ts.</summary>
    public const string SamIntelligence = "SAM Intelligence";

    public static readonly IReadOnlyList<CatalogProduct> Products =
    [
        new(SamIntelligence, "Snow", "Softcat"),
        new("Snow for Engineering", "All Snow", "Open IT"),
        new("Risk Monitor", "All Snow", "Flexera"),
        new("Snow License Manager", "Platform", "Flexera"),
        new("Snow Inventory", "Platform", "Flexera"),
        new("Snow Service Provider Edition (SPE)", "SPE", "Flexera"),
        new("Flexera One", "Flexera One", "Flexera"),
        new("SaaS Module", "Atlas", "Flexera"),
        new("IT Visibility", "Atlas", "Flexera"),
        new("Snow Atlas SAM", "Atlas", "Flexera"),
        new("Container Module", "Atlas", "Flexera"),
        new("Adobe Creative Cloud (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("Aha!", "Atlas Connector", "Flexera"),
        new("Atlassian Confluence", "Atlas Connector", "Flexera"),
        new("Atlassian Jira", "Atlas Connector", "Flexera"),
        new("Atlassian Trello (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("Box (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("Cisco Webex", "Atlas Connector", "Flexera"),
        new("Concur", "Atlas Connector", "Flexera"),
        new("Coupa", "Atlas Connector", "Flexera"),
        new("Docusign", "Atlas Connector", "Flexera"),
        new("Dropbox (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("Google Workspace (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("Lucidchart", "Atlas Connector", "Flexera"),
        new("Microsoft 365", "Atlas Connector", "Flexera"),
        new("Microsoft Entra ID", "Atlas Connector", "Flexera"),
        new("monday.com (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("Okta (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("Salesforce Sales Cloud (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("SAP SuccessFactors", "Atlas Connector", "Flexera"),
        new("ServiceNow", "Atlas Connector", "Flexera"),
        new("Slack", "Atlas Connector", "Flexera"),
        new("Tableau", "Atlas Connector", "Flexera"),
        new("Zendesk (Atlas Connector)", "Atlas Connector", "Flexera"),
        new("Zoho", "Atlas Connector", "Flexera"),
        new("Zoom", "Atlas Connector", "Flexera"),
        new("Microsoft Defender", "Atlas Connector", "Flexera"),
        new("Custom Connector", "Atlas Connector", "Flexera"),
        new("ITSM Enhancer", "Connector", "Flexera"),
        new("Aternity (Digital Employee Experience)", "DEX", "Riverbed"),
        new("Amazon AWS Discovery", "SIM Connector", "Flexera"),
        new("Microsoft Azure Discovery", "SIM Connector", "Flexera"),
        new("Discovery data from file", "SIM Connector", "Flexera"),
        new("Google Cloud Discovery", "SIM Connector", "Flexera"),
        new("Microsoft Azure AD (Entra ID) Discovery", "SIM Connector", "Flexera"),
        new("Microsoft AD Discovery", "SIM Connector", "Flexera"),
        new("Adobe Creative Cloud (SIM Connector)", "SIM Connector", "Flexera"),
        new("Microsoft 365 SaaS", "SIM Connector", "Flexera"),
        new("Aha! for Product", "SIM Connector", "Flexera"),
        new("Asana", "SIM Connector", "Flexera"),
        new("Box (SIM Connector)", "SIM Connector", "Flexera"),
        new("Dropbox (SIM Connector)", "SIM Connector", "Flexera"),
        new("Freshworks Freshdesk", "SIM Connector", "Flexera"),
        new("Freshworks Freshsales", "SIM Connector", "Flexera"),
        new("Freshworks Freshservice", "SIM Connector", "Flexera"),
        new("GitHub Enterprise", "SIM Connector", "Flexera"),
        new("GitLab Enterprise", "SIM Connector", "Flexera"),
        new("LogMeIn GoToMeeting", "SIM Connector", "Flexera"),
        new("LogMeIn GoToWebinar", "SIM Connector", "Flexera"),
        new("Google Workspace (SIM Connector)", "SIM Connector", "Flexera"),
        new("HubSpot", "SIM Connector", "Flexera"),
        new("Kayako", "SIM Connector", "Flexera"),
        new("monday.com (SIM Connector)", "SIM Connector", "Flexera"),
        new("Okta (SIM Connector)", "SIM Connector", "Flexera"),
        new("Pipedrive", "SIM Connector", "Flexera"),
        new("Salesforce Sales Cloud (SIM Connector)", "SIM Connector", "Flexera"),
        new("Tableau Online", "SIM Connector", "Flexera"),
        new("Taskworld", "SIM Connector", "Flexera"),
        new("TeamSupport", "SIM Connector", "Flexera"),
        new("Atlassian Trello (SIM Connector)", "SIM Connector", "Flexera"),
        new("Cisco Webex Workplace", "SIM Connector", "Flexera"),
        new("Wrike", "SIM Connector", "Flexera"),
        new("Zendesk (SIM Connector)", "SIM Connector", "Flexera"),
        new("Zoho CRM", "SIM Connector", "Flexera"),
        new("Zoom SaaS", "SIM Connector", "Flexera"),
        new("Generic SaaS connector", "SIM Connector", "Flexera"),
        new("Amando Software Miss Marple", "SIM Connector", "Flexera"),
        new("BMC Discovery", "SIM Connector", "Flexera"),
        new("Citrix Hypervisor", "SIM Connector", "Flexera"),
        new("Dell KACE 1000", "SIM Connector", "Flexera"),
        new("FrontRange Discovery", "SIM Connector", "Flexera"),
        new("FrontRange HEAT Discovery", "SIM Connector", "Flexera"),
        new("HCL BigFix Inventory", "SIM Connector", "Flexera"),
        new("HP Server Automation", "SIM Connector", "Flexera"),
        new("HP Universal Discovery", "SIM Connector", "Flexera"),
        new("IBM License Metric Tool", "SIM Connector", "Flexera"),
        new("IBM PowerVM", "SIM Connector", "Flexera"),
        new("CloudSphere iQSonar", "SIM Connector", "Flexera"),
        new("Ivanti Endpoint Manager", "SIM Connector", "Flexera"),
        new("Microsoft Hyper-V", "SIM Connector", "Flexera"),
        new("Microsoft Intune", "SIM Connector", "Flexera"),
        new("Microsoft SCCM", "SIM Connector", "Flexera"),
        new("MobileIron", "SIM Connector", "Flexera"),
        new("Nutanix Acropolis", "SIM Connector", "Flexera"),
        new("Oracle VM", "SIM Connector", "Flexera"),
        new("Red Hat Enterprise Virtualization", "SIM Connector", "Flexera"),
        new("Red Hat OpenShift", "SIM Connector", "Flexera"),
        new("ServiceNow Discovery", "SIM Connector", "Flexera"),
        new("Snow Device Manager", "SIM Connector", "Flexera"),
        new("Snow XML", "SIM Connector", "Flexera"),
        new("Symantec Altiris", "SIM Connector", "Flexera"),
        new("Tanium", "SIM Connector", "Flexera"),
        new("VMware vSphere", "SIM Connector", "Flexera"),
        new("VMware Workspace ONE", "SIM Connector", "Flexera"),
        new("Inventory File", "SIM Connector", "Flexera"),
    ];

    private static readonly Dictionary<string, CatalogProduct> ByName =
        Products.ToDictionary(p => p.ProductName, StringComparer.Ordinal);

    public static CatalogProduct? Find(string? productName) =>
        productName is not null && ByName.TryGetValue(productName.Trim(), out var product) ? product : null;
}
