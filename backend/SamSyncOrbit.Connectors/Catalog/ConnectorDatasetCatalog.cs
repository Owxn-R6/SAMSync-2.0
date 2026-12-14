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

public static class ConnectorDatasetCatalog
{
    public static IReadOnlyList<ConnectorDatasetDefinition> All { get; } =
    [
        new ConnectorDatasetDefinition(
            PlatformType: "ServiceNow",
            DatasetKey: "accounts",
            DisplayName: "ServiceNow Customer Accounts",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "accounts",
            AvailableFields: ["sys_id", "number", "name", "u_account_manager", "sys_updated_on", "u_softcat_code", "city", "country"],
            DefaultSelectedFields: ["sys_id", "number", "name", "u_account_manager", "sys_updated_on"],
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
                "correlation_id", "u_samsync_sync_origin"
            ],
            DefaultSelectedFields:
            [
                "sys_id", "number", "account", "contact", "assigned_to", "priority", "state", "active",
                "assignment_group", "short_description", "description", "close_notes",
                "opened_at", "resolved_at", "closed_at", "opened_by", "sys_updated_on",
                "correlation_id", "u_samsync_sync_origin"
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
                new("opened_at", "shared.cases", "opened_at"),
                new("resolved_at", "shared.cases", "resolved_at"),
                new("closed_at", "shared.cases", "closed_at"),
                new("opened_by", "shared.cases", "servicenow_opened_by_id"),
            ],
            NaturalKey: "servicenow_case_id / case_number"),

        new ConnectorDatasetDefinition(
            PlatformType: "SnowAtlas",
            DatasetKey: "tenants",
            DisplayName: "Snow Atlas Tenants",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "account_identifiers",
            AvailableFields: ["tenantId", "slug", "name", "status", "staleDevices", "quarantineCount", "updatedAt"],
            DefaultSelectedFields: ["tenantId", "slug", "name", "status", "staleDevices", "quarantineCount", "updatedAt"],
            FixedColumnMappings:
            [
                new("tenantId", "shared.account_identifiers", "identifier_value", "identifier_type='snow_atlas_tenant_id'"),
                new("slug", "shared.account_identifiers", "identifier_value", "identifier_type='snow_atlas_slug'"),
                new("name", "shared.account_identifiers", "external_name"),
                new("status", "orbit.platform_checks", "status", "source_platform='SnowAtlas'"),
                new("staleDevices", "orbit.platform_checks", "stale_device_count"),
                new("quarantineCount", "orbit.platform_checks", "quarantine_count"),
            ],
            NaturalKey: "(identifier_type, identifier_value)"),

        new ConnectorDatasetDefinition(
            PlatformType: "SnowAtlas",
            DatasetKey: "devices_summary",
            DisplayName: "Snow Atlas Device Health Summary",
            Direction: "Inbound",
            TargetSchema: "orbit",
            TargetTable: "platform_checks",
            AvailableFields: ["tenantId", "totalDevices", "activeDevices", "staleDevices", "quarantineCount", "extenderAgents", "summary", "updatedAt"],
            DefaultSelectedFields: ["tenantId", "totalDevices", "activeDevices", "staleDevices", "quarantineCount", "extenderAgents", "summary", "updatedAt"],
            FixedColumnMappings:
            [
                new("totalDevices", "orbit.account_metrics_daily", "total_device_count"),
                new("activeDevices", "orbit.account_metrics_daily", "active_device_count"),
                new("staleDevices", "orbit.platform_checks", "stale_device_count"),
                new("staleDevices", "orbit.account_metrics_daily", "stale_device_count"),
                new("quarantineCount", "orbit.platform_checks", "quarantine_count"),
                new("extenderAgents", "orbit.platform_checks", "extender_agents_json"),
                new("summary", "orbit.platform_checks", "summary_json"),
                new("summary", "orbit.account_metrics_daily", "breakdown_json"),
            ],
            NaturalKey: "(account_id, metric_date, source_platform)"),

        new ConnectorDatasetDefinition(
            PlatformType: "SnowAtlas",
            DatasetKey: "users",
            DisplayName: "Snow Atlas Portal Users",
            Direction: "Inbound",
            TargetSchema: "shared",
            TargetTable: "contacts",
            AvailableFields: ["id", "email", "fullName", "role", "username", "lastActiveAt", "tenantId"],
            DefaultSelectedFields: ["id", "email", "fullName", "role", "username", "lastActiveAt", "tenantId"],
            FixedColumnMappings:
            [
                new("email", "shared.contacts", "email"),
                new("fullName", "shared.contacts", "full_name"),
                new("role", "shared.contacts", "account_permission", "Validated against ck_contacts_permission; raw role saved to job_role"),
                new("username", "shared.contacts", "snow_portal_username"),
                new("lastActiveAt", "shared.contacts", "application_last_active_at"),
            ],
            NaturalKey: "(account_id, email) or snow_portal_username"),

        new ConnectorDatasetDefinition(
            PlatformType: "SnowSLM",
            DatasetKey: "customers",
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
            DatasetKey: "health_metrics",
            DisplayName: "Snow SLM Health & DUJ Metrics",
            Direction: "Inbound",
            TargetSchema: "orbit",
            TargetTable: "platform_checks",
            AvailableFields: ["customerId", "totalDevices", "activeDevices", "staleDevices", "quarantineCount", "dujStatus", "details", "updatedAt"],
            DefaultSelectedFields: ["customerId", "totalDevices", "activeDevices", "staleDevices", "quarantineCount", "dujStatus", "details", "updatedAt"],
            FixedColumnMappings:
            [
                new("totalDevices", "orbit.account_metrics_daily", "total_device_count"),
                new("activeDevices", "orbit.account_metrics_daily", "active_device_count"),
                new("staleDevices", "orbit.platform_checks", "stale_device_count"),
                new("quarantineCount", "orbit.platform_checks", "quarantine_count"),
                new("dujStatus", "orbit.platform_checks", "detail_json"),
                new("details", "orbit.platform_checks", "detail_json"),
            ],
            NaturalKey: "(account_id, metric_date, source_platform='SnowSLM')"),

        new ConnectorDatasetDefinition(
            PlatformType: "Aternity",
            DatasetKey: "device_health",
            DisplayName: "Aternity Digital Experience & Device Health",
            Direction: "Inbound",
            TargetSchema: "orbit",
            TargetTable: "platform_checks",
            AvailableFields: ["accountCode", "totalDevices", "activeDevices", "staleDevices", "epmScore", "techHealthScore", "signals", "updatedAt"],
            DefaultSelectedFields: ["accountCode", "totalDevices", "activeDevices", "staleDevices", "epmScore", "techHealthScore", "signals", "updatedAt"],
            FixedColumnMappings:
            [
                new("totalDevices", "orbit.account_metrics_daily", "total_device_count"),
                new("activeDevices", "orbit.account_metrics_daily", "active_device_count"),
                new("staleDevices", "orbit.platform_checks", "stale_device_count"),
                new("epmScore", "orbit.account_metrics_daily", "tech_health_score"),
                new("techHealthScore", "orbit.account_metrics_daily", "tech_health_score"),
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
