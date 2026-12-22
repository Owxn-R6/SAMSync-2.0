using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Documents;

public sealed class DocumentResolveRequest
{
    public Guid? DocumentId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? TemplateId { get; set; }
    public string SourceApp { get; set; } = "samsync";
    public Dictionary<string, string>? CustomFieldsOverride { get; set; }
    public Dictionary<string, bool>? FlagsOverride { get; set; }
    public bool UseSampleDataIfMissing { get; set; }
}

public sealed class DocumentAssetData
{
    public Guid Id { get; set; }
    public string AssetKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ContentType { get; set; } = "image/png";
    public byte[] Bytes { get; set; } = [];

    public string DataUri => Bytes.Length == 0
        ? string.Empty
        : $"data:{ContentType};base64,{Convert.ToBase64String(Bytes)}";
}

public sealed class DocumentRowContext
{
    public Dictionary<string, string> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, IReadOnlyList<DocumentRowContext>> NestedCollections { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string Get(string key, string fallback = "")
        => Fields.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val) ? val : fallback;
}

public sealed class RecommendationItem
{
    public string Severity { get; set; } = "Medium";
    public string Title { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

public sealed class DocumentRenderContext
{
    public Dictionary<string, string> Scalars { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> Flags { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, IReadOnlyList<DocumentRowContext>> Collections { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DocumentAssetData> Assets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomFields { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Guided-question answers that drive ShowWhen rules and {{answers.key}} placeholders.</summary>
    public Dictionary<string, List<string>> Answers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RecommendationItem> Recommendations { get; } = [];

    public string ResolveScalar(string key, string fallback = "")
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return fallback;
        }

        if (Scalars.TryGetValue(key, out var val))
        {
            return val;
        }

        if (key.StartsWith("custom.", StringComparison.OrdinalIgnoreCase))
        {
            var customKey = key[7..];
            if (CustomFields.TryGetValue(customKey, out var customVal))
            {
                return customVal;
            }
        }

        return CustomFields.TryGetValue(key, out var directCustom) ? directCustom : fallback;
    }

    public bool GetFlag(string? key, bool defaultValue = false)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return defaultValue;
        }

        return Flags.TryGetValue(key, out var val) ? val : defaultValue;
    }

    public IReadOnlyList<DocumentRowContext> GetCollection(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return [];
        }

        return Collections.TryGetValue(key, out var rows) ? rows : [];
    }

    public DocumentAssetData? ResolveAsset(string? keyOrId)
    {
        if (string.IsNullOrWhiteSpace(keyOrId))
        {
            return null;
        }

        return Assets.TryGetValue(keyOrId, out var asset) ? asset : null;
    }
}

public sealed class DocumentModelInput
{
    public Guid? DocumentId { get; set; }
    /// <summary>The only source of the health and engagement scores.</summary>
    public OrbitIndicators? Orbit { get; set; }
    public Guid? AccountId { get; set; }
    public string DocumentTitle { get; set; } = "SAMSync Technical Document";
    public string DocumentDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string DocumentStatus { get; set; } = "Draft";
    /// <summary>major.minor; a new draft is 1.0. Generation overrides it with the snapshot's next version.</summary>
    public string DocumentVersion { get; set; } = "1.0";
    public string DocumentFormat { get; set; } = "Classic Snow Healthcheck";
    public string Sensitivity { get; set; } = "External";
    public string IntroductionText { get; set; } = "This document summarises the current configuration, technical findings, and recommended next steps.";

    public string CustomerName { get; set; } = "Sample Customer Ltd";
    public string PlatformType { get; set; } = "Snow License Manager";
    public string AccountManager { get; set; } = string.Empty;
    public int DeviceCount { get; set; }
    public string RenewalDate { get; set; } = string.Empty;

    public string ConsultantName { get; set; } = "SAM Consultant";
    public string ConsultantDate { get; set; } = string.Empty;
    public string ConsultantSignature { get; set; } = string.Empty;
    public string ProjectOrderRef { get; set; } = string.Empty;
    public decimal InHoursDays { get; set; }
    public decimal OutOfHoursDays { get; set; }
    public string ActualDates { get; set; } = string.Empty;
    public string ProjectComments { get; set; } = string.Empty;

    public string PortalUrl { get; set; } = string.Empty;
    public string PortalAuthMethod { get; set; } = "SSO";
    public int InventoriedDevices { get; set; }
    public int LicensedDevices { get; set; }
    public string LicenseCompleteness { get; set; } = "100%";
    public int CompliantApplications { get; set; }
    public int OverlicensedApplications { get; set; }
    public int UnderlicensedApplications { get; set; }
    public int SupportCases12m { get; set; }

    public Dictionary<string, bool> Flags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ExtraScalars { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> Answers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<DocumentRowContext> Products { get; set; } = [];
    public List<DocumentRowContext> Tasks { get; set; } = [];
    public List<RecommendationItem> Recommendations { get; set; } = [];
    public List<DocumentRowContext> Servers { get; set; } = [];
    public List<DocumentRowContext> Currencies { get; set; } = [];
    public List<DocumentRowContext> Users { get; set; } = [];
    public List<DocumentRowContext> Agents { get; set; } = [];
    public List<DocumentRowContext> Connectors { get; set; } = [];
    public List<DocumentRowContext> OrbitPlatformChecks { get; set; } = [];
    public List<DocumentRowContext> OrbitSignals { get; set; } = [];
    public List<DocumentRowContext> OrbitMetrics { get; set; } = [];
    public List<DocumentAssetData> Assets { get; set; } = [];
}

public sealed record VariableDefinition(
    string Key,
    string Category,
    string Description,
    IReadOnlyList<string> LegacyAliases,
    string ExampleValue);

public sealed record FlagDefinition(
    string Key,
    string LegacyTag,
    string ModuleName,
    string Description);

public sealed record CollectionDefinition(
    string Key,
    IReadOnlyList<string> LegacyAliases,
    string Description,
    IReadOnlyList<string> Fields);

public sealed record VariableCatalog(
    IReadOnlyList<VariableDefinition> Variables,
    IReadOnlyList<FlagDefinition> Flags,
    IReadOnlyList<CollectionDefinition> Collections,
    IReadOnlyList<string> AllLegacyFieldTags,
    IReadOnlyList<string> AllLegacySectionTags);

public sealed class DocumentDataResolver
{
    // Exact 211 non-section tags cataloged in POWERAPPS_REFERENCE.md §5
    public static readonly IReadOnlyList<string> AllLegacyFieldTags =
    [
        "Agent_AdditionalPackagesRequired",
        "Agent_ConfigName",
        "Agent_EndpointAddress",
        "Agent_LoggingLevel",
        "Agent_MeteringDays",
        "Agent_MeteringTimings",
        "Agent_OS_Name",
        "Agent_ProxyAddress",
        "agent_rows",
        "Agent_SaaSMetering",
        "Agent_SiteName",
        "Agent_SpecificExcludeLocations",
        "Agent_SpecificIncludeFileType",
        "Agent_SpecificIncludeLocations",
        "Agent_SSLCertificate",
        "Agent_SSLVerify",
        "Atlas_ADDiscoveryPeriod",
        "Atlas_AllowlistFileExtensions",
        "Atlas_CheckIfExternalLicenseIDUnique",
        "Atlas_DataVisibilityBasedOnOrganizationStructure",
        "Atlas_DataVisibilityBasedOnOrgStructure",
        "Atlas_DaysBeforeRemovingInactiveDatacenters",
        "Atlas_DenylistFileExtensions",
        "Atlas_DeviceQuarantineDays",
        "Atlas_DeviceQuarantineDeleteAction",
        "Atlas_DeviceQuarantineDeleteActive",
        "Atlas_DeviceQuarantineDeleteDays",
        "Atlas_EnableAllowListApplications",
        "Atlas_EnableAnonymousUserManagement",
        "Atlas_ExcludeMostFrequentUser",
        "Atlas_ExcludeMostRecentUser",
        "Atlas_ExternalAccessEnabled",
        "Atlas_ExternalLicenseIDUnique",
        "Atlas_HistoricSoftwareUsageMetering",
        "Atlas_HistoricUserLoginDataRetentionPeriod",
        "Atlas_PortalAuthentication",
        "Atlas_RemoteDeviceDeleteDays",
        "Atlas_RemoteDeviceQuarantineDays",
        "Atlas_RemoteDeviceQuarantineDelete",
        "Atlas_SaveIncompleteLicenses",
        "Atlas_UserAccountExclusions",
        "Atlas_UserQuarantineDays",
        "Atlas_UserQuarantineDeleteActive",
        "Atlas_UserQuarantineDeleteDays",
        "BuildServerSpec",
        "connector_rows",
        "consultant_name",
        "Customer_Name",
        "customer_name",
        "Device_Count",
        "Document_AddressAndPort",
        "Document_AgentInstallationsCount",
        "Document_AgentName",
        "Document_AggregationTest",
        "Document_AllowlistedApplicationsUsage",
        "Document_AllowlistedApplicationsUsageCount",
        "Document_ApplicationsInstalledOnDenylistCount",
        "Document_ApplicationsShownWithinPortalCount",
        "Document_ApplicationVersion",
        "Document_CloudApplicationMeteringUsage",
        "Document_CloudApplicationMeteringUsageCount",
        "Document_CloudBasedApplicationsCount",
        "Document_Comment",
        "Document_CompliantApplicationsCount",
        "Document_ConnectorComment",
        "Document_ConnectorName",
        "Document_ConsultantDate",
        "Document_ConsultantName",
        "Document_ConsultantSignature",
        "Document_CurrencyBase",
        "Document_CurrencyDescription",
        "Document_CurrencyName",
        "Document_CurrencyRAG",
        "Document_CurrencyRate",
        "Document_CustomCompareValuesUsage",
        "Document_CustomCompareValuesUsageCount",
        "Document_CustomObjectsUsage",
        "Document_CustomObjectsUsageCount",
        "document_date",
        "Document_DatesActual",
        "Document_DaysProjected",
        "Document_DeleteOldFiles",
        "Document_DenylistedApplicationsUsage",
        "Document_DenylistedApplicationsUsageCount",
        "Document_Domain",
        "Document_DriveStorage",
        "Document_EnableSoftwareRecognitionUpdates",
        "Document_ExpiredAgreementsCount",
        "Document_Header",
        "Document_Introduction",
        "Document_InventoriedDataCentresCount",
        "Document_InventoriedDevicesCount",
        "Document_InventoriedVirtualMachinesCount",
        "Document_LastRan",
        "Document_LoggingLevel",
        "Document_MaxFileSize",
        "Document_NonInventoriedDevicesCount",
        "Document_NotificationsUsage",
        "Document_NotificationsUsageCount",
        "Document_NotInventoriedVirtualMachinesCount",
        "Document_OperatingSystem",
        "Document_OutOfSupportOperatingSystemsCount",
        "Document_OverLicensedApplicationsCount",
        "Document_ProjectComments",
        "Document_ProxyAddress",
        "Document_RAGColour",
        "Document_RAM",
        "Document_Schedule",
        "Document_SchedulingAggregation",
        "document_sensitivity",
        "Document_ServerApplicationVersion",
        "Document_ServerName",
        "Document_ServerPurpose",
        "Document_ServerSpecificationRAG",
        "Document_ServerSpecifications",
        "Document_ServerSpecificationsComment",
        "Document_ServerVersionComment",
        "Document_SIMVersion",
        "Document_Sitename",
        "Document_SLMTest",
        "Document_SMACCAutoUpdates",
        "Document_SnowInventoryServerAutoUpdates",
        "Document_SnowLicenseManagerAutoUpdates",
        "document_status",
        "Document_SupportedAgentValue",
        "Document_Task",
        "Document_TaskVersion",
        "document_title",
        "Document_UnderLicensedApplicationsCount",
        "Document_UniqueAgreementsCount",
        "Document_UniqueLicensesCount",
        "Document_UseDefaultProxySettings",
        "Document_UseOfflineMode",
        "Document_Username",
        "Document_vCPU",
        "HealthCheckServerSpec",
        "HealthCheckServerSpecComment",
        "HighPriority",
        "HighPriorityImprovements",
        "introduction_text",
        "Inventoried_Devices",
        "License_Completeness",
        "Licensed_Devices",
        "LowPriority",
        "LowPriorityImprovements",
        "MediumPriority",
        "MediumPriorityImprovements",
        "Platform_Type",
        "Product",
        "Product_State",
        "ProductName",
        "ProductsServices",
        "ProductState",
        "ProjectChecklist",
        "ProjectComments",
        "ProjectCommentTable",
        "ProjectSignoff",
        "ProjectTasks",
        "RecommendationRows",
        "Renewal_Date",
        "RenewalDate",
        "Rows_Currency_Buildtable",
        "Rows_Currency_Healthcheck",
        "Rows_CurrentServer_VersionComment",
        "Rows_CustomerOverview_Products",
        "Rows_ProjectChecklist_Tasks",
        "Rows_Server_Buildtable",
        "Rows_Server_Healthcheck",
        "Rows_Server_PurposeVersion_Build",
        "Rows_ServerPurposeVersions",
        "Rows_ServerSpecificationComment",
        "ServerAppVersion",
        "ServerCPU",
        "ServerOS",
        "ServerRAM",
        "ServerStorage",
        "ServerUse",
        "SLM_AD_DeviceDiscovery",
        "SLM_AD_Discovery",
        "SLM_AD_DiscoveryPeriod",
        "SLM_AD_UserDiscovery",
        "SLM_AutoGenerateDatacenters",
        "SLM_CloudMetering",
        "SLM_ComplianceCleanup_Active",
        "SLM_ComplianceCleanup_Months",
        "SLM_DeviceQuarantine_Active",
        "SLM_DeviceQuarantine_Days",
        "SLM_DeviceQuarantine_ManagementAction",
        "SLM_DeviceQuarantine_ManagementActionDays",
        "SLM_MinimumHostsToAutoGenerateAsDataCentre",
        "SLM_PortalAuthentication",
        "SLM_PortalURL",
        "SLM_Quarantine_Active",
        "SLM_Quarantine_Days",
        "SLM_Quarantine_DeleteAction",
        "SLM_Quarantine_DeleteActive",
        "SLM_Quarantine_DeleteDays",
        "SLM_UserQuarantine_Active",
        "SLM_UserQuarantine_Days",
        "SLM_UserQuarantine_DeleteActive",
        "SLM_UserQuarantine_DeleteDays",
        "SLMPlatformSettingsBuild",
        "SLMPlatformSettingsHeader",
        "SLMPortalAuthentication",
        "Support_Cases",
        "TotalInventory",
        "TotalLicensed",
        "users_role",
        "users_rows",
        "users_status",
        "users_username"
    ];

    // Exact 37 Section/TOC tags cataloged in POWERAPPS_REFERENCE.md §5
    public static readonly IReadOnlyList<string> AllLegacySectionTags =
    [
        "Section_Document_CurrencyManagement_BuildTable",
        "Section_Document_CurrencyManagement_Header",
        "Section_Document_CurrencyManagement_Healthcheck",
        "Section_Document_CustomerOverview",
        "Section_Document_ProjectChecklist_Comments",
        "Section_Document_ProjectChecklist_Header",
        "Section_Document_ProjectChecklist_SignOff",
        "Section_Document_ProjectChecklist_Table",
        "Section_Document_Recommendations_Advice",
        "Section_Document_ServerList_BuildTable",
        "Section_Document_ServerList_Header",
        "Section_Document_ServerList_Healthcheck",
        "Section_Document_SIMConfiguration_BuildTable",
        "Section_Document_SIMConfiguration_Header",
        "Section_Document_SIMConnectorConfiguration_BuildTable",
        "Section_Document_SIMConnectorConfiguration_Healthcheck",
        "Section_Document_SnowAgentOverview_BuildTable",
        "Section_Document_SnowAgentOverview_Header",
        "Section_Document_SnowAgentRecord_BuildTable",
        "Section_Document_SnowAgentsOverview_Healthcheck",
        "Section_Document_SnowApplicationsLicensesAgreements_AppTable",
        "Section_Document_SnowApplicationsLicensesAgreements_Header",
        "Section_Document_SnowApplicationsLicensesAgreements_LicenseTable",
        "Section_Document_SnowAtlasPlatformConfigurations_BuildTable",
        "Section_Document_SnowAtlasPlatformConfigurations_Header",
        "Section_Document_SnowAtlasPlatformConfigurations_Healthcheck",
        "Section_Document_SnowInventoryOverview_HealthcheckTable",
        "Section_Document_SnowPlatformConfigurations_BuildTable",
        "Section_Document_SnowPlatformConfigurations_Header",
        "Section_Document_SnowPlatformConfigurations_Healthcheck",
        "Section_Document_SnowPlatformUsers_BuildTable",
        "Section_Document_SnowPlatformUsers_Header",
        "Section_Document_SnowPlatformUsers_Healthcheck",
        "Section_Document_SnowProductUtilisation_Table",
        "Section_Document_SUSConfiguration_BuildTable",
        "Section_Document_SUSConfiguration_Header",
        "Section_Document_TableOfContents_Rows"
    ];

    public async Task<DocumentRenderContext> ResolveAsync(
        PlatformDbContext db,
        DocumentResolveRequest request,
        CancellationToken ct = default)
    {
        SamDocumentEntity? doc = null;
        if (request.DocumentId is Guid docId)
        {
            doc = await db.Documents.AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == docId && d.ArchivedAt == null, ct);
        }

        var accountId = request.AccountId ?? doc?.AccountId;

        SharedAccount? account = null;
        SamAccountProfile? profile = null;
        string platformType = "Snow License Manager";
        if (accountId is Guid aid)
        {
            account = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == aid && a.ArchivedAt == null, ct);
            profile = await db.AccountProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.AccountId == aid && p.ArchivedAt == null, ct);
            if (profile?.PlatformLookupId is Guid pid)
            {
                platformType = await db.LookupCatalog.AsNoTracking()
                    .Where(l => l.Id == pid)
                    .Select(l => l.DisplayName)
                    .FirstOrDefaultAsync(ct) ?? platformType;
            }
        }

        SharedUser? consultant = null;
        if (doc?.ConsultantUserId is Guid cid)
        {
            consultant = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == cid && u.ArchivedAt == null, ct);
        }

        SamConsultancyProject? project = null;
        if (doc?.ProjectId is Guid projId)
        {
            project = await db.ConsultancyProjects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == projId && p.ArchivedAt == null, ct);
        }
        else if (accountId is Guid aidProj)
        {
            project = await db.ConsultancyProjects.AsNoTracking()
                .Where(p => p.AccountId == aidProj && p.ArchivedAt == null)
                .OrderByDescending(p => p.UpdatedAt)
                .FirstOrDefaultAsync(ct);
        }

        var tasksQuery = db.ConsultancyTasks.AsNoTracking().Where(t => t.ArchivedAt == null);
        List<SamConsultancyTask> tasks = [];
        if (doc is not null)
        {
            tasks = await tasksQuery
                .Where(t => t.DocumentId == doc.Id || (doc.ProjectId != null && t.ProjectId == doc.ProjectId))
                .OrderBy(t => t.CreatedAt)
                .ToListAsync(ct);
        }
        else if (project is not null)
        {
            tasks = await tasksQuery
                .Where(t => t.ProjectId == project.Id)
                .OrderBy(t => t.CreatedAt)
                .ToListAsync(ct);
        }

        var recommendations = doc is not null
            ? await db.DocumentRecommendations.AsNoTracking()
                .Where(r => r.DocumentId == doc.Id && r.ArchivedAt == null)
                .OrderBy(r => r.SortOrder)
                .ToListAsync(ct)
            : [];

        List<SamMasterServer> servers = [];
        if (accountId is Guid aidSrv)
        {
            servers = await db.MasterServers.AsNoTracking()
                .Where(s => s.ArchivedAt == null && (s.AccountId == aidSrv || (doc != null && s.LatestDocumentId == doc.Id)))
                .OrderBy(s => s.ServerName)
                .ToListAsync(ct);
        }
        else if (doc is not null)
        {
            servers = await db.MasterServers.AsNoTracking()
                .Where(s => s.ArchivedAt == null && s.LatestDocumentId == doc.Id)
                .OrderBy(s => s.ServerName)
                .ToListAsync(ct);
        }

        var contacts = accountId is Guid aidContacts
            ? await db.Contacts.AsNoTracking()
                .Where(c => c.AccountId == aidContacts && c.ArchivedAt == null)
                .OrderBy(c => c.FullName)
                .ToListAsync(ct)
            : [];

        var accountProducts = accountId is Guid aidProd
            ? await db.AccountProducts.AsNoTracking()
                .Where(ap => ap.AccountId == aidProd && ap.ArchivedAt == null)
                .ToListAsync(ct)
            : [];
        var productIds = accountProducts.Select(ap => ap.ProductId).Distinct().ToList();
        var productsById = productIds.Count > 0
            ? await db.Products.AsNoTracking()
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct)
            : new Dictionary<Guid, SharedProduct>();

        var openCasesCount = accountId is Guid aidCases
            ? await db.Cases.AsNoTracking()
                .CountAsync(c => c.AccountId == aidCases && c.ArchivedAt == null && c.OpenedAt >= DateTimeOffset.UtcNow.AddMonths(-12), ct)
            : 0;

        var connectorRecords = accountId is Guid aidConn
            ? await db.ConnectorRecords.AsNoTracking()
                .Where(cr => cr.AccountId == aidConn && cr.ArchivedAt == null)
                .OrderByDescending(cr => cr.SyncedAt)
                .Take(100)
                .ToListAsync(ct)
            : [];

        // ORBIT telemetry (correlated in-memory via AccountId; zero cross-schema FKs)
        var platformChecks = accountId is Guid aidChecks
            ? await db.OrbitPlatformChecks.AsNoTracking()
                .Where(c => c.AccountId == aidChecks)
                .OrderByDescending(c => c.CheckedAt)
                .Take(10)
                .ToListAsync(ct)
            : [];

        var orbitSignals = accountId is Guid aidSig
            ? await db.OrbitSignals.AsNoTracking()
                .Where(s => s.AccountId == aidSig)
                .OrderByDescending(s => s.DetectedAt)
                .Take(25)
                .ToListAsync(ct)
            : [];

        var orbitMetrics = accountId is Guid aidMet
            ? await db.OrbitAccountMetricsDaily.AsNoTracking()
                .Where(m => m.AccountId == aidMet)
                .OrderByDescending(m => m.MetricDate)
                .Take(30)
                .ToListAsync(ct)
            : [];

        // Load all active raster document assets for inline rendering
        var dbAssets = await db.DocumentAssets.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .ToListAsync(ct);

        if (doc is null && account is null && request.UseSampleDataIfMissing)
        {
            var sample = CreateSampleModelInput(request.SourceApp);
            foreach (var asset in dbAssets)
            {
                sample.Assets.Add(MapAsset(asset));
            }
            var sampleCtx = ResolveFromModel(sample);
            ApplyOverrides(sampleCtx, request);
            return sampleCtx;
        }

        // The InMemory database has no ORBIT view to read.
        var orbit = account is not null && db.Database.IsRelational()
            ? await OrbitIndicatorReader.ReadAsync(db.Database.GetDbConnection(), account.Name, ct)
            : null;

        var input = new DocumentModelInput
        {
            Orbit = orbit,
            DocumentId = doc?.Id ?? request.DocumentId,
            AccountId = accountId,
            DocumentTitle = doc?.DocumentName ?? (account is not null ? $"{account.Name} — {(request.SourceApp == "orbit" ? "ORBIT QBR Pack" : "Technical Report")}" : "Untitled Document"),
            DocumentDate = (doc?.DocumentDate ?? DateOnly.FromDateTime(DateTime.UtcNow)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DocumentStatus = doc?.Status ?? "Draft",
            DocumentFormat = doc?.DocumentFormat ?? (request.SourceApp == "orbit" ? "ORBIT QBR Pack" : "Classic Snow Healthcheck"),
            Sensitivity = "External",
            CustomerName = account?.Name ?? "Customer",
            PlatformType = platformType,
            AccountManager = account?.AccountManager ?? string.Empty,
            DeviceCount = profile?.DeviceCount ?? 0,
            RenewalDate = profile?.NextRenewalDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            ConsultantName = consultant?.FullName ?? "SAM Consultant",
            ConsultantDate = (doc?.DocumentDate ?? DateOnly.FromDateTime(DateTime.UtcNow)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ConsultantSignature = consultant?.SignatureBlobUri ?? consultant?.FullName ?? string.Empty,
            ProjectOrderRef = project?.OrderRef ?? string.Empty,
            InHoursDays = doc?.InHoursDays ?? 0,
            OutOfHoursDays = doc?.OutOfHoursDays ?? 0,
            PortalUrl = doc?.PortalUrl ?? string.Empty,
            PortalAuthMethod = doc?.PortalAuthMethod ?? "SSO",
            InventoriedDevices = doc?.InventoriedDevices ?? 0,
            CompliantApplications = doc?.CompliantApplications ?? 0,
            OverlicensedApplications = doc?.OverlicensedApplications ?? 0,
            UnderlicensedApplications = doc?.UnderlicensedApplications ?? 0,
            SupportCases12m = (doc?.SupportCases12m ?? 0) > 0 ? doc!.SupportCases12m : openCasesCount
        };

        // Parse JSON columns on SamDocumentEntity
        if (doc is not null)
        {
            MergeFlagsFromJson(doc.SectionFlagsJson, input.Flags, input.PlatformType);
            MergeDictionaryFromJson(doc.SignoffJson, input.ExtraScalars);
            MergeDictionaryFromJson(doc.AssessmentMetricsJson, input.ExtraScalars);
            MergeDictionaryFromJson(doc.CustomFieldsJson, input.CustomFields);
            MergeCurrenciesFromJson(doc.CurrenciesJson, input.Currencies);
            MergeAgentsFromJson(doc.AgentsJson, input.Agents, input.ExtraScalars);
        }

        // Products & Connectors
        var includedProductIds = ParseGuidSet(doc?.IncludedProductIdsJson);
        foreach (var ap in accountProducts)
        {
            if (includedProductIds.Count > 0 && !includedProductIds.Contains(ap.ProductId))
            {
                continue;
            }

            productsById.TryGetValue(ap.ProductId, out var prod);
            var prodName = prod?.ProductName ?? "Snow Product";
            var state = ap.PassedAggregationTest && ap.PassedPortalTest
                ? "Active / Healthy"
                : ap.PassedPortalTest || ap.PassedAggregationTest
                    ? "Partial"
                    : "Pending Verification";

            if (prod?.IsConnector == true)
            {
                var connRow = new DocumentRowContext();
                connRow.Fields["Document_ConnectorName"] = prodName;
                connRow.Fields["name"] = prodName;
                connRow.Fields["Document_Schedule"] = ap.Schedule ?? "Scheduled";
                connRow.Fields["schedule"] = ap.Schedule ?? "Scheduled";
                connRow.Fields["Document_LastRan"] = ap.UpdatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                connRow.Fields["lastRan"] = ap.UpdatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                connRow.Fields["Document_SLMTest"] = ap.PassedPortalTest ? "Green" : "Amber";
                connRow.Fields["slmTest"] = ap.PassedPortalTest ? "Green" : "Amber";
                connRow.Fields["Document_AggregationTest"] = ap.PassedAggregationTest ? "Green" : "Red";
                connRow.Fields["aggregationTest"] = ap.PassedAggregationTest ? "Green" : "Red";
                connRow.Fields["Document_ConnectorComment"] = ap.TestingNote ?? string.Empty;
                connRow.Fields["comment"] = ap.TestingNote ?? string.Empty;
                input.Connectors.Add(connRow);
            }
            else
            {
                var prodRow = new DocumentRowContext();
                prodRow.Fields["ProductName"] = prodName;
                prodRow.Fields["Product"] = prodName;
                prodRow.Fields["Product_State"] = state;
                prodRow.Fields["ProductState"] = state;
                prodRow.Fields["OrderRef"] = ap.OrderRef ?? string.Empty;
                prodRow.Fields["QuickStats"] = string.IsNullOrWhiteSpace(ap.OrderRef) ? state : $"{state} ({ap.OrderRef})";
                input.Products.Add(prodRow);
            }
        }

        // Enrich connectors from shared.connector_records if none found via accountProducts
        if (input.Connectors.Count == 0 && connectorRecords.Count > 0)
        {
            foreach (var cr in connectorRecords.Take(20))
            {
                var connRow = new DocumentRowContext();
                connRow.Fields["Document_ConnectorName"] = $"{cr.PlatformType}: {cr.DatasetKey}";
                connRow.Fields["name"] = $"{cr.PlatformType}: {cr.DatasetKey}";
                connRow.Fields["Document_Schedule"] = "Automated Sync";
                connRow.Fields["schedule"] = "Automated Sync";
                connRow.Fields["Document_LastRan"] = cr.SyncedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                connRow.Fields["lastRan"] = cr.SyncedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                connRow.Fields["Document_SLMTest"] = "Green";
                connRow.Fields["slmTest"] = "Green";
                connRow.Fields["Document_AggregationTest"] = "Green";
                connRow.Fields["aggregationTest"] = "Green";
                connRow.Fields["Document_ConnectorComment"] = cr.ExternalId;
                connRow.Fields["comment"] = cr.ExternalId;
                input.Connectors.Add(connRow);
            }
        }

        // Tasks
        foreach (var t in tasks)
        {
            var row = new DocumentRowContext();
            row.Fields["Document_Task"] = t.TaskName;
            row.Fields["task"] = t.TaskName;
            row.Fields["Document_TaskVersion"] = t.EstimatedHours > 0 ? $"{t.EstimatedHours}h" : "Standard";
            row.Fields["version"] = row.Fields["Document_TaskVersion"];
            row.Fields["completed"] = t.StatusCode;
            row.Fields["status"] = t.StatusCode;
            input.Tasks.Add(row);
        }

        // Recommendations
        foreach (var r in recommendations)
        {
            input.Recommendations.Add(new RecommendationItem
            {
                Severity = NormalizeSeverity(r.Severity),
                Title = r.Title,
                Comment = r.Comment,
                SortOrder = r.SortOrder
            });
        }

        // Servers + nested Rows_ServerPurposeVersions
        foreach (var s in servers)
        {
            var sRow = new DocumentRowContext();
            sRow.Fields["Document_ServerName"] = s.ServerName;
            sRow.Fields["serverName"] = s.ServerName;
            sRow.Fields["ServerUse"] = s.ServerPurpose;
            sRow.Fields["Document_ServerPurpose"] = s.ServerPurpose;
            sRow.Fields["ServerAppVersion"] = s.AppVersion ?? "N/A";
            sRow.Fields["Document_ApplicationVersion"] = s.AppVersion ?? "N/A";
            sRow.Fields["Document_ServerApplicationVersion"] = s.AppVersion ?? "N/A";
            sRow.Fields["ServerOS"] = s.OperatingSystem ?? string.Empty;
            sRow.Fields["Document_OperatingSystem"] = s.OperatingSystem ?? string.Empty;
            sRow.Fields["ServerCPU"] = s.CpuSpec ?? string.Empty;
            sRow.Fields["Document_vCPU"] = s.CpuSpec ?? string.Empty;
            sRow.Fields["ServerRAM"] = s.RamGb > 0 ? $"{s.RamGb} GB" : string.Empty;
            sRow.Fields["Document_RAM"] = sRow.Fields["ServerRAM"];
            sRow.Fields["ServerStorage"] = s.DiskStorageSummary ?? string.Empty;
            sRow.Fields["Document_DriveStorage"] = s.DiskStorageSummary ?? string.Empty;
            sRow.Fields["Document_ServerSpecifications"] = $"{s.OperatingSystem ?? "OS N/A"} | {s.CpuSpec ?? "CPU N/A"} | {s.RamGb} GB RAM | {s.DiskStorageSummary ?? "Storage N/A"}";
            sRow.Fields["Document_ServerSpecificationRAG"] = s.HwSpecRag;
            sRow.Fields["hwSpecRag"] = s.HwSpecRag;
            sRow.Fields["Document_ServerSpecificationsComment"] = s.HwSpecComment ?? string.Empty;
            sRow.Fields["Document_ServerVersionComment"] = s.AppVersionComment ?? string.Empty;
            sRow.Fields["appVersionRag"] = s.AppVersionRag;
            sRow.Fields["overallRag"] = s.OverallRag;

            var nested = BuildPurposeVersions(s);
            sRow.NestedCollections["purposeVersions"] = nested;
            sRow.NestedCollections["Rows_ServerPurposeVersions"] = nested;
            sRow.NestedCollections["Rows_Server_PurposeVersion_Build"] = nested;
            input.Servers.Add(sRow);
        }

        // Users (from contacts)
        foreach (var c in contacts)
        {
            var uRow = new DocumentRowContext();
            var username = !string.IsNullOrWhiteSpace(c.SnowPortalUsername) ? c.SnowPortalUsername : c.Email ?? c.FullName;
            uRow.Fields["users_username"] = username;
            uRow.Fields["username"] = username;
            uRow.Fields["fullName"] = c.FullName;
            uRow.Fields["users_role"] = c.AccountPermission ?? c.JobRole ?? "Standard";
            uRow.Fields["role"] = uRow.Fields["users_role"];
            var status = c.ApplicationLastActiveAt is not null ? "Active" : "Invited";
            uRow.Fields["users_status"] = status;
            uRow.Fields["status"] = status;
            uRow.Fields["rag"] = c.ApplicationLastActiveAt is not null ? "Green" : "Amber";
            input.Users.Add(uRow);
        }

        // ORBIT collections
        foreach (var chk in platformChecks)
        {
            var cRow = new DocumentRowContext();
            cRow.Fields["sourcePlatform"] = chk.SourcePlatform;
            cRow.Fields["status"] = chk.Status;
            cRow.Fields["rag"] = MapStatusToRag(chk.Status);
            cRow.Fields["checkedAt"] = chk.CheckedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            cRow.Fields["staleDeviceCount"] = chk.StaleDeviceCount.ToString(CultureInfo.InvariantCulture);
            cRow.Fields["quarantineCount"] = chk.QuarantineCount.ToString(CultureInfo.InvariantCulture);
            input.OrbitPlatformChecks.Add(cRow);
        }

        foreach (var sig in orbitSignals)
        {
            var sigRow = new DocumentRowContext();
            sigRow.Fields["signalKey"] = sig.SignalKey;
            sigRow.Fields["title"] = sig.Title;
            sigRow.Fields["severity"] = sig.Severity;
            sigRow.Fields["rag"] = sig.Severity;
            sigRow.Fields["status"] = sig.Status;
            sigRow.Fields["recommendedAction"] = sig.RecommendedAction ?? string.Empty;
            sigRow.Fields["detectedAt"] = sig.DetectedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            input.OrbitSignals.Add(sigRow);
        }

        foreach (var met in orbitMetrics)
        {
            var mRow = new DocumentRowContext();
            mRow.Fields["metricDate"] = met.MetricDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            mRow.Fields["sourcePlatform"] = met.SourcePlatform;
            mRow.Fields["totalDeviceCount"] = met.TotalDeviceCount.ToString(CultureInfo.InvariantCulture);
            mRow.Fields["activeDeviceCount"] = met.ActiveDeviceCount.ToString(CultureInfo.InvariantCulture);
            mRow.Fields["staleDeviceCount"] = met.StaleDeviceCount.ToString(CultureInfo.InvariantCulture);
            // ORBIT keeps no daily history here; the keys stay so saved templates still resolve.
            mRow.Fields["techHealthScore"] = "N/A";
            mRow.Fields["engagementScore"] = "N/A";
            input.OrbitMetrics.Add(mRow);
        }

        foreach (var asset in dbAssets)
        {
            input.Assets.Add(MapAsset(asset));
        }

        // Map the document tabs (sign-off, customer overview, SMACC and Atlas settings) onto
        // the template tags. This runs last because the sign-off checklist replaces the
        // project's task list and the overview figures override the account's.
        if (doc is not null)
        {
            DocumentTabContentProjector.Apply(doc.SignoffJson, input);
            DocumentTabContentProjector.Apply(doc.AssessmentMetricsJson, input);
        }
        input.LicenseCompleteness = ComputeLicenseCompleteness(input.InventoriedDevices, input.LicensedDevices);

        var ctx = ResolveFromModel(input);
        ApplyOverrides(ctx, request);
        return ctx;
    }

    public DocumentRenderContext ResolveFromModel(DocumentModelInput input)
    {
        var ctx = new DocumentRenderContext();

        // 1. Pre-seed ALL 211 legacy tags so every lookup resolves cleanly without missing keys
        foreach (var tag in AllLegacyFieldTags)
        {
            ctx.Scalars[tag] = string.Empty;
        }

        // 2. Populate core document, account, project, consultant fields
        var totalDays = input.InHoursDays + input.OutOfHoursDays;
        var totalDaysStr = totalDays.ToString("0.##", CultureInfo.InvariantCulture);

        SetScalar(ctx, input.DocumentTitle, "document_title", "document.title", "Document_Header");
        SetScalar(ctx, input.DocumentDate, "document_date", "document.date", "Document_ConsultantDate");
        SetScalar(ctx, input.DocumentStatus, "document_status", "document.status");
        SetScalar(ctx, input.DocumentVersion, "document_version", "document.version");
        SetScalar(ctx, input.DocumentFormat, "document.format", "document.type");
        SetScalar(ctx, input.Sensitivity, "document_sensitivity", "document.sensitivity");
        SetScalar(ctx, input.IntroductionText, "Document_Introduction", "introduction_text", "document.introduction");
        SetScalar(ctx, input.DocumentId?.ToString() ?? string.Empty, "document.id");

        SetScalar(ctx, input.CustomerName, "Customer_Name", "customer_name", "account.name");
        SetScalar(ctx, input.PlatformType, "Platform_Type", "account.platformType");
        SetScalar(ctx, input.AccountManager, "account.accountManager");
        SetScalar(ctx, input.DeviceCount.ToString(CultureInfo.InvariantCulture), "Device_Count", "account.deviceCount");
        SetScalar(ctx, input.RenewalDate, "Renewal_Date", "RenewalDate", "account.renewalDate");
        SetScalar(ctx, input.AccountId?.ToString() ?? string.Empty, "account.id");

        SetScalar(ctx, input.ConsultantName, "consultant_name", "Document_ConsultantName", "consultant.name");
        SetScalar(ctx, string.IsNullOrWhiteSpace(input.ConsultantDate) ? input.DocumentDate : input.ConsultantDate, "Document_ConsultantDate", "consultant.date");
        SetScalar(ctx, string.IsNullOrWhiteSpace(input.ConsultantSignature) ? input.ConsultantName : input.ConsultantSignature, "Document_ConsultantSignature", "consultant.signature");
        SetScalar(ctx, input.ProjectOrderRef, "project.orderRef");
        SetScalar(ctx, totalDaysStr, "Document_DaysProjected", "project.daysProjected");
        SetScalar(ctx, input.ActualDates, "Document_DatesActual", "project.datesActual");
        SetScalar(ctx, input.ProjectComments, "Document_ProjectComments", "ProjectComments", "project.comments");

        // 3. Portal & Assessment Metrics
        SetScalar(ctx, input.PortalUrl, "SLM_PortalURL", "smacc.portalUrl", "atlas.portalUrl");
        SetScalar(ctx, input.PortalAuthMethod, "SLM_PortalAuthentication", "SLMPortalAuthentication", "Atlas_PortalAuthentication", "smacc.portalAuthentication", "atlas.portalAuthentication");

        SetScalar(ctx, input.InventoriedDevices.ToString(CultureInfo.InvariantCulture), "Inventoried_Devices", "Document_InventoriedDevicesCount", "TotalInventory", "account.inventoriedDevices");
        SetScalar(ctx, input.LicensedDevices.ToString(CultureInfo.InvariantCulture), "Licensed_Devices", "TotalLicensed", "account.licensedDevices");
        SetScalar(ctx, input.LicenseCompleteness, "License_Completeness", "account.licenseCompleteness");
        SetScalar(ctx, input.CompliantApplications.ToString(CultureInfo.InvariantCulture), "Document_CompliantApplicationsCount");
        SetScalar(ctx, input.OverlicensedApplications.ToString(CultureInfo.InvariantCulture), "Document_OverLicensedApplicationsCount");
        SetScalar(ctx, input.UnderlicensedApplications.ToString(CultureInfo.InvariantCulture), "Document_UnderLicensedApplicationsCount");
        SetScalar(ctx, input.SupportCases12m.ToString(CultureInfo.InvariantCulture), "Support_Cases", "account.supportCases12m");

        // 4. First product/server/agent/currency/task/user/connector scalar projections for single-row legacy tags
        if (input.Products.Count > 0)
        {
            var p0 = input.Products[0];
            SetScalar(ctx, p0.Get("ProductName"), "ProductName", "Product");
            SetScalar(ctx, p0.Get("Product_State"), "Product_State", "ProductState");
        }

        if (input.Tasks.Count > 0)
        {
            var t0 = input.Tasks[0];
            SetScalar(ctx, t0.Get("Document_Task"), "Document_Task");
            SetScalar(ctx, t0.Get("Document_TaskVersion"), "Document_TaskVersion");
        }

        if (input.Servers.Count > 0)
        {
            var s0 = input.Servers[0];
            SetScalar(ctx, s0.Get("Document_ServerName"), "Document_ServerName");
            SetScalar(ctx, s0.Get("Document_ServerPurpose"), "Document_ServerPurpose", "ServerUse");
            SetScalar(ctx, s0.Get("Document_ApplicationVersion"), "Document_ApplicationVersion", "Document_ServerApplicationVersion", "ServerAppVersion");
            SetScalar(ctx, s0.Get("Document_OperatingSystem"), "Document_OperatingSystem", "ServerOS");
            SetScalar(ctx, s0.Get("Document_vCPU"), "Document_vCPU", "ServerCPU");
            SetScalar(ctx, s0.Get("Document_RAM"), "Document_RAM", "ServerRAM");
            SetScalar(ctx, s0.Get("Document_DriveStorage"), "Document_DriveStorage", "ServerStorage");
            SetScalar(ctx, s0.Get("Document_ServerSpecifications"), "Document_ServerSpecifications");
            SetScalar(ctx, s0.Get("Document_ServerSpecificationRAG", "Green"), "Document_ServerSpecificationRAG");
            SetScalar(ctx, s0.Get("Document_ServerSpecificationsComment"), "Document_ServerSpecificationsComment");
            SetScalar(ctx, s0.Get("Document_ServerVersionComment"), "Document_ServerVersionComment");
        }

        if (input.Currencies.Count > 0)
        {
            var c0 = input.Currencies[0];
            SetScalar(ctx, c0.Get("Document_CurrencyName"), "Document_CurrencyName");
            SetScalar(ctx, c0.Get("Document_CurrencyDescription"), "Document_CurrencyDescription");
            SetScalar(ctx, c0.Get("Document_CurrencyRate"), "Document_CurrencyRate");
            SetScalar(ctx, c0.Get("Document_CurrencyBase"), "Document_CurrencyBase");
            SetScalar(ctx, c0.Get("Document_CurrencyRAG", "Green"), "Document_CurrencyRAG", "Document_RAGColour");
            SetScalar(ctx, c0.Get("Document_Comment"), "Document_Comment");
        }

        if (input.Users.Count > 0)
        {
            var u0 = input.Users[0];
            SetScalar(ctx, u0.Get("users_username"), "users_username");
            SetScalar(ctx, u0.Get("users_role"), "users_role");
            SetScalar(ctx, u0.Get("users_status"), "users_status");
        }

        if (input.Agents.Count > 0)
        {
            var a0 = input.Agents[0];
            foreach (var kv in a0.Fields)
            {
                ctx.Scalars[kv.Key] = kv.Value;
            }
        }

        if (input.Connectors.Count > 0)
        {
            var cn0 = input.Connectors[0];
            SetScalar(ctx, cn0.Get("Document_ConnectorName"), "Document_ConnectorName");
            SetScalar(ctx, cn0.Get("Document_Schedule"), "Document_Schedule");
            SetScalar(ctx, cn0.Get("Document_LastRan"), "Document_LastRan");
            SetScalar(ctx, cn0.Get("Document_SLMTest"), "Document_SLMTest");
            SetScalar(ctx, cn0.Get("Document_AggregationTest"), "Document_AggregationTest");
            SetScalar(ctx, cn0.Get("Document_ConnectorComment"), "Document_ConnectorComment");
        }

        // 5. Recommendations buckets
        ctx.Recommendations.AddRange(input.Recommendations);
        var highCount = input.Recommendations.Count(r => NormalizeSeverity(r.Severity) == "High");
        var medCount = input.Recommendations.Count(r => NormalizeSeverity(r.Severity) == "Medium");
        var lowCount = input.Recommendations.Count(r => NormalizeSeverity(r.Severity) == "Low");
        SetScalar(ctx, $"{highCount} priority item(s)", "HighPriorityImprovements", "HighPriority");
        SetScalar(ctx, $"{medCount} opportunity item(s)", "MediumPriorityImprovements", "MediumPriority");
        SetScalar(ctx, $"{lowCount} best-practice item(s)", "LowPriorityImprovements", "LowPriority");

        var recRows = input.Recommendations.Select(r =>
        {
            var row = new DocumentRowContext();
            row.Fields["severity"] = NormalizeSeverity(r.Severity);
            row.Fields["title"] = r.Title;
            row.Fields["comment"] = r.Comment;
            row.Fields["rag"] = NormalizeSeverity(r.Severity) switch
            {
                "High" => "Red",
                "Medium" => "Amber",
                _ => "Green"
            };
            return row;
        }).ToList();

        // 6. Extra scalars & alias expansion (including Atlas/SLM spelling pairs + modern dot paths)
        foreach (var kv in input.ExtraScalars)
        {
            ctx.Scalars[kv.Key] = kv.Value;
            ApplyKnownAliasMirrors(ctx, kv.Key, kv.Value);
        }

        // Custom fields
        foreach (var kv in input.CustomFields)
        {
            ctx.CustomFields[kv.Key] = kv.Value;
            ctx.Scalars[$"custom.{kv.Key}"] = kv.Value;
            if (!ctx.Scalars.ContainsKey(kv.Key) || string.IsNullOrEmpty(ctx.Scalars[kv.Key]))
            {
                ctx.Scalars[kv.Key] = kv.Value;
            }
        }

        // Answers: list answers print joined with ", ". The renderer HTML-encodes them like any scalar.
        foreach (var kv in input.Answers)
        {
            ctx.Answers[kv.Key] = kv.Value;
            ctx.Scalars[$"answers.{kv.Key}"] = string.Join(", ", kv.Value);
        }

        // 7. ORBIT scalars
        if (input.OrbitPlatformChecks.Count > 0)
        {
            var latest = input.OrbitPlatformChecks[0];
            SetScalar(ctx, latest.Get("status"), "orbit.latestCheck.status");
            SetScalar(ctx, latest.Get("sourcePlatform"), "orbit.latestCheck.sourcePlatform");
            SetScalar(ctx, latest.Get("checkedAt"), "orbit.latestCheck.checkedAt");
            SetScalar(ctx, latest.Get("staleDeviceCount"), "orbit.latestCheck.staleDeviceCount");
            SetScalar(ctx, latest.Get("quarantineCount"), "orbit.latestCheck.quarantineCount");
            SetScalar(ctx, latest.Get("rag"), "orbit.latestCheck.rag");
        }

        if (input.OrbitMetrics.Count > 0)
        {
            var latestMet = input.OrbitMetrics[0];
            SetScalar(ctx, latestMet.Get("totalDeviceCount"), "orbit.metrics.totalDeviceCount");
            SetScalar(ctx, latestMet.Get("activeDeviceCount"), "orbit.metrics.activeDeviceCount");
            SetScalar(ctx, latestMet.Get("staleDeviceCount"), "orbit.metrics.staleDeviceCount");
            SetScalar(ctx, latestMet.Get("metricDate"), "orbit.metrics.metricDate");
        }

        SetScalar(ctx, Score(input.Orbit?.TechnicalHealth?.Score), "orbit.metrics.techHealthScore");
        SetScalar(ctx, Score(input.Orbit?.Engagement?.Score), "orbit.metrics.engagementScore");

        var openSignals = input.OrbitSignals.Count(s => !string.Equals(s.Get("status"), "Resolved", StringComparison.OrdinalIgnoreCase));
        SetScalar(ctx, openSignals.ToString(CultureInfo.InvariantCulture), "orbit.openSignalsCount");

        // 8. Collections + legacy aliases
        RegisterCollection(ctx, input.Products, "products", "Rows_CustomerOverview_Products", "ProductsServices");
        RegisterCollection(ctx, input.Tasks, "tasks", "Rows_ProjectChecklist_Tasks", "ProjectTasks", "ProjectChecklist");
        RegisterCollection(ctx, recRows, "recommendations", "RecommendationRows");
        RegisterCollection(ctx, input.Servers, "servers", "Rows_Server_Healthcheck", "Rows_Server_Buildtable", "BuildServerSpec", "HealthCheckServerSpec");
        RegisterCollection(ctx, input.Currencies, "currencies", "Rows_Currency_Buildtable", "Rows_Currency_Healthcheck");
        RegisterCollection(ctx, input.Users, "users", "users_rows");
        RegisterCollection(ctx, input.Agents, "agents", "agent_rows");
        RegisterCollection(ctx, input.Connectors, "connectors", "connector_rows");
        RegisterCollection(ctx, input.OrbitPlatformChecks, "orbitPlatformChecks");
        RegisterCollection(ctx, input.OrbitSignals, "orbitSignals");
        RegisterCollection(ctx, input.OrbitMetrics, "orbitMetrics");

        // 9. Flags + module aliases
        foreach (var kv in input.Flags)
        {
            ctx.Flags[kv.Key] = kv.Value;
        }
        EnsureDefaultFlagAliases(ctx, input.PlatformType);

        // 10. Assets (embedded fallback Logo.png & Background2.png if not already in DB)
        foreach (var asset in input.Assets)
        {
            if (!string.IsNullOrWhiteSpace(asset.AssetKey))
            {
                ctx.Assets[asset.AssetKey] = asset;
            }
            if (asset.Id != Guid.Empty)
            {
                ctx.Assets[asset.Id.ToString()] = asset;
            }
        }
        EnsureEmbeddedFallbackAssets(ctx);

        return ctx;
    }

    public static VariableCatalog GetVariableCatalog()
    {
        var vars = new List<VariableDefinition>
        {
            new("document.title", "Document", "Document title", ["document_title", "Document_Header"], "Annual Snow Healthcheck 2026"),
            new("document.date", "Document", "Document date (YYYY-MM-DD)", ["document_date", "Document_ConsultantDate"], "2026-12-14"),
            new("document.status", "Document", "Document workflow status", ["document_status"], "Draft"),
            new("document.version", "Document", "Version being generated (major.minor)", ["document_version"], "1.0"),
            new("document.sensitivity", "Document", "Classification label", ["document_sensitivity"], "External"),
            new("document.introduction", "Document", "Executive introduction narrative", ["Document_Introduction", "introduction_text"], "Summary of current platform posture."),
            new("account.name", "Customer", "Customer / account display name", ["Customer_Name", "customer_name"], "Contoso Health NHS Trust"),
            new("account.platformType", "Customer", "Primary SAM platform type", ["Platform_Type"], "Snow License Manager"),
            new("account.deviceCount", "Customer", "Contracted device count", ["Device_Count"], "8500"),
            new("account.renewalDate", "Customer", "Next renewal date", ["Renewal_Date", "RenewalDate"], "2027-03-31"),
            new("account.inventoriedDevices", "Customer", "Total inventoried devices", ["Inventoried_Devices", "Document_InventoriedDevicesCount", "TotalInventory"], "8420"),
            new("account.licensedDevices", "Customer", "Licensed devices count", ["Licensed_Devices", "TotalLicensed"], "8500"),
            new("account.licenseCompleteness", "Customer", "License completeness percentage", ["License_Completeness"], "99.1%"),
            new("account.supportCases12m", "Customer", "Support cases raised in last 12 months", ["Support_Cases"], "4"),
            new("consultant.name", "Project", "Assigned consultant name", ["consultant_name", "Document_ConsultantName"], "Sam Taylor"),
            new("consultant.signature", "Project", "Consultant signature text or asset", ["Document_ConsultantSignature"], "Sam Taylor"),
            new("project.orderRef", "Project", "Softcat order reference", [], "ORD-88241"),
            new("project.daysProjected", "Project", "Projected consultancy days", ["Document_DaysProjected"], "3.0"),
            new("project.datesActual", "Project", "Actual delivery dates", ["Document_DatesActual"], "2026-12-10 - 2026-12-12"),
            new("project.comments", "Project", "Project delivery commentary", ["Document_ProjectComments", "ProjectComments"], "Completed on schedule."),
            new("smacc.portalUrl", "SMACC / SLM", "SLM Portal URL", ["SLM_PortalURL"], "https://slm.contoso.local"),
            new("smacc.portalAuthentication", "SMACC / SLM", "SLM Portal authentication method", ["SLM_PortalAuthentication", "SLMPortalAuthentication"], "SAML 2.0 SSO"),
            new("smacc.adDiscoveryPeriod", "SMACC / SLM", "AD discovery interval", ["SLM_AD_DiscoveryPeriod"], "Daily"),
            new("smacc.deviceQuarantineDays", "SMACC / SLM", "Device quarantine days", ["SLM_DeviceQuarantine_Days", "SLM_Quarantine_Days"], "90"),
            new("smacc.userQuarantineDays", "SMACC / SLM", "User quarantine days", ["SLM_UserQuarantine_Days"], "90"),
            new("smacc.minHostsAutoDatacentre", "SMACC / SLM", "Minimum hosts to auto-generate datacentre", ["SLM_MinimumHostsToAutoGenerateAsDataCentre"], "2"),
            new("atlas.portalAuthentication", "Snow Atlas", "Atlas portal authentication", ["Atlas_PortalAuthentication"], "Entra ID OIDC"),
            new("atlas.dataVisibilityOrgStructure", "Snow Atlas", "Data visibility based on org structure", ["Atlas_DataVisibilityBasedOnOrgStructure", "Atlas_DataVisibilityBasedOnOrganizationStructure"], "Enabled"),
            new("atlas.externalLicenseIdUnique", "Snow Atlas", "Check if external license ID is unique", ["Atlas_ExternalLicenseIDUnique", "Atlas_CheckIfExternalLicenseIDUnique"], "Enabled"),
            new("atlas.deviceQuarantineDays", "Snow Atlas", "Atlas device quarantine days", ["Atlas_DeviceQuarantineDays"], "90"),
            new("sim.version", "SIM", "Snow Integration Manager version", ["Document_SIMVersion"], "5.39.0"),
            new("sus.smaccAutoUpdates", "SUS", "SMACC automatic updates", ["Document_SMACCAutoUpdates"], "Enabled"),
            new("orbit.latestCheck.status", "ORBIT", "Latest ORBIT platform check status", [], "Healthy"),
            new("orbit.latestCheck.sourcePlatform", "ORBIT", "ORBIT source platform", [], "SnowAtlas"),
            new("orbit.latestCheck.checkedAt", "ORBIT", "Latest ORBIT platform check timestamp", [], "2026-12-14 08:00"),
            new("orbit.latestCheck.staleDeviceCount", "ORBIT", "Stale device count from latest check", [], "42"),
            new("orbit.latestCheck.quarantineCount", "ORBIT", "Quarantined device count", [], "18"),
            new("orbit.metrics.totalDeviceCount", "ORBIT", "ORBIT total device count", [], "8420"),
            new("orbit.metrics.activeDeviceCount", "ORBIT", "ORBIT active device count", [], "8190"),
            new("orbit.metrics.techHealthScore", "ORBIT", "ORBIT Tech Health score", [], "91"),
            new("orbit.metrics.engagementScore", "ORBIT", "ORBIT Engagement score", [], "88"),
            new("orbit.openSignalsCount", "ORBIT", "Count of open ORBIT signals", [], "3")
        };

        // Add all remaining 211 legacy tags not already represented as primary keys so the picker exposes every single legacy tag
        var covered = new HashSet<string>(
            vars.SelectMany(v => v.LegacyAliases.Append(v.Key)),
            StringComparer.OrdinalIgnoreCase);

        foreach (var tag in AllLegacyFieldTags)
        {
            if (covered.Contains(tag))
            {
                continue;
            }

            var category = tag.StartsWith("Atlas_", StringComparison.OrdinalIgnoreCase) ? "Snow Atlas"
                : tag.StartsWith("SLM", StringComparison.OrdinalIgnoreCase) ? "SMACC / SLM"
                : tag.StartsWith("Agent_", StringComparison.OrdinalIgnoreCase) ? "Agents"
                : tag.StartsWith("Rows_", StringComparison.OrdinalIgnoreCase) ? "Collections"
                : "Legacy Tag";

            vars.Add(new VariableDefinition(tag, category, $"Legacy PowerApps tag {{{{{tag}}}}}", [tag], string.Empty));
        }

        var flags = new List<FlagDefinition>
        {
            new("includeCustomerOverview", "Section_Document_CustomerOverview", "CustomerOverview", "Include Customer Overview section"),
            new("includeSignOff", "Section_Document_ProjectChecklist_SignOff", "ProjectChecklist", "Include Project Checklist & Sign-Off module"),
            new("includeHealthcheckAdvice", "Section_Document_Recommendations_Advice", "Recommendations", "Include Recommendations & Advice section"),
            new("includeSnowServers", "Section_Document_ServerList_Header", "ServerList", "Include Snow Servers & Hosting specifications"),
            new("includeSmaccSettings", "Section_Document_SnowPlatformConfigurations_Header", "SmaccSettings", "Include SMACC / SLM platform configuration"),
            new("includeAtlasPlatformSettings", "Section_Document_SnowAtlasPlatformConfigurations_Header", "AtlasSettings", "Include Snow Atlas platform configuration"),
            new("includeCurrencyManagement", "Section_Document_CurrencyManagement_Header", "CurrencyManagement", "Include Snow currency management"),
            new("includeUsers", "Section_Document_SnowPlatformUsers_Header", "Users", "Include Snow platform users"),
            new("includePlatformUtilisation", "Section_Document_SnowProductUtilisation_Table", "PlatformUtilisation", "Include Product Utilisation & Applications/Licenses"),
            new("includeSnowAgents", "Section_Document_SnowAgentOverview_Header", "SnowAgents", "Include Snow Inventory & Agent overview"),
            new("includeSimConnectors", "Section_Document_SIMConfiguration_Header", "SimConnectors", "Include SIM & Connector configuration"),
            new("includeAdditionalModules", "Section_Document_SUSConfiguration_Header", "AdditionalModules", "Include Snow Update Service (SUS) & additional modules"),
            new("includeOrbitSummary", "Section_Orbit_Summary", "OrbitQbr", "Include ORBIT QBR telemetry & signals")
        };

        var collections = new List<CollectionDefinition>
        {
            new("products", ["Rows_CustomerOverview_Products", "ProductsServices"], "Customer Snow products & components", ["ProductName", "Product_State", "OrderRef", "QuickStats"]),
            new("tasks", ["Rows_ProjectChecklist_Tasks", "ProjectTasks", "ProjectChecklist"], "Project checklist tasks", ["Document_Task", "Document_TaskVersion", "status"]),
            new("recommendations", ["RecommendationRows"], "Healthcheck & QBR recommendations", ["severity", "title", "comment", "rag"]),
            new("servers", ["Rows_Server_Healthcheck", "Rows_Server_Buildtable"], "Snow servers with nested purposeVersions", ["Document_ServerName", "Document_ServerPurpose", "Document_ApplicationVersion", "Document_OperatingSystem", "Document_vCPU", "Document_RAM", "Document_DriveStorage", "Document_ServerSpecifications", "Document_ServerSpecificationRAG", "Document_ServerSpecificationsComment"]),
            new("currencies", ["Rows_Currency_Buildtable", "Rows_Currency_Healthcheck"], "Snow currency configuration rows", ["Document_CurrencyName", "Document_CurrencyDescription", "Document_CurrencyRate", "Document_CurrencyBase", "Document_CurrencyRAG", "Document_Comment"]),
            new("users", ["users_rows"], "Snow platform users", ["users_username", "users_role", "users_status", "rag"]),
            new("agents", ["agent_rows"], "Snow agent configurations & counts", ["Agent_OS_Name", "Agent_ConfigName", "Agent_SiteName", "Agent_EndpointAddress", "Agent_LoggingLevel", "Agent_SaaSMetering", "Document_AgentName", "Document_SupportedAgentValue", "Document_AgentInstallationsCount"]),
            new("connectors", ["connector_rows"], "SIM connector statuses", ["Document_ConnectorName", "Document_Schedule", "Document_LastRan", "Document_SLMTest", "Document_AggregationTest", "Document_ConnectorComment"]),
            new("orbitPlatformChecks", [], "ORBIT platform check snapshots", ["sourcePlatform", "status", "rag", "checkedAt", "staleDeviceCount", "quarantineCount"]),
            new("orbitSignals", [], "ORBIT actionable telemetry signals", ["signalKey", "title", "severity", "rag", "status", "recommendedAction", "detectedAt"]),
            new("orbitMetrics", [], "ORBIT daily device & health metrics", ["metricDate", "sourcePlatform", "totalDeviceCount", "activeDeviceCount", "staleDeviceCount"])
        };

        return new VariableCatalog(vars, flags, collections, AllLegacyFieldTags, AllLegacySectionTags);
    }

    public static DocumentModelInput CreateSampleModelInput(string sourceApp = "samsync")
    {
        var input = new DocumentModelInput
        {
            DocumentTitle = sourceApp == "orbit" ? "Contoso Health — Q4 ORBIT QBR Pack" : "Contoso Health — Annual Snow Healthcheck",
            DocumentDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DocumentStatus = "Draft",
            DocumentFormat = sourceApp == "orbit" ? "ORBIT QBR Pack" : "Classic Snow Healthcheck",
            Sensitivity = "External",
            CustomerName = "Contoso Health NHS Trust",
            PlatformType = sourceApp == "orbit" ? "Snow Atlas" : "Snow License Manager",
            AccountManager = "Claire Bennett",
            DeviceCount = 8500,
            RenewalDate = "2027-03-31",
            ConsultantName = "Sam Taylor",
            ConsultantDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ConsultantSignature = "Sam Taylor — Principal SAM Architect",
            ProjectOrderRef = "ORD-88241",
            InHoursDays = 2.5m,
            OutOfHoursDays = 0.5m,
            ActualDates = "2026-12-10 – 2026-12-12",
            ProjectComments = "Platform telemetry verified across SLM, Inventory, and M365 SIM connectors.",
            PortalUrl = "https://slm.contoso-health.local",
            PortalAuthMethod = "SAML 2.0 SSO",
            InventoriedDevices = 8420,
            LicensedDevices = 8500,
            LicenseCompleteness = "99.1%",
            CompliantApplications = 412,
            OverlicensedApplications = 18,
            UnderlicensedApplications = 7,
            SupportCases12m = 4,
            Flags = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                ["includeCustomerOverview"] = true,
                ["includeSignOff"] = true,
                ["includeHealthcheckAdvice"] = true,
                ["includeSnowServers"] = true,
                ["includeSmaccSettings"] = true,
                ["includeAtlasPlatformSettings"] = true,
                ["includeCurrencyManagement"] = true,
                ["includeUsers"] = true,
                ["includePlatformUtilisation"] = true,
                ["includeSnowAgents"] = true,
                ["includeSimConnectors"] = true,
                ["includeAdditionalModules"] = true,
                ["includeOrbitSummary"] = true
            },
            ExtraScalars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SLM_AD_Discovery"] = "Enabled",
                ["SLM_AD_DeviceDiscovery"] = "Enabled",
                ["SLM_AD_UserDiscovery"] = "Enabled",
                ["SLM_AD_DiscoveryPeriod"] = "Daily (02:00 UTC)",
                ["SLM_AutoGenerateDatacenters"] = "Enabled",
                ["SLM_MinimumHostsToAutoGenerateAsDataCentre"] = "2",
                ["SLM_CloudMetering"] = "Enabled",
                ["SLM_ComplianceCleanup_Active"] = "Enabled",
                ["SLM_ComplianceCleanup_Months"] = "12",
                ["SLM_Quarantine_Active"] = "Enabled",
                ["SLM_Quarantine_Days"] = "90",
                ["SLM_Quarantine_DeleteActive"] = "Enabled",
                ["SLM_Quarantine_DeleteDays"] = "180",
                ["SLM_Quarantine_DeleteAction"] = "Archive",
                ["SLM_DeviceQuarantine_Active"] = "Enabled",
                ["SLM_DeviceQuarantine_Days"] = "90",
                ["SLM_DeviceQuarantine_ManagementAction"] = "Archive",
                ["SLM_DeviceQuarantine_ManagementActionDays"] = "180",
                ["SLM_UserQuarantine_Active"] = "Enabled",
                ["SLM_UserQuarantine_Days"] = "90",
                ["SLM_UserQuarantine_DeleteActive"] = "Enabled",
                ["SLM_UserQuarantine_DeleteDays"] = "180",
                ["Atlas_PortalAuthentication"] = "Entra ID OIDC",
                ["Atlas_ADDiscoveryPeriod"] = "Daily",
                ["Atlas_DataVisibilityBasedOnOrgStructure"] = "Enabled",
                ["Atlas_ExternalLicenseIDUnique"] = "Enabled",
                ["Atlas_DeviceQuarantineDays"] = "90",
                ["Atlas_UserQuarantineDays"] = "90",
                ["Document_SIMVersion"] = "5.39.0",
                ["Document_SMACCAutoUpdates"] = "Enabled",
                ["Document_SnowInventoryServerAutoUpdates"] = "Enabled",
                ["Document_SnowLicenseManagerAutoUpdates"] = "Enabled",
                ["Document_EnableSoftwareRecognitionUpdates"] = "Enabled",
                ["Document_UseDefaultProxySettings"] = "Disabled",
                ["Document_UseOfflineMode"] = "Disabled",
                ["Document_InventoriedDataCentresCount"] = "12",
                ["Document_InventoriedVirtualMachinesCount"] = "1420",
                ["Document_NonInventoriedDevicesCount"] = "80",
                ["Document_NotInventoriedVirtualMachinesCount"] = "14",
                ["Document_OutOfSupportOperatingSystemsCount"] = "23"
            }
        };

        input.Products.AddRange([
            CreateRow(("ProductName", "Snow License Manager Enterprise"), ("Product", "Snow License Manager Enterprise"), ("Product_State", "Active / Healthy"), ("OrderRef", "ORD-88241"), ("QuickStats", "8,420 devices")),
            CreateRow(("ProductName", "Snow Inventory Server"), ("Product", "Snow Inventory Server"), ("Product_State", "Active / Healthy"), ("OrderRef", "ORD-88241"), ("QuickStats", "v6.9.2"))
        ]);

        input.Tasks.AddRange([
            CreateRow(("Document_Task", "Platform & Telemetry Health Review"), ("Document_TaskVersion", "1.0d"), ("status", "Completed")),
            CreateRow(("Document_Task", "SIM Connector & Aggregation Audit"), ("Document_TaskVersion", "0.5d"), ("status", "Completed")),
            CreateRow(("Document_Task", "Stakeholder Playback & Sign-Off"), ("Document_TaskVersion", "0.5d"), ("status", "In Progress"))
        ]);

        input.Recommendations.AddRange([
            new RecommendationItem { Severity = "High", Title = "Remediate 23 Out-of-Support OS Devices", Comment = "Upgrade or isolate legacy Windows Server 2012 R2 hosts flagged in Inventory.", SortOrder = 1 },
            new RecommendationItem { Severity = "Medium", Title = "Reclaim 18 Over-Licensed Adobe CC Seats", Comment = "Harvest unused Creative Cloud licenses older than 60 days.", SortOrder = 2 },
            new RecommendationItem { Severity = "Low", Title = "Enable Automated Quarantine Purge Rules", Comment = "Align Snow Inventory purge threshold with 180-day CMDB retention.", SortOrder = 3 }
        ]);

        var srv1 = CreateRow(
            ("Document_ServerName", "LON-SLM-APP01"),
            ("Document_ServerPurpose", "SLM Application & Web"),
            ("Document_ApplicationVersion", "9.34.0"),
            ("Document_OperatingSystem", "Windows Server 2022"),
            ("Document_vCPU", "8 vCPU"),
            ("Document_RAM", "32 GB"),
            ("Document_DriveStorage", "C: 120GB / D: 500GB"),
            ("Document_ServerSpecifications", "Windows Server 2022 | 8 vCPU | 32 GB RAM | 620 GB"),
            ("Document_ServerSpecificationRAG", "Green"),
            ("Document_ServerSpecificationsComment", "Meets Softcat Tier-2 sizing baseline."));
        var pv1 = CreateRow(("Document_ServerPurpose", "SLM Portal"), ("Document_ServerApplicationVersion", "9.34.0"), ("rag", "Green"), ("Document_ServerVersionComment", "Current supported release"));
        var pv2 = CreateRow(("Document_ServerPurpose", "Snow Update Service"), ("Document_ServerApplicationVersion", "2.4.1"), ("rag", "Amber"), ("Document_ServerVersionComment", "Minor patch 2.4.3 available"));
        srv1.NestedCollections["purposeVersions"] = [pv1, pv2];
        srv1.NestedCollections["Rows_ServerPurposeVersions"] = [pv1, pv2];
        input.Servers.Add(srv1);

        input.Currencies.Add(CreateRow(
            ("Document_CurrencyName", "GBP"),
            ("Document_CurrencyDescription", "British Pound Sterling"),
            ("Document_CurrencyRate", "1.0000"),
            ("Document_CurrencyBase", "Yes"),
            ("Document_CurrencyRAG", "Green"),
            ("Document_Comment", "Base currency verified")));

        input.Users.AddRange([
            CreateRow(("users_username", "slm.admin@contoso.local"), ("users_role", "Administrator"), ("users_status", "Active"), ("rag", "Green")),
            CreateRow(("users_username", "sam.analyst@contoso.local"), ("users_role", "License Analyst"), ("users_status", "Active"), ("rag", "Green"))
        ]);

        input.Agents.AddRange([
            CreateRow(("Agent_OS_Name", "Windows"), ("Agent_ConfigName", "Win-Standard-64"), ("Agent_SiteName", "UK-CORP"), ("Agent_EndpointAddress", "https://inv.contoso.local:443"), ("Agent_LoggingLevel", "Info"), ("Agent_SaaSMetering", "Enabled"), ("Document_AgentName", "Snow Agent for Windows"), ("Document_SupportedAgentValue", "7.1.0"), ("Document_AgentInstallationsCount", "7210")),
            CreateRow(("Agent_OS_Name", "Linux"), ("Agent_ConfigName", "Linux-Server-Std"), ("Agent_SiteName", "UK-DC1"), ("Agent_EndpointAddress", "https://inv.contoso.local:443"), ("Agent_LoggingLevel", "Warning"), ("Agent_SaaSMetering", "Disabled"), ("Document_AgentName", "Snow Agent for Linux"), ("Document_SupportedAgentValue", "7.0.2"), ("Document_AgentInstallationsCount", "1210"))
        ]);

        input.Connectors.Add(CreateRow(
            ("Document_ConnectorName", "Microsoft 365 SIM"),
            ("Document_Schedule", "Daily 03:00 UTC"),
            ("Document_LastRan", DateTimeOffset.UtcNow.AddHours(-3).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Document_SLMTest", "Green"),
            ("Document_AggregationTest", "Green"),
            ("Document_ConnectorComment", "Last import synced 8,492 subscriptions.")));

        input.OrbitPlatformChecks.Add(CreateRow(
            ("sourcePlatform", "SnowAtlas"),
            ("status", "Healthy"),
            ("rag", "Green"),
            ("checkedAt", DateTimeOffset.UtcNow.AddMinutes(-22).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("staleDeviceCount", "42"),
            ("quarantineCount", "18")));

        input.OrbitSignals.Add(CreateRow(
            ("signalKey", "stale-devices-threshold"),
            ("title", "42 devices not inventoried within 30 days"),
            ("severity", "Amber"),
            ("rag", "Amber"),
            ("status", "Open"),
            ("recommendedAction", "Review AD inactive computer accounts and Snow Agent service status."),
            ("detectedAt", DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))));

        input.OrbitMetrics.Add(CreateRow(
            ("metricDate", DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("sourcePlatform", "SnowAtlas"),
            ("totalDeviceCount", "8420"),
            ("activeDeviceCount", "8190"),
            ("staleDeviceCount", "42"),
            ("techHealthScore", "N/A"),
            ("engagementScore", "N/A")));
        input.Orbit = new OrbitIndicators
        {
            TechnicalHealth = new OrbitTechnicalHealth { Score = 91 },
            Engagement = new OrbitEngagement { Score = 88 }
        };

        return input;
    }

    private static DocumentRowContext CreateRow(params (string Key, string Value)[] pairs)
    {
        var row = new DocumentRowContext();
        foreach (var (k, v) in pairs)
        {
            row.Fields[k] = v;
        }
        return row;
    }

    private static string Score(int? score) => score?.ToString(CultureInfo.InvariantCulture) ?? "Not scored";

    private static void SetScalar(DocumentRenderContext ctx, string value, params string[] keys)
    {
        foreach (var key in keys)
        {
            ctx.Scalars[key] = value;
        }
    }

    private static void RegisterCollection(
        DocumentRenderContext ctx,
        IReadOnlyList<DocumentRowContext> rows,
        params string[] keys)
    {
        foreach (var key in keys)
        {
            ctx.Collections[key] = rows;
        }
    }

    private static void ApplyKnownAliasMirrors(DocumentRenderContext ctx, string key, string value)
    {
        // Known legacy naming/spelling pairs from POWERAPPS_REFERENCE.md §6.4
        if (key.Equals("SLM_PortalAuthentication", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["SLMPortalAuthentication"] = value;
        }
        else if (key.Equals("SLMPortalAuthentication", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["SLM_PortalAuthentication"] = value;
        }
        else if (key.Equals("Atlas_DataVisibilityBasedOnOrgStructure", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["Atlas_DataVisibilityBasedOnOrganizationStructure"] = value;
        }
        else if (key.Equals("Atlas_DataVisibilityBasedOnOrganizationStructure", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["Atlas_DataVisibilityBasedOnOrgStructure"] = value;
        }
        else if (key.Equals("Atlas_ExternalLicenseIDUnique", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["Atlas_CheckIfExternalLicenseIDUnique"] = value;
        }
        else if (key.Equals("Atlas_CheckIfExternalLicenseIDUnique", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["Atlas_ExternalLicenseIDUnique"] = value;
        }
    }

    private static void EnsureDefaultFlagAliases(DocumentRenderContext ctx, string platformType)
    {
        var isAtlas = platformType.Contains("Atlas", StringComparison.OrdinalIgnoreCase);

        if (!ctx.Flags.ContainsKey("includeCustomerOverview"))
        {
            ctx.Flags["includeCustomerOverview"] = ctx.GetFlag("includePlatformOverview", true);
        }

        if (!ctx.Flags.ContainsKey("includePlatformOverview"))
        {
            ctx.Flags["includePlatformOverview"] = ctx.GetFlag("includeCustomerOverview", true);
        }

        if (!ctx.Flags.ContainsKey("includeSnowServers"))
        {
            ctx.Flags["includeSnowServers"] = ctx.GetFlag("includeServerSpecs", !isAtlas);
        }

        if (!ctx.Flags.ContainsKey("includeServerSpecs"))
        {
            ctx.Flags["includeServerSpecs"] = ctx.GetFlag("includeSnowServers", !isAtlas);
        }

        if (!ctx.Flags.ContainsKey("includeSnowAgents"))
        {
            ctx.Flags["includeSnowAgents"] = ctx.GetFlag("includeAgents", true);
        }

        if (!ctx.Flags.ContainsKey("includeSimConnectors"))
        {
            ctx.Flags["includeSimConnectors"] = ctx.GetFlag("includeConnectors", true);
        }

        if (!ctx.Flags.ContainsKey("includeHealthcheckAdvice"))
        {
            ctx.Flags["includeHealthcheckAdvice"] = ctx.GetFlag("includeRecommendations", true);
        }

        if (!ctx.Flags.ContainsKey("includeSmaccSettings"))
        {
            var anyLegacySlm = ctx.GetFlag("includeAdDiscovery") || ctx.GetFlag("includeQuarantine") ||
                               ctx.GetFlag("includeCompliance") || ctx.GetFlag("includeCloudMetering");
            ctx.Flags["includeSmaccSettings"] = !isAtlas && (anyLegacySlm || !ctx.Flags.ContainsKey("includeAtlasPlatformSettings"));
        }

        if (!ctx.Flags.ContainsKey("includeAtlasPlatformSettings"))
        {
            ctx.Flags["includeAtlasPlatformSettings"] = isAtlas;
        }

        if (!ctx.Flags.ContainsKey("includeCurrencyManagement"))
        {
            ctx.Flags["includeCurrencyManagement"] = true;
        }

        if (!ctx.Flags.ContainsKey("includeUsers"))
        {
            ctx.Flags["includeUsers"] = true;
        }

        if (!ctx.Flags.ContainsKey("includePlatformUtilisation"))
        {
            ctx.Flags["includePlatformUtilisation"] = ctx.GetFlag("includeCompliance", true);
        }

        if (!ctx.Flags.ContainsKey("includeAdditionalModules"))
        {
            ctx.Flags["includeAdditionalModules"] = ctx.GetFlag("includeCustomFields") || ctx.GetFlag("includeOracleSettings");
        }
    }

    private static void EnsureEmbeddedFallbackAssets(DocumentRenderContext ctx)
    {
        var asm = typeof(DocumentDataResolver).Assembly;
        TryLoadEmbeddedAsset(ctx, asm, "SamSyncOrbit.Documents.Assets.Logo.png", "softcat-logo", "Softcat Logo", "image/png");
        TryLoadEmbeddedAsset(ctx, asm, "SamSyncOrbit.Documents.Assets.Background2.png", "softcat-cover-bg", "Softcat Cover Background", "image/png");
    }

    private static void TryLoadEmbeddedAsset(
        DocumentRenderContext ctx,
        System.Reflection.Assembly asm,
        string resourceName,
        string assetKey,
        string displayName,
        string contentType)
    {
        if (ctx.Assets.ContainsKey(assetKey))
        {
            return;
        }

        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return;
        }

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ctx.Assets[assetKey] = new DocumentAssetData
        {
            AssetKey = assetKey,
            Name = displayName,
            ContentType = contentType,
            Bytes = ms.ToArray()
        };
    }

    private static DocumentAssetData MapAsset(DocumentAsset entity) => new()
    {
        Id = entity.Id,
        AssetKey = entity.AssetKey,
        Name = entity.Name,
        ContentType = entity.ContentType,
        Bytes = entity.ContentBytes
    };

    private static List<DocumentRowContext> BuildPurposeVersions(SamMasterServer s)
    {
        var list = new List<DocumentRowContext>();

        // Always emit primary server purpose + version row
        var primary = new DocumentRowContext();
        primary.Fields["Document_ServerPurpose"] = s.ServerPurpose;
        primary.Fields["purpose"] = s.ServerPurpose;
        primary.Fields["Document_ServerApplicationVersion"] = s.AppVersion ?? "N/A";
        primary.Fields["version"] = s.AppVersion ?? "N/A";
        primary.Fields["rag"] = s.AppVersionRag;
        primary.Fields["Document_ServerVersionComment"] = s.AppVersionComment ?? string.Empty;
        primary.Fields["comment"] = s.AppVersionComment ?? string.Empty;
        list.Add(primary);

        // Parse optional additional purpose/version items from ServicesJson if formatted with version/purpose metadata
        if (!string.IsNullOrWhiteSpace(s.ServicesJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(s.ServicesJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        if (el.ValueKind != JsonValueKind.Object) continue;
                        var purpose = GetJsonString(el, "purpose") ?? GetJsonString(el, "serviceName");
                        var version = GetJsonString(el, "version") ?? GetJsonString(el, "appVersion") ?? GetJsonString(el, "status");
                        if (string.IsNullOrWhiteSpace(purpose) || string.Equals(purpose, s.ServerPurpose, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var sub = new DocumentRowContext();
                        sub.Fields["Document_ServerPurpose"] = purpose;
                        sub.Fields["purpose"] = purpose;
                        sub.Fields["Document_ServerApplicationVersion"] = version ?? "N/A";
                        sub.Fields["version"] = version ?? "N/A";
                        sub.Fields["rag"] = GetJsonString(el, "rag") ?? MapStatusToRag(version);
                        sub.Fields["Document_ServerVersionComment"] = GetJsonString(el, "comment") ?? string.Empty;
                        sub.Fields["comment"] = sub.Fields["Document_ServerVersionComment"];
                        list.Add(sub);
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed optional ServicesJson
            }
        }

        return list;
    }

    private static void MergeFlagsFromJson(string? json, Dictionary<string, bool> target, string platformType)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.True)
                {
                    target[prop.Name] = true;
                }
                else if (prop.Value.ValueKind == JsonValueKind.False)
                {
                    target[prop.Name] = false;
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }
    }

    private static void MergeDictionaryFromJson(string? json, Dictionary<string, string> target)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                // Nested tab content (smaccSettings, projectTasks ...) is mapped onto tags by
                // DocumentTabContentProjector; copying it here would print raw JSON.
                if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    continue;
                }

                target[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    JsonValueKind.True => "Enabled",
                    JsonValueKind.False => "Disabled",
                    JsonValueKind.Null => string.Empty,
                    _ => prop.Value.GetRawText()
                };
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }
    }

    private static void MergeCurrenciesFromJson(string? json, List<DocumentRowContext> target)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var row = new DocumentRowContext();
                var name = GetJsonString(el, "name") ?? GetJsonString(el, "currencyName") ?? string.Empty;
                var desc = GetJsonString(el, "description") ?? GetJsonString(el, "currencyDescription") ?? string.Empty;
                var rate = GetJsonString(el, "rate") ?? GetJsonString(el, "currencyRate") ?? string.Empty;
                var isBase = GetJsonString(el, "base") ?? GetJsonString(el, "isBase") ?? GetJsonString(el, "currencyBase") ?? string.Empty;
                var rag = GetJsonString(el, "rag") ?? GetJsonString(el, "currencyRag") ?? "Green";
                var comment = GetJsonString(el, "comment") ?? string.Empty;

                row.Fields["Document_CurrencyName"] = name;
                row.Fields["name"] = name;
                row.Fields["Document_CurrencyDescription"] = desc;
                row.Fields["description"] = desc;
                row.Fields["Document_CurrencyRate"] = rate;
                row.Fields["rate"] = rate;
                row.Fields["Document_CurrencyBase"] = isBase;
                row.Fields["base"] = isBase;
                row.Fields["Document_CurrencyRAG"] = rag;
                row.Fields["rag"] = rag;
                row.Fields["Document_Comment"] = comment;
                row.Fields["comment"] = comment;
                target.Add(row);
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }
    }

    private static void MergeAgentsFromJson(string? json, List<DocumentRowContext> rows, Dictionary<string, string> scalars)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                AddAgentRows(doc.RootElement, rows);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if ((prop.Name.Equals("rows", StringComparison.OrdinalIgnoreCase) ||
                         prop.Name.Equals("agents", StringComparison.OrdinalIgnoreCase)) &&
                        prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        AddAgentRows(prop.Value, rows);
                    }
                    else if (prop.Value.ValueKind == JsonValueKind.String || prop.Value.ValueKind == JsonValueKind.Number)
                    {
                        scalars[prop.Name] = prop.Value.ToString();
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }
    }

    private static void AddAgentRows(JsonElement arr, List<DocumentRowContext> rows)
    {
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            var row = new DocumentRowContext();
            foreach (var prop in el.EnumerateObject())
            {
                row.Fields[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? string.Empty
                    : prop.Value.GetRawText();
            }
            DocumentTabContentProjector.AddAgentAliases(row);
            rows.Add(row);
        }
    }

    private static HashSet<Guid> ParseGuidSet(string? json)
    {
        var set = new HashSet<Guid>();
        if (string.IsNullOrWhiteSpace(json)) return set;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return set;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String && Guid.TryParse(el.GetString(), out var g))
                {
                    set.Add(g);
                }
            }
        }
        catch (JsonException)
        {
            // Ignore
        }
        return set;
    }

    private static string? GetJsonString(JsonElement el, string propName)
    {
        foreach (var p in el.EnumerateObject())
        {
            if (p.Name.Equals(propName, StringComparison.OrdinalIgnoreCase))
            {
                return p.Value.ValueKind == JsonValueKind.String
                    ? p.Value.GetString()
                    : p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetRawText();
            }
        }
        return null;
    }

    private static void ApplyOverrides(DocumentRenderContext ctx, DocumentResolveRequest request)
    {
        if (request.CustomFieldsOverride is not null)
        {
            foreach (var kv in request.CustomFieldsOverride)
            {
                ctx.CustomFields[kv.Key] = kv.Value;
                ctx.Scalars[$"custom.{kv.Key}"] = kv.Value;
                ctx.Scalars[kv.Key] = kv.Value;
            }
        }

        if (request.FlagsOverride is not null)
        {
            foreach (var kv in request.FlagsOverride)
            {
                ctx.Flags[kv.Key] = kv.Value;
            }
        }
    }

    /// <summary>
    /// Applies document tab content held as one JSON object with the frontend's top-level
    /// keys (the in-memory store keeps it this way). The database path reads the same keys
    /// from the separate columns in <see cref="ResolveAsync"/>.
    /// </summary>
    public static void ApplyTabContent(DocumentModelInput input, string? contentJson)
    {
        if (string.IsNullOrWhiteSpace(contentJson)) return;
        try
        {
            using var doc = JsonDocument.Parse(contentJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            if (root.TryGetProperty("currencies", out var currencies) && currencies.ValueKind == JsonValueKind.Array)
            {
                input.Currencies.Clear();
                MergeCurrenciesFromJson(currencies.GetRawText(), input.Currencies);
            }

            if (root.TryGetProperty("agents", out var agents) && agents.ValueKind == JsonValueKind.Array)
            {
                input.Agents.Clear();
                AddAgentRows(agents, input.Agents);
            }

            if (root.TryGetProperty("recommendations", out var recs) && recs.ValueKind == JsonValueKind.Array)
            {
                input.Recommendations.Clear();
                var order = 0;
                foreach (var r in recs.EnumerateArray())
                {
                    if (r.ValueKind != JsonValueKind.Object) continue;
                    var comment = GetJsonString(r, "comment") ?? string.Empty;
                    var title = GetJsonString(r, "title") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(comment) && string.IsNullOrWhiteSpace(title)) continue;
                    input.Recommendations.Add(new RecommendationItem
                    {
                        Severity = NormalizeSeverity(GetJsonString(r, "severity")),
                        Title = title,
                        Comment = comment,
                        SortOrder = order++
                    });
                }
            }

            DocumentTabContentProjector.Apply(root, input);
        }
        catch (JsonException)
        {
            // Malformed content is treated as empty.
        }
        input.LicenseCompleteness = ComputeLicenseCompleteness(input.InventoriedDevices, input.LicensedDevices);
    }

    /// <summary>Licensed devices as a share of inventoried devices, or empty when either is unknown.</summary>
    public static string ComputeLicenseCompleteness(int inventoriedDevices, int licensedDevices)
    {
        if (inventoriedDevices <= 0 || licensedDevices <= 0) return string.Empty;
        var percent = Math.Min(100m, Math.Round(licensedDevices * 100m / inventoriedDevices, MidpointRounding.AwayFromZero));
        return percent.ToString("0", CultureInfo.InvariantCulture) + "%";
    }

    public static string NormalizeSeverity(string? severity)
    {
        if (string.IsNullOrWhiteSpace(severity)) return "Medium";
        if (severity.Contains("high", StringComparison.OrdinalIgnoreCase) ||
            severity.Contains("priority", StringComparison.OrdinalIgnoreCase) ||
            severity.Equals("Red", StringComparison.OrdinalIgnoreCase))
        {
            return "High";
        }
        if (severity.Contains("low", StringComparison.OrdinalIgnoreCase) ||
            severity.Contains("best", StringComparison.OrdinalIgnoreCase) ||
            severity.Equals("Green", StringComparison.OrdinalIgnoreCase))
        {
            return "Low";
        }
        return "Medium";
    }

    private static string MapStatusToRag(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "Green";
        if (status.Contains("fail", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("critical", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("red", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("error", StringComparison.OrdinalIgnoreCase))
        {
            return "Red";
        }
        if (status.Contains("warn", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("amber", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("degraded", StringComparison.OrdinalIgnoreCase))
        {
            return "Amber";
        }
        return "Green";
    }
}
