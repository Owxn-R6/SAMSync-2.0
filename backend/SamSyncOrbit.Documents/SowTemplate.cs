namespace SamSyncOrbit.Documents;

/// <summary>
/// The generic Statement of Work (issue #202). Wording is generic: no customer text, and no money anywhere,
/// effort is stated in days only. Numbered sections get their numbers at render time, so library text
/// never types a section number.
/// </summary>
internal static class SowTemplate
{
    private const string Atlas = "Snow Atlas";
    private const string Slm = "SLM";
    private const string Spe = "SPE";
    private const string Flexera = "Flexera One";
    private const string Xensam = "Xensam";
    private const string Itsm = "ITSM Enhancer";
    private const string Itv = "IT Visibility";
    private const string Cmdb = "CMDB integration via IT Visibility";

    // The supplier table cut down to its VAT line.
    internal static DocumentBlock VatTable(DocumentSectionInstance agreement)
    {
        var table = agreement.Blocks.Single(b => b.StaticRows is not null);
        table.StaticRows!.RemoveAll(r => !r.Cells.Values.Any(c => c.Contains("supplier_vat_number")));
        return table;
    }

    public static DocumentTemplateSchema Build() => new()
    {
        PageSettings = new PageSettings { Size = "A4", ShowFooter = true, ShowPageNumbers = true },
        CustomFields = Questions(),
        Sections = Sections()
    };

    private static List<CustomFieldDefinition> Questions()
    {
        static CustomFieldDefinition Q(string key, string label, string type, string[]? options = null, string? value = null, bool required = false, ShowWhenRule? when = null)
            => new() { ShowWhen = when, Key = key, Label = label, FieldType = type, Options = options?.ToList(), DefaultValue = value, Required = required, Answer = true };

        var list = new List<CustomFieldDefinition>
        {
            Q("products", "Products and services in scope", "multiselect", [Atlas, Slm, Spe, Flexera, Xensam, Itsm, Itv, Cmdb], required: true),
            Q("overview_text", "Project overview", "textarea"),
            Q("objectives", "Customer objectives", "textarea"),
            Q("outcome_text", "Expected outcome", "textarea"),
            Q("connectors", "Connectors to configure", "multiselect",
                ["Microsoft 365", "Entra ID", "Active Directory", "Azure", "Intune", "Adobe Creative Cloud", "vSphere or Hyper-V"]),
            Q("sso_provider", "Single sign-on provider", "select", ["Entra ID", "Okta", "Auth0", "Generic OpenID Connect"]),
            Q("agents", "Inventory agents to be deployed", "yesno"),
            Q("agent_os", "Agent operating systems", "multiselect", ["Windows", "Linux", "macOS"]),
            Q("saas_metering", "SaaS metering required", "yesno"),
            Q("itsm_sources", "ITSM data sources", "multiselect",
                ["Servers", "Non-server devices", "Computer applications", "Mobile devices", "Users", "Hypervisor relationships", "Custom fields"]),
            Q("snow_envs", "ServiceNow environments", "multiselect", ["Production", "Non-production"]),
            Q("on_prem", "Include on-premises components", "yesno"),
            Q("delivery_method", "Delivery method", "text", value: "remote screen sharing"),
            Q("handover_target", "Handover to", "select", ["Managed service", "Business as usual"]),
            Q("target_completion_date", "Target completion date", "date"),
            Q("ooh_work", "Out of hours work required", "yesno"),
            Q("validity_days", "Days this SOW stays valid", "number", value: "90"),
            Q("include_signoff", "Include a signature block", "yesno")
        };

        // Effort is only asked for what's in scope; the customer journey always is.
        foreach (var (key, label, product) in new[]
        {
            ("atlas", Atlas, Atlas),
            ("slm", Slm, Slm),
            ("spe", Spe, Spe),
            ("flexera", Flexera, Flexera),
            ("xensam", Xensam, Xensam),
            ("itsm", Itsm, Itsm),
            ("itv", Itv, Itv),
            ("cmdb", Cmdb, Cmdb),
            ("journey", "Customer journey", (string?)null)
        })
        {
            var inScope = product is null ? null : Has(product);
            list.Add(Q($"days_{key}_ih", $"{label}: in hours (days)", "number", when: inScope));
            list.Add(Q($"days_{key}_ooh", $"{label}: out of hours (days)", "number",
                when: inScope is null ? Yes("ooh_work") : All(inScope, Yes("ooh_work"))));
        }
        return list;
    }

    private static List<DocumentSectionInstance> Sections() =>
    [
        Section("sow-cover", "Cover", 0, null, new DocumentBlock
        {
            Type = DocumentBlockType.CoverPage,
            Title = "{{document_title}}",
            Subtitle = "{{Customer_Name}}",
            LogoAssetKey = "softcat-logo",
            BackgroundAssetKey = "softcat-cover-bg",
            MetadataPairs =
            [
                new() { Label = "Prepared by", ValueTemplate = "{{consultant_name}}" },
                new() { Label = "Date", ValueTemplate = "{{document_date}}" },
                new() { Label = "Version", ValueTemplate = "{{document_version}}" },
                new() { Label = "Classification", ValueTemplate = "{{document_sensitivity}}" }
            ]
        }),
        Section("sow-information", "Document Information", 0, null, new DocumentBlock
        {
            Type = DocumentBlockType.KeyValueTable,
            Title = "Document Information",
            PrimaryHeaderLabel = "Item",
            ValueHeaderLabel = "Detail",
            Rows =
            [
                new() { Label = "Customer", ValueTemplate = "{{Customer_Name}}" },
                new() { Label = "Author", ValueTemplate = "{{consultant_name}}" },
                new() { Label = "Date", ValueTemplate = "{{document_date}}" },
                new() { Label = "Version", ValueTemplate = "{{document_version}}" },
                new() { Label = "Classification", ValueTemplate = "{{document_sensitivity}}" }
            ]
        }),
        Section("sow-toc", "Table of Contents", 0, null, new DocumentBlock { Type = DocumentBlockType.AutoToc }),

        Section("sow-agreement", "Statement of Work Agreement", 1, null,
            Text("This Statement of Work (SOW) is dated {{document_date}} and is made between Softcat and {{Customer_Name}} (the Customer). It describes the services Softcat will provide, what each party is responsible for and the effort expected, stated in days."),
            // Only the configured lines show; with none configured the table is left out.
            Rows(["Supplier details", ""], null, null,
                Row(IsSet("supplier_registered_name"), "Registered name", "{{answers.supplier_registered_name}}"),
                Row(IsSet("supplier_company_number"), "Company number", "{{answers.supplier_company_number}}"),
                Row(IsSet("supplier_registered_address"), "Registered address", "{{answers.supplier_registered_address}}"),
                Row(IsSet("supplier_vat_number"), "VAT number", "{{answers.supplier_vat_number}}"))),

        Section("sow-introduction", "Introduction", 1, null),
        Section("sow-purpose", "Document Purpose", 2, null,
            Text("This document sets out the scope, activities, deliverables and success criteria of the work for {{Customer_Name}}. It remains valid for {{answers.validity_days}} days from the date above.")),
        Section("sow-overview", "Project Overview", 2, null,
            Text("{{answers.overview_text}}\n\n{{answers.objectives}}\n\n{{answers.outcome_text}}"),
            Rows(["Goal"], null, null,
                Row(Has(Atlas), "Give a single, current view of hardware and software assets."),
                Row(Has(Slm), "Provide a clear view of software licensing, entitlement and hardware inventory."),
                Row(Has(Spe), "Support multi-tenant software asset management across the Service Provider Edition environment."),
                Row(Has(Flexera), "Provide normalised hardware and software visibility and licence management in Flexera One."),
                Row(Has(Xensam), "Provide automated hardware, software and SaaS discovery and licence tracking in Xensam."),
                Row(Has(Itsm), "Share accurate inventory data with the service management platform."),
                Row(Has(Itv), "Improve visibility of installed technology and its lifecycle."),
                Row(Has(Cmdb), "Keep the configuration management database accurate and up to date.")),
            Text("On completion the service will be handed over to {{answers.handover_target}}.", IsSet("handover_target"))),
        Section("sow-products", "Products and Services Purchased", 2, IsSet("products"),
            Rows(["Product or service", "What it provides"], null, null,
                Row(Has(Atlas), Atlas, "Cloud platform for hardware and software inventory and licence management."),
                Row(Has(Slm), Slm, "Software asset management platform for hardware and software inventory and licence management."),
                Row(Has(Spe), Spe, "Multi-tenant Snow License Manager platform for managed service environments."),
                Row(Has(Flexera), Flexera, "Cloud platform for IT asset management, discovery and software licence optimisation."),
                Row(Has(Xensam), Xensam, "Cloud platform for automated IT asset discovery, SaaS management and licence tracking."),
                Row(Has(Itsm), Itsm, "Delivers asset inventory data to the service management platform."),
                Row(Has(Itv), Itv, "Normalised inventory with product lifecycle information."),
                Row(Has(Cmdb), Cmdb, "Populates the configuration management database from IT Visibility data.")),
            Text("Connectors in scope: {{answers.connectors}}.", IsSet("connectors"))),

        Section("sow-scope", "Project Scope", 1, null),
        Section("sow-technical-glossary", "Technical Glossary", 2, null,
            Rows(["Term", "Meaning"], null, null,
                Row(null, "SAM", "Software asset management."),
                Row(null, "SSO", "Single sign-on."),
                Row(Any(Has(Atlas), Has(Slm), Has(Spe)), "SIM", "Snow Integration Manager, which runs connectors to other systems."),
                Row(Has(Slm), "SLM", "Snow License Manager."),
                Row(Any(Has(Slm), Has(Spe)), "SIS", "Snow Inventory Server, which collects inventory from agents and connectors."),
                Row(Has(Spe), "SPE", "Service Provider Edition, Snow's multi-tenant platform."),
                Row(Has(Flexera), "Flexera One", "Flexera's cloud IT asset management platform."),
                Row(Has(Xensam), "Xensam", "Xensam's cloud IT asset management and discovery platform."),
                Row(Has(Itsm), "ITSM", "IT service management."),
                Row(Has(Cmdb), "CMDB", "Configuration management database."),
                Row(Has(Itv), "ITV", "IT Visibility."))),
        Section("sow-activities", "Activities", 2, null,
            Refs("PKG01-", "Technical activities", ["Ref", "Activity"],
                Row(null, "", "Kick-off meeting to confirm scope, contacts and plan."),
                Band(Atlas, Has(Atlas)),
                Row(Has(Atlas), "", "Confirm the Snow Atlas tenant and administrator access."),
                Row(All(Has(Atlas), IsSet("connectors")), "", "Configure and test these connectors: {{answers.connectors}}."),
                Row(All(Has(Atlas), IsSet("sso_provider")), "", "Configure single sign-on with {{answers.sso_provider}}."),
                Row(All(Has(Atlas), Yes("agents")), "", "Test inventory agent deployment on {{answers.agent_os}} devices."),
                Row(All(Has(Atlas), Yes("saas_metering")), "", "Configure SaaS application metering."),
                Band(Slm, Has(Slm)),
                Row(Has(Slm), "", "Confirm the Snow License Manager and Snow Inventory environment and administrator access."),
                Row(All(Has(Slm), IsSet("connectors")), "", "Configure and test these connectors: {{answers.connectors}}."),
                Row(All(Has(Slm), IsSet("sso_provider")), "", "Configure single sign-on with {{answers.sso_provider}}."),
                Row(All(Has(Slm), Yes("agents")), "", "Test inventory agent deployment on {{answers.agent_os}} devices."),
                Row(All(Has(Slm), Yes("saas_metering")), "", "Configure SaaS application metering."),
                Band(Spe, Has(Spe)),
                Row(Has(Spe), "", "Confirm the SPE platform, tenant structure and administrator access."),
                Row(All(Has(Spe), IsSet("connectors")), "", "Configure and test these connectors: {{answers.connectors}}."),
                Row(All(Has(Spe), IsSet("sso_provider")), "", "Configure single sign-on with {{answers.sso_provider}}."),
                Row(All(Has(Spe), Yes("agents")), "", "Test inventory agent deployment on {{answers.agent_os}} devices."),
                Band(Flexera, Has(Flexera)),
                Row(Has(Flexera), "", "Confirm the Flexera One organisation and administrator access."),
                Row(All(Has(Flexera), IsSet("connectors")), "", "Configure and test these connectors: {{answers.connectors}}."),
                Row(All(Has(Flexera), IsSet("sso_provider")), "", "Configure single sign-on with {{answers.sso_provider}}."),
                Row(All(Has(Flexera), Yes("agents")), "", "Test inventory agent deployment on {{answers.agent_os}} devices."),
                Row(All(Has(Flexera), Yes("saas_metering")), "", "Configure SaaS application metering."),
                Band(Xensam, Has(Xensam)),
                Row(Has(Xensam), "", "Confirm the Xensam tenant and administrator access."),
                Row(All(Has(Xensam), IsSet("connectors")), "", "Configure and test these connectors: {{answers.connectors}}."),
                Row(All(Has(Xensam), IsSet("sso_provider")), "", "Configure single sign-on with {{answers.sso_provider}}."),
                Row(All(Has(Xensam), Yes("agents")), "", "Test inventory agent deployment on {{answers.agent_os}} devices."),
                Row(All(Has(Xensam), Yes("saas_metering")), "", "Configure SaaS application metering."),
                Band(Itsm, Has(Itsm)),
                Row(Has(Itsm), "", "Install and configure the enhancer in these environments: {{answers.snow_envs}}."),
                Row(All(Has(Itsm), IsSet("itsm_sources")), "", "Map and validate these data sources: {{answers.itsm_sources}}."),
                Band(Itv, Has(Itv)),
                Row(Has(Itv), "", "Set up IT Visibility and connect its inventory sources."),
                Row(Has(Itv), "", "Review normalised data and reports with the Customer."),
                Band(Cmdb, Has(Cmdb)),
                Row(Has(Cmdb), "", "Configure the integration from IT Visibility to the CMDB."),
                Row(Has(Cmdb), "", "Run a test import and agree the mapping before enabling the schedule.")),
            Refs("PKG02-", "Customer journey", ["Ref", "Activity"],
                Row(null, "", "Plan the work, agree dates and track progress."),
                Row(null, "", "Hold progress reviews and record actions, risks and decisions."),
                Row(null, "", "Close the project and confirm the deliverables with the Customer.")),
            Text("Work is delivered by {{answers.delivery_method}} unless agreed otherwise. If activities are delayed by matters outside Softcat's control, additional days may be required, agreed through Change Management.")),
        Section("sow-effort", "Estimated Effort", 2, null, Effort(),
            Text("1 day = 7.5 hours. Days are estimates; any extra days are agreed through Change Management.")),
        Section("sow-deliverables", "Deliverables", 2, null,
            Refs("DEL01-", null, ["Ref", "Deliverable"],
                Row(Has(Atlas), "", "A configured and tested Snow Atlas tenant."),
                Row(Has(Slm), "", "A configured and tested Snow License Manager environment."),
                Row(Has(Spe), "", "A configured and tested SPE tenant."),
                Row(Has(Flexera), "", "A configured and tested Flexera One environment."),
                Row(Has(Xensam), "", "A configured and tested Xensam environment."),
                Row(All(Any(Has(Atlas), Has(Slm), Has(Spe), Has(Flexera), Has(Xensam)), IsSet("connectors")), "", "Working connectors: {{answers.connectors}}."),
                Row(All(Any(Has(Atlas), Has(Slm), Has(Spe), Has(Flexera), Has(Xensam)), Yes("agents")), "", "A tested agent package and deployment guidance."),
                Row(Has(Itsm), "", "Inventory data flowing into the service management platform."),
                Row(Has(Itv), "", "A configured IT Visibility service with initial data."),
                Row(Has(Cmdb), "", "A configured CMDB integration running on an agreed schedule."),
                Row(null, "", "A build document recording the configuration."),
                Row(null, "", "A handover session for the Customer's administrators."))),
        Section("sow-success", "Success Criteria", 2, null,
            Refs("SCR01-", null, ["Ref", "Criterion"],
                Row(Has(Atlas), "", "Snow Atlas shows inventory data from the agreed sources."),
                Row(Has(Slm), "", "Snow License Manager shows inventory data from the agreed sources."),
                Row(Has(Spe), "", "SPE shows inventory data from the agreed sources."),
                Row(Has(Flexera), "", "Flexera One shows inventory data from the agreed sources."),
                Row(Has(Xensam), "", "Xensam shows inventory data from the agreed sources."),
                Row(Has(Itsm), "", "Agreed data sources appear correctly in the service management platform."),
                Row(Has(Itv), "", "IT Visibility reports show data the Customer has reviewed."),
                Row(Has(Cmdb), "", "Configuration items are created and updated as mapped."),
                Row(null, "", "The Customer confirms the deliverables have been received.")),
            Text("The target completion date is {{answers.target_completion_date}}.", IsSet("target_completion_date"))),
        Section("sow-prerequisites", "Prerequisites", 3, null,
            Text("These must be in place before the work starts. Delays in meeting them may move the dates."),
            Refs("PRE01-", null, ["Ref", "Prerequisite", "Owner"],
                Row(null, "", "A named project contact and the technical staff needed.", "Customer"),
                Row(Has(Atlas), "", "An active Snow Atlas subscription and administrator access.", "Customer"),
                Row(Has(Slm), "", "Active Snow License Manager licences and administrator access.", "Customer"),
                Row(Has(Spe), "", "An active SPE tenant and administrator access.", "Customer"),
                Row(Has(Flexera), "", "An active Flexera One subscription and administrator access.", "Customer"),
                Row(Has(Xensam), "", "An active Xensam subscription and administrator access.", "Customer"),
                Row(IsSet("sso_provider"), "", "An administrator able to register the application in {{answers.sso_provider}}.", "Customer"),
                Row(Yes("agents"), "", "Test devices and a software distribution method for the agent.", "Customer"),
                Row(Has("connectors", "Microsoft 365"), "", "A Microsoft 365 administrator able to grant the connector's permissions.", "Customer"),
                Row(Has("connectors", "Entra ID"), "", "An Entra ID administrator able to create an app registration.", "Customer"),
                Row(Has("connectors", "Active Directory"), "", "A read-only Active Directory account for discovery.", "Customer"),
                Row(Has("connectors", "Azure"), "", "Read access to the Azure subscriptions to be discovered.", "Customer"),
                Row(Has("connectors", "Intune"), "", "An Intune administrator able to grant read access.", "Customer"),
                Row(Has("connectors", "Adobe Creative Cloud"), "", "Adobe admin console access to create API credentials.", "Customer"),
                Row(Has("connectors", "vSphere or Hyper-V"), "", "A read-only account on the virtualisation management server.", "Customer"),
                Row(Has(Itsm), "", "Administrator access to the service management platform.", "Customer"),
                Row(Has(Cmdb), "", "A CMDB owner to agree the data mapping.", "Customer"))),
        Section("sow-servers", "On-Premises Server Requirements", 3, Yes("on_prem"),
            Rows(["Component", "Requirement"], null, null,
                Row(null, "Server", "A supported Windows Server, virtual or physical, sized to the vendor's current guidance."),
                Row(null, "Accounts", "A service account with local administrator rights on the server."),
                Row(null, "Maintenance", "The Customer patches, backs up and monitors the server."))),
        Section("sow-communications", "On-Premises Communications", 3, Yes("on_prem"),
            Rows(["From", "To", "Purpose"], null, null,
                Row(null, "On-premises components", "Vendor cloud service", "Outbound HTTPS to send inventory data."),
                Row(Yes("agents"), "Agents", "Vendor cloud service or gateway", "Outbound HTTPS to send inventory data."),
                Row(null, "On-premises components", "Source systems", "Connector access on each source system's standard ports."))),
        Section("sow-dependencies", "Dependencies", 3, null,
            Refs("DEP01-", null, ["Ref", "Dependency", "Owner"],
                Row(null, "", "A signed SOW, or a purchase order referencing this SOW, before work is scheduled.", "Customer"),
                Row(null, "", "Change approvals and firewall changes are completed in time.", "Customer"),
                Row(Has(Itsm), "", "A change window on the service management platform.", "Customer"),
                Row(null, "", "Vendor cloud services are available during the work.", "Vendor"))),
        Section("sow-risks", "Risks", 3, null,
            Text("Impact and likelihood are rated High, Medium or Low."),
            Refs("RSK01-", null, ["Ref", "Risk", "Impact", "Likelihood", "Mitigation", "Owner"],
                Row(null, "", "Customer staff are not available when needed.", "High", "Medium", "Agree dates and contacts at kick-off.", "Customer"),
                Row(null, "", "Access or permissions are granted late.", "High", "Medium", "Check prerequisites before scheduling.", "Customer"),
                Row(IsSet("sso_provider"), "", "Single sign-on changes affect user access.", "Medium", "Low", "Keep a non-SSO administrator account until tested.", "Both"),
                Row(Yes("agents"), "", "Agent deployment is slower than planned.", "Medium", "Medium", "Pilot on a small group first.", "Customer"),
                Row(Any(Has(Slm), Has(Spe)), "", "Infrastructure or database prerequisites delay platform setup.", "High", "Medium", "Confirm server readiness before scheduling work.", "Customer"),
                Row(Any(Has(Flexera), Has(Xensam)), "", "Cloud connector credentials or API limits delay initial discovery.", "Medium", "Medium", "Verify API permissions and scope ahead of kick-off.", "Customer"),
                Row(Has(Cmdb), "", "Existing CMDB data conflicts with imported data.", "High", "Medium", "Test in a non-production environment and agree rules.", "Both"))),
        Section("sow-out-of-scope", "Out of Scope", 2, null,
            Refs("OOS01-", null, ["Ref", "Item"],
                Row(null, "", "Anything not listed in this SOW."),
                Row(null, "", "Licence compliance positions or audit defence."),
                Row(null, "", "Configuration of third-party applications beyond the integrations listed."),
                Row(null, "", "Fixing data quality problems in source systems."),
                Row(Yes("agents"), "", "Estate-wide agent deployment."),
                Row(Has(Cmdb), "", "Redesign of the CMDB data model or service management processes."),
                Row(No("ooh_work"), "", "Out of hours work."))),

        Section("sow-governance", "Project Governance", 1, null),
        Section("sow-change", "Change Management", 2, null,
            Text("Either party may ask for a change to this SOW. The request is made in writing and describes the change and the reason for it.\n\nSoftcat assesses the effect on scope, days, dates and risks and shares the result with the Customer.\n\nNo change is made until both parties agree it in writing. Until then, work continues as described here.")),
        Section("sow-escalation", "Escalation", 2, null,
            Text("Issues that cannot be resolved by the project team are escalated in order."),
            Rows(["Level", "Softcat", "Customer"], null, null,
                Row(null, "1", "Consultant or Customer Journey Manager", "Project contact"),
                Row(null, "2", "Service team leader", "IT manager"),
                Row(null, "3", "Head of department", "Head of IT"))),
        Section("sow-terms-glossary", "Glossary of Terms", 2, null,
            Rows(["Term", "Meaning"], null, null,
                Row(null, "Customer", "The organisation named in this SOW."),
                Row(null, "Deliverable", "An output Softcat provides under this SOW."),
                Row(null, "Day", "7.5 hours of effort."),
                Row(null, "Working Day", "Monday to Friday, 09:00 to 17:30, excluding UK bank holidays."),
                Row(null, "Out of Hours", "Any time outside 09:00 to 17:30 Monday to Friday, and any time on a UK bank holiday."))),
        Section("sow-acceptance", "Acceptance", 2, null,
            Text("The Customer accepts this SOW by signing it, or by issuing a purchase order that references it.\n\nDeliverables are accepted when the success criteria are met and the Customer confirms this in writing.")),
        Section("sow-closing", "Terms", 0, null,
            Text("Details on terms can be found in the accompanying order document, service description or related document where available.")),
        Section("sow-approval", "Document Approval", 1, Yes("include_signoff"), new DocumentBlock
        {
            Type = DocumentBlockType.KeyValueTable,
            PrimaryHeaderLabel = "For",
            ValueHeaderLabel = "Name and role",
            SuggestedHeaderLabel = "Signature",
            CommentHeaderLabel = "Date",
            Rows =
            [
                new() { Label = "{{Customer_Name}}", SuggestedValueTemplate = "" },
                new() { Label = "Softcat", SuggestedValueTemplate = "" }
            ]
        })
    ];

    /// <summary>One row per package; more (per-activity) rows can be added without any code change.</summary>
    private static DocumentBlock Effort()
    {
        static TemplateTableRow Package(ShowWhenRule? rule, string name, string key)
            => new() { ShowWhen = rule, Cells = new() { ["c0"] = name, ["ih"] = $"{{{{answers.days_{key}_ih}}}}", ["ooh"] = $"{{{{answers.days_{key}_ooh}}}}" } };

        return new DocumentBlock
        {
            Type = DocumentBlockType.RepeatingTable,
            Columns =
            [
                new() { Header = "Package", Field = "c0" },
                new() { Header = "In hours (days)", Field = "ih", Total = true },
                new() { Header = "Out of hours (days)", Field = "ooh", Total = true, ShowWhen = Yes("ooh_work") }
            ],
            StaticRows =
            [
                Package(Has(Atlas), Atlas, "atlas"),
                Package(Has(Slm), Slm, "slm"),
                Package(Has(Spe), Spe, "spe"),
                Package(Has(Flexera), Flexera, "flexera"),
                Package(Has(Xensam), Xensam, "xensam"),
                Package(Has(Itsm), Itsm, "itsm"),
                Package(Has(Itv), Itv, "itv"),
                Package(Has(Cmdb), Cmdb, "cmdb"),
                Package(null, "Customer journey", "journey")
            ]
        };
    }

    // No forced page breaks: short sections share pages, and the print CSS keeps headings with what follows them.
    internal static DocumentSectionInstance Section(string key, string title, int level, ShowWhenRule? rule, params DocumentBlock[] blocks) => new()
    {
        Id = key,
        SectionKey = key,
        ModuleKey = "StatementOfWork",
        Title = title,
        Level = level,
        ShowWhen = rule,
        IncludeInToc = level > 0,
        Blocks = [.. blocks]
    };

    private static DocumentBlock Text(string body, ShowWhenRule? rule = null)
        => new() { Type = DocumentBlockType.HeadingNarrative, BodyTemplate = body, ShowWhen = rule };

    // Row cells are given in column order; columns are c0, c1... except the numbered "ref" column.
    private static DocumentBlock Rows(string[] headers, string? title, string? refPrefix, params TemplateTableRow[] rows) => new()
    {
        Type = DocumentBlockType.RepeatingTable,
        Title = title,
        RefPrefix = refPrefix,
        Columns = headers.Select((h, i) => new RepeatingTableColumn
        {
            Header = h,
            Field = refPrefix is not null && i == 0 ? "ref" : $"c{i}",
            Width = refPrefix is not null && i == 0 ? "14%" : null
        }).ToList(),
        StaticRows = [.. rows]
    };

    private static DocumentBlock Refs(string prefix, string? title, string[] headers, params TemplateTableRow[] rows)
        => Rows(headers, title, prefix, rows);

    private static TemplateTableRow Row(ShowWhenRule? rule, params string[] cells)
        => new() { ShowWhen = rule, Cells = cells.Select((c, i) => (c, i)).ToDictionary(x => $"c{x.i}", x => x.c) };

    private static TemplateTableRow Band(string text, ShowWhenRule rule) => new() { Band = text, ShowWhen = rule };

    private static ShowWhenRule Has(string product) => Has("products", product);
    private static ShowWhenRule Has(string field, string value) => new() { Field = field, Op = "contains", Value = value };
    private static ShowWhenRule IsSet(string field) => new() { Field = field, Op = "isSet" };
    private static ShowWhenRule Yes(string field) => new() { Field = field, Op = "equals", Value = "Yes" };
    private static ShowWhenRule No(string field) => new() { Field = field, Op = "equals", Value = "No" };
    private static ShowWhenRule All(params ShowWhenRule[] rules) => new() { All = [.. rules] };
    private static ShowWhenRule Any(params ShowWhenRule[] rules) => new() { Any = [.. rules] };
}
