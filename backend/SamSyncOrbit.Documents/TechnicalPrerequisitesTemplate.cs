using SamSyncOrbit.SharedData;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SamSyncOrbit.Documents;

public sealed record PrerequisiteOption(
    string Key,
    string Label,
    string Description,
    IReadOnlyList<string> Requirements);

public sealed record TechnicalPrerequisitesOptions(
    IReadOnlyList<PrerequisiteOption> Platforms,
    IReadOnlyList<PrerequisiteOption> Connectors,
    IReadOnlyList<PrerequisiteOption> LocalComponents);

public sealed record TechnicalPrerequisitesInput(
    string CustomerName,
    string ProjectName,
    string Reference,
    string? SowName = null,
    string? Platform = null,
    IReadOnlyList<string>? Connectors = null,
    IReadOnlyList<string>? LocalComponents = null,
    string? ConsultantName = null,
    DateOnly? PreparedOn = null,
    string? ThemePrimaryColor = null);

/// <summary>
/// Standalone HTML template for project and SOW companion technical prerequisites PDFs (#596).
/// Renders only general readiness guidance plus the selected platform, connectors, and local components.
/// </summary>
public static partial class TechnicalPrerequisitesTemplate
{
    public const int MaxOptionKeyLength = 100;
    public const int MaxSelectionsPerGroup = 50;

    private const string DefaultColour = "#6b3f6b";
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public static IReadOnlyList<PrerequisiteOption> Platforms { get; } =
    [
        new(
            "snow-atlas",
            "Snow Atlas",
            "Cloud SAM platform prerequisites and tenant administration access.",
            [
                "Active Snow Atlas tenant subscription with Cloud Admin or Global Admin access for initial setup.",
                "Identity provider administrator available if configuring SAML or OpenID Connect single sign-on.",
                "Outbound HTTPS (TCP 443) permitted from any customer gateways or agents to the Snow Atlas region endpoints."
            ]),
        new(
            "snow-license-manager",
            "Snow License Manager",
            "On-premises or hosted SLM core application and management console prerequisites.",
            [
                "Administrative access to the SLM Web UI, SMACC, and Snow Inventory Admin Console.",
                "Supported database server with sysadmin or db_owner rights available during install or upgrade windows.",
                "Valid vendor licence keys and active support portal credentials ready prior to delivery."
            ]),
        new(
            "flexera",
            "Flexera One",
            "Flexera One / FlexNet Manager platform administration and beacon connectivity.",
            [
                "Flexera One organisation administrator role (or FlexNet Manager Suite administrator access).",
                "Outbound HTTPS (TCP 443) allowed from collection hosts to Flexera Cloud endpoints.",
                "Service account approved to run scheduled inventory imports and compliance reconciliation."
            ]),
        new(
            "spe",
            "SPE",
            "Snow Partner Edition multi-tenant administration and customer tenant scoping.",
            [
                "Partner Edition portal administrator access with customer tenant provisioning confirmed.",
                "Customer technical contact assigned for tenant onboarding and data validation."
            ]),
        new(
            "xensam",
            "Xensam",
            "Xensam Cloud administration and discovery integration access.",
            [
                "Xensam Cloud administrator account provisioned for initial platform configuration.",
                "Outbound HTTPS (TCP 443) permitted from collection endpoints to Xensam Cloud."
            ])
    ];

    public static IReadOnlyList<PrerequisiteOption> Connectors { get; } =
    [
        new(
            "microsoft-365",
            "Microsoft 365",
            "Microsoft 365 subscription, user, and usage telemetry collection.",
            [
                "Microsoft 365 Global Administrator or Application Administrator available to consent to Microsoft Graph read permissions.",
                "Dedicated app registration with least-privilege read scopes for licence and usage reporting."
            ]),
        new(
            "entra-id",
            "Entra ID",
            "Directory user, group, and application sign-in metadata discovery.",
            [
                "Entra ID administrator able to create an App Registration and grant read-only Directory/User/Group permissions.",
                "Tenant ID, Client ID, and client secret or certificate exchanged via an approved secure channel."
            ]),
        new(
            "active-directory",
            "Active Directory",
            "Domain computer, user, and organisational unit discovery.",
            [
                "Dedicated read-only domain user account (Domain Admin privileges are not required).",
                "LDAP or LDAPS (TCP 389/636) reachability from the collector host to target Domain Controllers."
            ]),
        new(
            "azure",
            "Microsoft Azure",
            "Cloud subscription, virtual machine, and resource inventory discovery.",
            [
                "Service Principal granted the Reader role at the target Management Group or Subscription scope.",
                "Outbound HTTPS (TCP 443) access to management.azure.com and login.microsoftonline.com."
            ]),
        new(
            "intune",
            "Microsoft Intune",
            "Managed endpoint hardware and software inventory synchronisation.",
            [
                "Administrator permissions to consent to read-only Intune device management Graph scopes.",
                "Devices actively checking into Microsoft Intune prior to the initial connector test."
            ]),
        new(
            "vsphere-hyperv",
            "VMware vSphere / Hyper-V",
            "Virtualisation host-to-guest mapping for datacentre licensing.",
            [
                "Read-only service account on vCenter Server or Hyper-V management hosts with host and VM read permissions.",
                "HTTPS (TCP 443) or WinRM network reachability from the collector to the hypervisor management endpoint."
            ]),
        new(
            "adobe-cc",
            "Adobe Creative Cloud",
            "Adobe Admin Console user allocation and product profile sync.",
            [
                "Adobe System Administrator access to create an OAuth Server-to-Server integration in Adobe Developer Console.",
                "Organisation ID, Client ID, and Client Secret provisioned securely before the session."
            ]),
        new(
            "servicenow",
            "ServiceNow",
            "CMDB / ITSM asset synchronisation and mapping validation.",
            [
                "Dedicated ServiceNow integration account with scoped table permissions for target asset and CI tables.",
                "Non-production ServiceNow instance available for initial mapping verification before production scheduling."
            ])
    ];

    public static IReadOnlyList<PrerequisiteOption> LocalComponents { get; } =
    [
        new(
            "inventory-gateway",
            "Inventory Gateway / SIM Server",
            "On-premises Windows server hosting integration connectors and gateway services.",
            [
                "Supported Windows Server (virtual or physical) sized to vendor guidance with local administrator rights for installation.",
                "Outbound HTTPS (TCP 443) to vendor cloud endpoints plus internal access to configured data sources.",
                "Customer-managed OS patching, backups, and antivirus exclusions for temporary spool directories."
            ]),
        new(
            "flexera-beacon",
            "Flexera Inventory Beacon",
            "On-premises beacon host aggregating local discovery and agent uploads.",
            [
                "Dedicated Windows Server with TLS 1.2+ enabled and local administrator permissions for setup.",
                "Outbound HTTPS (TCP 443) to the parent beacon or cloud endpoint, plus network reachability to target subnets."
            ]),
        new(
            "inventory-agents",
            "Endpoint Inventory Agents",
            "Client inventory agents deployed across workstations and servers.",
            [
                "Software distribution tooling (such as Intune, MECM, Jamf, or Ansible) ready for pilot and phased deployment.",
                "Representative pilot devices across in-scope operating systems and local execution approval.",
                "Outbound HTTPS (TCP 443) from endpoints to the receiving inventory server or cloud gateway."
            ]),
        new(
            "sql-server",
            "Local SQL Server Database",
            "Dedicated or shared database instance backing on-premises inventory components.",
            [
                "Supported Microsoft SQL Server edition with adequate disk IOPS, tempdb sizing, and scheduled backups.",
                "Service account and db_owner permissions available for schema deployment and upgrades."
            ]),
        new(
            "network-scanner",
            "On-Premises Network Scanner",
            "Zero-footprint or credentialled discovery of servers and network devices.",
            [
                "Collector host with ICMP, WMI, SSH, or SNMP reachability to target server and network ranges.",
                "Read-only discovery credentials (SNMPv3, SSH key, or WMI read-only account) approved by Security."
            ])
    ];

    private static readonly IReadOnlyDictionary<string, string> PlatformAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["slm"] = "snow-license-manager",
            ["flexera one / atlas"] = "flexera",
            ["flexera one"] = "flexera"
        };

    public static TechnicalPrerequisitesOptions GetOptions() => new(Platforms, Connectors, LocalComponents);

    public static bool TryResolvePlatform(string? value, out PrerequisiteOption? resolved, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            resolved = null;
            return true;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > MaxOptionKeyLength)
        {
            resolved = null;
            error = $"Platform option must be {MaxOptionKeyLength} characters or fewer.";
            return false;
        }

        var lookup = PlatformAliases.TryGetValue(trimmed, out var alias) ? alias : trimmed;
        resolved = Platforms.FirstOrDefault(p =>
            p.Key.Equals(lookup, StringComparison.OrdinalIgnoreCase) ||
            p.Label.Equals(lookup, StringComparison.OrdinalIgnoreCase));

        if (resolved is null)
        {
            error = $"Unsupported platform option '{trimmed}'.";
            return false;
        }

        return true;
    }

    public static bool TryResolveConnectors(
        IEnumerable<string>? keys,
        out IReadOnlyList<PrerequisiteOption> selected,
        out string? error)
        => TryResolveGroup(keys, Connectors, "connector", out selected, out error);

    public static bool TryResolveLocalComponents(
        IEnumerable<string>? keys,
        out IReadOnlyList<PrerequisiteOption> selected,
        out string? error)
        => TryResolveGroup(keys, LocalComponents, "local component", out selected, out error);

    private static bool TryResolveGroup(
        IEnumerable<string>? keys,
        IReadOnlyList<PrerequisiteOption> catalog,
        string groupName,
        out IReadOnlyList<PrerequisiteOption> selected,
        out string? error)
    {
        error = null;
        if (keys is null)
        {
            selected = [];
            return true;
        }

        var list = keys.ToList();
        if (list.Count > MaxSelectionsPerGroup)
        {
            selected = [];
            error = $"Too many {groupName} options supplied (maximum {MaxSelectionsPerGroup}).";
            return false;
        }

        var resolvedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<PrerequisiteOption>();

        foreach (var raw in list)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                selected = [];
                error = $"Blank {groupName} option is not allowed.";
                return false;
            }

            var trimmed = raw.Trim();
            if (trimmed.Length > MaxOptionKeyLength)
            {
                selected = [];
                error = $"Each {groupName} option must be {MaxOptionKeyLength} characters or fewer.";
                return false;
            }

            var match = catalog.FirstOrDefault(o =>
                o.Key.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
                o.Label.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                selected = [];
                error = $"Unsupported {groupName} option '{trimmed}'.";
                return false;
            }

            if (resolvedKeys.Add(match.Key))
            {
                ordered.Add(match);
            }
        }

        selected = ordered;
        return true;
    }

    public static string RenderHtml(TechnicalPrerequisitesInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!TryResolvePlatform(input.Platform, out var platform, out var platformError))
        {
            throw new ArgumentException(platformError, nameof(input));
        }

        if (!TryResolveConnectors(input.Connectors, out var connectors, out var connectorError))
        {
            throw new ArgumentException(connectorError, nameof(input));
        }

        if (!TryResolveLocalComponents(input.LocalComponents, out var localComponents, out var localError))
        {
            throw new ArgumentException(localError, nameof(input));
        }

        var colour = input.ThemePrimaryColor is not null && HexColour().IsMatch(input.ThemePrimaryColor)
            ? input.ThemePrimaryColor
            : DefaultColour;

        var customer = string.IsNullOrWhiteSpace(input.CustomerName) ? "Customer" : input.CustomerName.Trim();
        var project = string.IsNullOrWhiteSpace(input.ProjectName) ? "Consultancy Project" : input.ProjectName.Trim();
        var reference = string.IsNullOrWhiteSpace(input.Reference) ? "N/A" : input.Reference.Trim();
        var prepared = (input.PreparedOn ?? LondonClock.Today()).ToString("d MMMM yyyy", Uk);

        var sb = new StringBuilder("<!DOCTYPE html><html lang=\"en-GB\"><head><meta charset=\"utf-8\">")
            .Append("<title>Technical Prerequisites — ").Append(E(project)).Append("</title><style>")
            .Append("@page{size:A4;margin:14mm}")
            .Append("body{margin:0;color:#1f2937;font:13px/1.5 'Segoe UI',Arial,sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact}")
            .Append("header{padding:20px 24px;border-radius:10px;color:#fff;background:").Append(colour).Append('}')
            .Append("header .eyebrow{font-size:11px;text-transform:uppercase;letter-spacing:.08em;opacity:.9}")
            .Append("header h1{margin:4px 0 4px;font-size:24px;line-height:1.2}")
            .Append("header p{margin:0;opacity:.92;font-size:13px}")
            .Append("section{margin-top:20px;break-inside:avoid-page}")
            .Append("h2{margin:0 0 8px;font-size:16px;color:").Append(colour).Append(";border-bottom:1px solid #e5e7eb;padding-bottom:4px}")
            .Append("table{width:100%;border-collapse:collapse;margin-top:6px}")
            .Append("th,td{padding:6px 8px;border-top:1px solid #e5e7eb;text-align:left;vertical-align:top}")
            .Append("th{width:28%;color:#4b5563;font-weight:600;background:#f9fafb}")
            .Append(".item{border:1px solid #e5e7eb;border-radius:8px;padding:10px 14px;margin-top:10px;break-inside:avoid-page}")
            .Append(".item-title{font-weight:600;font-size:14px;color:#111827}")
            .Append(".item-desc{color:#4b5563;font-size:12px;margin:2px 0 6px}")
            .Append("ul{margin:6px 0 0;padding-left:18px}")
            .Append("li{margin:4px 0}")
            .Append("footer{margin-top:26px;padding-top:10px;border-top:1px solid #e5e7eb;color:#6b7280;font-size:11px}")
            .Append("</style></head><body>");

        sb.Append("<header>")
            .Append("<div class=\"eyebrow\">Sync &bull; Technical Prerequisites</div>")
            .Append("<h1>").Append(E(project)).Append("</h1>")
            .Append("<p>").Append(E(customer)).Append(" &bull; Ref: ").Append(E(reference)).Append("</p>")
            .Append("</header>");

        sb.Append("<section><h2>Project &amp; SOW Reference</h2><table><tbody>")
            .Append("<tr><th>Customer</th><td>").Append(E(customer)).Append("</td></tr>")
            .Append("<tr><th>Project</th><td>").Append(E(project)).Append("</td></tr>")
            .Append("<tr><th>Reference</th><td>").Append(E(reference)).Append("</td></tr>");
        if (!string.IsNullOrWhiteSpace(input.SowName))
            sb.Append("<tr><th>SOW</th><td>").Append(E(input.SowName.Trim())).Append("</td></tr>");
        if (platform is not null)
            sb.Append("<tr><th>Platform</th><td>").Append(E(platform.Label)).Append("</td></tr>");
        if (!string.IsNullOrWhiteSpace(input.ConsultantName))
            sb.Append("<tr><th>Consultant</th><td>").Append(E(input.ConsultantName.Trim())).Append("</td></tr>");
        sb.Append("<tr><th>Prepared</th><td>").Append(E(prepared)).Append("</td></tr>")
            .Append("</tbody></table></section>");

        sb.Append("<section><h2>General Access &amp; Readiness</h2><ul>")
            .Append("<li>Assign a named customer project contact and technical administrators for kick-off and validation.</li>")
            .Append("<li>Provision dedicated service accounts using read-only or least-privilege permissions wherever supported.</li>")
            .Append("<li>Complete internal change approvals and required outbound firewall rules ahead of scheduled sessions.</li>")
            .Append("<li>Exchange credentials and API secrets exclusively through an agreed secure channel (never plain-text email).</li>")
            .Append("</ul></section>");

        if (platform is not null)
        {
            AppendOptionGroup(sb, $"Platform Prerequisites — {platform.Label}", [platform]);
        }

        if (connectors.Count > 0)
        {
            AppendOptionGroup(sb, "Connector Prerequisites", connectors);
        }

        if (localComponents.Count > 0)
        {
            AppendOptionGroup(sb, "Local Servers & Applications", localComponents);
        }

        sb.Append("<footer>Prepared in Sync. Only prerequisites applicable to the selected project scope are included.</footer>")
            .Append("</body></html>");

        return sb.ToString();
    }

    private static void AppendOptionGroup(StringBuilder sb, string heading, IReadOnlyList<PrerequisiteOption> options)
    {
        sb.Append("<section><h2>").Append(E(heading)).Append("</h2>");
        foreach (var option in options)
        {
            sb.Append("<div class=\"item\">")
                .Append("<div class=\"item-title\">").Append(E(option.Label)).Append("</div>")
                .Append("<div class=\"item-desc\">").Append(E(option.Description)).Append("</div>")
                .Append("<ul>");
            foreach (var req in option.Requirements)
            {
                sb.Append("<li>").Append(E(req)).Append("</li>");
            }
            sb.Append("</ul></div>");
        }
        sb.Append("</section>");
    }

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    [GeneratedRegex("^#[0-9a-fA-F]{3,8}$")]
    private static partial Regex HexColour();
}
