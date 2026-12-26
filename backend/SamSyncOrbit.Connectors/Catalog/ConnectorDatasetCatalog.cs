namespace SamSyncOrbit.Connectors.Catalog;

public sealed record ConnectorColumnMapping(
    string SourceField,
    string TargetTable,
    string TargetColumn,
    string? Notes = null);

public sealed record ConnectorDatasetDefinition(
    string PlatformType,
    string DatasetKey,
    string DisplayName,
    string Direction,
    string TargetSchema,
    string TargetTable,
    IReadOnlyList<string> AvailableFields,
    IReadOnlyList<string> DefaultSelectedFields,
    IReadOnlyList<ConnectorColumnMapping> FixedColumnMappings,
    string? NaturalKey = null);

public static class SnowAtlasDatasets
{
    public const string TechnicalHealth = "technical_health";
}

public static class ConnectorDatasetCatalog
{
    /// <summary>Platforms whose data a separate job sends in; the poller never reads them. KEEP IN STEP: JOB_FED_TYPES in admin-frontend vendors.ts</summary>
    public static readonly IReadOnlySet<string> PushOnlyPlatforms =
        new HashSet<string>(["FlexeraCommunity", "FlexeraDocs"], StringComparer.OrdinalIgnoreCase);

    public static bool IsPushOnlyPlatform(string? platformType)
        => !string.IsNullOrWhiteSpace(platformType) && PushOnlyPlatforms.Contains(platformType.Trim());

    public static IReadOnlyList<ConnectorDatasetDefinition> All { get; } =
    [
        new ConnectorDatasetDefinition(
            PlatformType: "ServiceNow",
            DatasetKey: "accounts",
            DisplayName: "ServiceNow Customer Accounts",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "accounts",
            // primary_contact: the account's main contact (a customer_contact sys_id). It stays in the staged record, where ORBIT reads it
            // to show that contact first on the customer's page (orbit/src/Orbit.Web/SamSyncCustomers.cs)
            AvailableFields: ["sys_id", "number", "name", "u_account_manager", "sys_updated_on", "u_softcat_code", "city", "country", "primary_contact"],
            DefaultSelectedFields: ["sys_id", "number", "name", "u_account_manager", "sys_updated_on", "primary_contact"],
            FixedColumnMappings:
            [
                new("sys_id", "shared.accounts", "servicenow_account_id"),
                new("sys_id", "shared.account_identifiers", "identifier_value", "identifier_type='servicenow_account_id'"),
                new("number", "shared.account_identifiers", "identifier_value", "identifier_type='servicenow_acct_number'"),
                new("name", "shared.accounts", "name"),
                new("name", "shared.account_identifiers", "external_name"),
                new("u_account_manager", "shared.accounts", "account_manager"),
            ],
            NaturalKey: "(identifier_type, identifier_value)"),

        new ConnectorDatasetDefinition(
            PlatformType: "ServiceNow",
            DatasetKey: "contacts",
            DisplayName: "ServiceNow Customer Contacts",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "contacts",
            AvailableFields: ["sys_id", "name", "email", "title", "account", "phone", "active", "sys_updated_on"],
            DefaultSelectedFields: ["sys_id", "name", "email", "title", "account", "sys_updated_on"],
            FixedColumnMappings:
            [
                new("sys_id", "shared.contacts", "servicenow_contact_id"),
                new("name", "shared.contacts", "full_name"),
                new("email", "shared.contacts", "email"),
                new("title", "shared.contacts", "job_role"),
                new("account", "shared.contacts", "account_id", "Resolved via shared.account_identifiers"),
            ],
            NaturalKey: "servicenow_contact_id"),

        new ConnectorDatasetDefinition(
            PlatformType: "ServiceNow",
            DatasetKey: "cases",
            DisplayName: "ServiceNow Customer Service Cases",
            Direction: "Bidirectional",
            TargetSchema: "shared",
            TargetTable: "cases",
            AvailableFields:
            [
                "sys_id", "number", "account", "contact", "assigned_to", "priority", "state", "active",
                "assignment_group", "short_description", "description", "close_notes",
                "opened_at", "resolved_at", "closed_at", "opened_by", "sys_updated_on",
                "correlation_id", "u_samsync_sync_origin", "u_customer_ref", "contact_type"
            ],
            DefaultSelectedFields:
            [
                "sys_id", "number", "account", "contact", "assigned_to", "priority", "state", "active",
                "assignment_group", "short_description", "description", "close_notes",
                "opened_at", "resolved_at", "closed_at", "opened_by", "sys_updated_on",
                "correlation_id", "u_samsync_sync_origin", "u_customer_ref", "contact_type"
            ],
            FixedColumnMappings:
            [
                new("sys_id", "shared.cases", "servicenow_case_id"),
                new("number", "shared.cases", "case_number"),
                new("account", "shared.cases", "account_id", "Resolved via shared.account_identifiers"),
                new("contact", "shared.cases", "contact_id"),
                new("assigned_to", "shared.cases", "assigned_user_id", "Resolved via shared.users.servicenow_user_id"),
                new("priority", "shared.cases", "priority"),
                new("state", "shared.cases", "state"),
                new("active", "shared.cases", "is_active"),
                new("assignment_group", "shared.cases", "assignment_group"),
                new("short_description", "shared.cases", "short_description"),
                new("description", "shared.cases", "description"),
                new("close_notes", "shared.cases", "close_notes"),
                new("u_customer_ref", "shared.cases", "customer_reference"),
                new("opened_at", "shared.cases", "opened_at"),
                new("resolved_at", "shared.cases", "resolved_at"),
                new("closed_at", "shared.cases", "closed_at"),
                new("opened_by", "shared.cases", "servicenow_opened_by_id"),
            ],
            NaturalKey: "servicenow_case_id / case_number"),

        // ORBIT's Snow Atlas reading (orbit/src/Orbit.Core/SnowAtlas.cs), stored as read. ORBIT scores it; nothing is scored here.
        // One record per connection per read. Counts, Extender/connector names and agent versions only: no device names or users.
        new ConnectorDatasetDefinition(
            PlatformType: "SnowAtlas",
            DatasetKey: SnowAtlasDatasets.TechnicalHealth,
            DisplayName: "Snow Atlas Reading (for ORBIT)",
            Direction: "Inbound",
            TargetSchema: "orbit",
            TargetTable: "platform_checks",
            AvailableFields: ["total", "reporting", "seen", "old90", "newestScan", "extenders", "connectors", "agents", "agentSystems", "agentsChecked", "latestExtender", "licences", "errors", "steps"],
            DefaultSelectedFields: ["total", "reporting", "seen", "old90", "newestScan", "extenders", "connectors", "agents", "agentSystems", "agentsChecked", "latestExtender", "licences", "errors", "steps"],
            FixedColumnMappings:
            [
                new("tenantId", "shared.account_identifiers", "identifier_value", "identifier_type='snow_atlas_tenant_id'"),
                new("snapshot", "orbit.platform_checks", "detail_json", "The whole reading as Snow Atlas returned it, for ORBIT to score"),
                new("total / reporting / old90 / newestScan / errors", "orbit.platform_checks", "summary_json", "The raw counts, so they can be read without the whole reading"),
                new("old90", "orbit.platform_checks", "stale_device_count"),
                new("extenders", "orbit.platform_checks", "extender_agents_json"),
                new("(not scored)", "orbit.platform_checks", "status", "Always Unknown: ORBIT decides the health"),
                new("licences", "shared.account_products", "source_ref", "One product per licence, with a renewal for its dates and quantity (issue #435)"),
                new("total", "samsync.account_profiles", "device_count", "Only when empty or filled from Snow Atlas before: a count typed by hand wins"),
            ],
            NaturalKey: "(account_id, checked_at, source_platform)"),

        new ConnectorDatasetDefinition(
            PlatformType: "SnowSLM",
            DatasetKey: SnowSlmDatasets.Customers,
            DisplayName: "Snow SLM Customers & Master Servers",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "account_identifiers",
            AvailableFields: ["customerId", "customerName", "serverName", "appVersion", "updatedAt"],
            DefaultSelectedFields: ["customerId", "customerName", "serverName", "appVersion", "updatedAt"],
            FixedColumnMappings:
            [
                new("customerId", "shared.account_identifiers", "identifier_value", "identifier_type='snow_slm_customer_id'"),
                new("customerName", "shared.account_identifiers", "identifier_value", "identifier_type='snow_slm_customer_name', site_scope=tenant_or_site_key"),
                new("serverName", "samsync.master_servers", "server_name"),
                new("appVersion", "samsync.master_servers", "app_version"),
            ],
            NaturalKey: "(identifier_type, identifier_value) / server_name"),

        new ConnectorDatasetDefinition(
            PlatformType: "SnowSLM",
            DatasetKey: SnowSlmDatasets.TechnicalHealth,
            DisplayName: "Snow SLM Technical Health Reading (for ORBIT)",
            Direction: "Inbound",
            TargetSchema: "orbit",
            TargetTable: "platform_checks",
            AvailableFields: ["customerId", "customerName", "total", "inactive", "quarantined", "reporting", "reportingDays", "seen", "old90", "newestScan", "agents", "agentSystems", "agentsChecked", "usersCount", "applicationsCount", "licencesCount", "licences", "errors", "steps"],
            DefaultSelectedFields: ["customerId", "customerName", "total", "inactive", "quarantined", "reporting", "reportingDays", "seen", "old90", "newestScan", "agents", "agentSystems", "agentsChecked", "usersCount", "applicationsCount", "licencesCount", "licences", "errors", "steps"],
            FixedColumnMappings:
            [
                new("customerId", "shared.account_identifiers", "identifier_value", "identifier_type='snow_slm_customer_id'"),
                new("snapshot", "orbit.platform_checks", "detail_json", "The whole SLM reading as collected, for ORBIT to score"),
                new("total / reporting / old90 / quarantined / newestScan / errors", "orbit.platform_checks", "summary_json"),
                new("old90", "orbit.platform_checks", "stale_device_count"),
                new("quarantined", "orbit.platform_checks", "quarantine_count"),
                new("(not scored)", "orbit.platform_checks", "status", "Always Unknown: ORBIT decides the health"),
                new("total", "samsync.account_profiles", "device_count", "Only when empty or filled from SnowSLM before: a count typed by hand wins"),
                new("licences", "shared.account_products", "source_ref", "Only when readLicences is switched on"),
            ],
            NaturalKey: "(account_id, checked_at, source_platform='SnowSLM')"),

        new ConnectorDatasetDefinition(
            PlatformType: "Aternity",
            DatasetKey: "device_health",
            DisplayName: "Aternity Digital Experience & Device Health",
            Direction: "Inbound",
            TargetSchema: "orbit",
            TargetTable: "platform_checks",
            AvailableFields: ["accountCode", "totalDevices", "activeDevices", "staleDevices", "signals", "updatedAt"],
            DefaultSelectedFields: ["accountCode", "totalDevices", "activeDevices", "staleDevices", "signals", "updatedAt"],
            FixedColumnMappings:
            [
                new("totalDevices", "orbit.account_metrics_daily", "total_device_count"),
                new("activeDevices", "orbit.account_metrics_daily", "active_device_count"),
                new("staleDevices", "orbit.platform_checks", "stale_device_count"),
                new("signals", "orbit.signals", "payload_json"),
            ],
            NaturalKey: "(account_id, metric_date, source_platform='Aternity')"),

        new ConnectorDatasetDefinition(
            PlatformType: "FlexeraOne",
            DatasetKey: "inventory_summary",
            DisplayName: "Flexera One Inventory Summary",
            Direction: "Inbound",
            TargetSchema: "orbit",
            TargetTable: "account_metrics_daily",
            AvailableFields: ["orgId", "orgName", "deviceCount", "activeCount", "summary", "updatedAt"],
            DefaultSelectedFields: ["orgId", "orgName", "deviceCount", "activeCount", "summary", "updatedAt"],
            FixedColumnMappings:
            [
                new("orgId", "shared.account_identifiers", "identifier_value", "identifier_type='flexera_customer_id'"),
                new("deviceCount", "orbit.account_metrics_daily", "total_device_count"),
                new("activeCount", "orbit.account_metrics_daily", "active_device_count"),
                new("summary", "orbit.account_metrics_daily", "breakdown_json"),
            ],
            NaturalKey: "(account_id, metric_date, source_platform='FlexeraOne')"),

        // Flexera's public release notes (docs.flexera.com), one row per page. See FlexeraDocsConnectorAdapter.
        new ConnectorDatasetDefinition(
            PlatformType: "FlexeraDocs",
            DatasetKey: "release_notes",
            DisplayName: "Flexera Release Notes (docs.flexera.com)",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "vendor_release_notes",
            AvailableFields: ["url", "productSlug", "productName", "pageSlug", "title", "contentText", "contentHtml", "contentSha256"],
            DefaultSelectedFields: ["url", "productSlug", "productName", "pageSlug", "title", "contentText", "contentHtml", "contentSha256"],
            FixedColumnMappings:
            [
                new("url", "shared.vendor_release_notes", "url"),
                new("productSlug", "shared.vendor_release_notes", "product_slug"),
                new("productName", "shared.vendor_release_notes", "product_name"),
                new("pageSlug", "shared.vendor_release_notes", "page_slug"),
                new("title", "shared.vendor_release_notes", "title"),
                new("contentText", "shared.vendor_release_notes", "content_text"),
                new("contentHtml", "shared.vendor_release_notes", "content_html", "Unsanitised page HTML; sanitise before showing it"),
                new("contentSha256", "shared.vendor_release_notes", "content_sha256", "last_changed_at moves only when this changes"),
            ],
            NaturalKey: "url"),

        // Flexera Community support cases, sent in every 30 minutes by the Flexera case job (backend/SamSync.FlexeraCases).
        new ConnectorDatasetDefinition(
            PlatformType: "FlexeraCommunity",
            DatasetKey: "cases",
            DisplayName: "Flexera Community Support Cases",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "cases",
            AvailableFields: ["caseNumber", "recordId", "subject", "status", "priority", "severity", "product", "accountName", "contactName", "description", "createdDate", "lastModifiedDate", "closedDate", "isClosed", "fields"],
            DefaultSelectedFields: ["caseNumber", "recordId", "subject", "status", "priority", "severity", "product", "accountName", "contactName", "description", "createdDate", "lastModifiedDate", "closedDate", "isClosed", "fields"],
            FixedColumnMappings:
            [
                new("caseNumber", "shared.cases", "vendor_case_ref", "case_source='Flexera', vendor_name='Flexera'"),
                new("caseNumber", "shared.cases", "case_number", "Only when no other case already has that number"),
                new("subject", "shared.cases", "short_description"),
                new("description", "shared.cases", "description"),
                new("status", "shared.cases", "state"),
                new("priority", "shared.cases", "priority"),
                new("isClosed", "shared.cases", "is_active", "Inverted; falls back to the status"),
                new("createdDate", "shared.cases", "opened_at"),
                new("closedDate", "shared.cases", "closed_at"),
            ],
            NaturalKey: "(case_source='Flexera', vendor_case_ref)"),

        new ConnectorDatasetDefinition(
            PlatformType: "CustomRest",
            DatasetKey: "records",
            DisplayName: "Custom REST Staging Records",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "connector_records",
            AvailableFields: ["id", "externalId", "updatedAt", "payload"],
            DefaultSelectedFields: ["id", "externalId", "updatedAt", "payload"],
            FixedColumnMappings:
            [
                new("payload", "shared.connector_records", "payload_json", "Staging-only; queried via GET /api/connector-data"),
            ],
            NaturalKey: "(connection_id, dataset_key, external_id)"),

        new ConnectorDatasetDefinition(
            PlatformType: "MicrosoftGraph",
            DatasetKey: "users_presence",
            DisplayName: "Microsoft Graph Users & Presence (Live Read-Only)",
            Direction: "LiveReadOnly",
            TargetSchema: "none",
            TargetTable: "live_read_only",
            AvailableFields: ["id", "displayName", "mail", "availability", "activity"],
            DefaultSelectedFields: ["id", "displayName", "availability", "activity"],
            FixedColumnMappings: [],
            NaturalKey: null),
    ];

    public static IReadOnlyList<ConnectorDatasetDefinition> GetForPlatform(string? platformType)
    {
        if (string.IsNullOrWhiteSpace(platformType))
        {
            return [];
        }

        return All
            .Where(d => string.Equals(d.PlatformType, platformType.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public static ConnectorDatasetDefinition? Find(string? platformType, string? datasetKey)
    {
        if (string.IsNullOrWhiteSpace(platformType) || string.IsNullOrWhiteSpace(datasetKey))
        {
            return null;
        }

        return All.FirstOrDefault(d =>
            string.Equals(d.PlatformType, platformType.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(d.DatasetKey, datasetKey.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static (string TargetSchema, string TargetTable) ResolveTarget(string? platformType, string? datasetKey)
    {
        var def = Find(platformType, datasetKey);
        return def is not null
            ? (def.TargetSchema, def.TargetTable)
            : ("shared", "connector_records");
    }

    public static IReadOnlyList<string> ResolveSelectedFields(
        string? platformType,
        string? datasetKey,
        IEnumerable<string>? requestedFields)
    {
        var def = Find(platformType, datasetKey);
        if (requestedFields is null)
        {
            return def?.DefaultSelectedFields ?? [];
        }

        var cleaned = requestedFields
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (cleaned.Count == 0)
        {
            return def?.DefaultSelectedFields ?? [];
        }

        if (def is not null && def.AvailableFields.Count > 0 && !string.Equals(def.PlatformType, "CustomRest", StringComparison.OrdinalIgnoreCase))
        {
            var allowed = new HashSet<string>(def.AvailableFields, StringComparer.OrdinalIgnoreCase);
            var filtered = cleaned.Where(f => allowed.Contains(f)).ToList();
            return filtered.Count > 0 ? filtered : def.DefaultSelectedFields;
        }

        return cleaned;
    }
}
