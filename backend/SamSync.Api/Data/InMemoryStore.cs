using SamSync.Api.Auth;
using SamSync.Api.Models;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

/// <summary>
/// Thread-safe in-memory store seeded with SAMSync domain data so the API
/// can be exercised immediately without database setup. Designed to be replaced
/// by EF Core + PostgreSQL in the database integration step.
/// </summary>
public sealed class InMemoryStore
{
    public object SyncRoot { get; } = new();

    public List<AccountActivity> Activities { get; } = [];

    public List<DocumentAsset> DocumentAssets { get; } = [];
    public List<DocumentTheme> DocumentThemes { get; } = [];
    public List<DocumentSectionBlock> DocumentSections { get; } = [];
    public List<DocumentTemplate> DocumentTemplates { get; } = [];
    public List<DocumentSnapshot> DocumentSnapshots { get; } = [];

    public InMemoryStore()
    {
        var seed = DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData();
        DocumentAssets.AddRange(seed.Assets);
        DocumentThemes.Add(seed.DefaultTheme);
        DocumentSections.AddRange(seed.Sections);
        DocumentTemplates.AddRange(seed.Templates);

        var defaultTemplate = DocumentTemplates.FirstOrDefault(t => t.TemplateKey == "classic-snow-healthcheck")
            ?? DocumentTemplates.FirstOrDefault();
        if (defaultTemplate is not null && Documents.Count > 0)
        {
            Documents[0].ProjectId = "prj-001";
            Documents[0].TemplateId = defaultTemplate.Id;
        }
    }
    /// <summary>Stands in for ORBIT's orbit.account_indicators view in tests. Null means ORBIT can't be read, as with no database.</summary>
    public List<OrbitIndicatorRow>? OrbitIndicatorRows { get; set; }
    /// <summary>Each account's Snow Atlas connections and stored readings, standing in for shared.platform_connections and
    /// orbit.platform_checks. Null means those tables can't be read.</summary>
    public Dictionary<string, (List<SharedPlatformConnection> Connections, List<OrbitPlatformCheck> Checks)>? SnowAtlas { get; set; } = [];

    /// <summary>People lists by samsync.lookup_catalog category.</summary>
    public Dictionary<string, List<AccountFieldListItem>> FieldLists { get; } = new()
    {
        ["IntelligenceAnalyst"] =
        [
            new AccountFieldListItem { Id = "ia-001", Name = "Hannah Wright" },
            new AccountFieldListItem { Id = "ia-002", Name = "Liam Turner" },
            new AccountFieldListItem { Id = "ia-003", Name = "Samira Patel" },
        ],
        ["ItxmSpecialist"] =
        [
            new AccountFieldListItem { Id = "ix-001", Name = "Daniel Cho" },
        ],
    };

    public List<Account> Accounts { get; } =
    [
        new()
        {
            Id = "acc-001", Name = "Northbridge Financial Group", CustomerType = "Platform",
            Platform = "Snow License Manager", PlatformLocation = "Softcat Hosted (UK South)",
            IsManagedService = true, ManagedServiceType = "SAM Tier 1", RenewalDate = "2026-06-30",
            DeviceCount = 8450, ServiceNowId = "SN-ACC-1042", IsHotCustomer = true,
            HotEscalationLevel = "Priority Escalation (Level 1)", SamSupportOwner = "Samira Patel",
            IntelligenceAnalyst = "Hannah Wright", ItxmSpecialist = "Daniel Cho",
            AccountManager = "Claire Bennett", BillingSchedule = "Annual",
            Vendors = "Microsoft, Adobe, Oracle"
        },
        new()
        {
            Id = "acc-002", Name = "Thames Valley Logistics Ltd", CustomerType = "Intelligence",
            Platform = "Flexera One / Atlas", PlatformLocation = "Customer On-Prem",
            IsManagedService = true, ManagedServiceType = "SAM Tier 2", RenewalDate = "2026-03-15",
            DeviceCount = 3120, ServiceNowId = "SN-ACC-2098", IsHotCustomer = false,
            SamSupportOwner = "Samira Patel", IntelligenceAnalyst = "Liam Turner",
            ItxmSpecialist = "Daniel Cho", AccountManager = "Marcus Evans",
            BillingSchedule = "Quarterly", Vendors = "Microsoft, VMware, IBM"
        }
    ];

    public List<ConsultancyProject> Projects { get; } =
    [
        new()
        {
            Id = "prj-001", ProjectName = "Northbridge Q4 Snow Healthcheck", AccountId = "acc-001",
            AccountName = "Northbridge Financial Group", Consultant = "Alex Mercer",
            Status = "In Progress", WorkType = "Healthcheck", EstimatedHours = 24,
            Chargeable = true, Invoiced = false, Revenue = 4800, GrossProfit = 3120,
            OrderReference = "ORD-91002", PurchaseOrderReference = "PO-NB-4410",
            StatementOfWorkName = "SOW-2026-NB-HC.pdf", BookedDate = "2026-11-18",
            Description = "Full Snow License Manager 9.x & Inventory Server health assessment."
        }
    ];

    public List<ConsultancyTask> Tasks { get; } =
    [
        new()
        {
            Id = "tsk-001", ProjectId = "prj-001", ProjectName = "Northbridge Q4 Snow Healthcheck",
            TaskName = "Validate AD Discovery & Quarantine Settings", Status = "Completed",
            EstimatedHours = 6, BookedDate = "2026-11-18", AssignedTo = "Alex Mercer"
        }
    ];

    public List<SamDocument> Documents { get; } =
    [
        new()
        {
            Id = "doc-001", DocumentName = "Northbridge SLM Healthcheck Report — Q4 2026",
            AccountId = "acc-001", AccountName = "Northbridge Financial Group",
            ProjectName = "Northbridge Q4 Snow Healthcheck", Consultant = "Alex Mercer",
            DocumentDate = "2026-11-28", Status = "Draft", Format = "Classic Snow Healthcheck",
            DaysInBusinessHours = 2.5m, DaysOutOfHours = 0.5m,
            PortalUrl = "https://slm.northbridge.internal", PortalAuthMethod = "SSO",
            InventoriedDevices = 8412, CompliantApplications = 91,
            Sections = new DocumentSections
            {
                IncludeSignOff = true, IncludePlatformOverview = true, IncludeCustomerOverview = true,
                IncludeServerSpecs = true, IncludeSnowServers = true,
                IncludeAgents = true, IncludeSnowAgents = true,
                IncludeConnectors = true, IncludeSimConnectors = true,
                IncludeAdDiscovery = true, IncludeQuarantine = true, IncludeSmaccSettings = true,
                IncludeCurrencyManagement = true, IncludeUsers = true,
                IncludeCompliance = true, IncludePlatformUtilisation = true,
                IncludeCloudMetering = true,
                IncludeRecommendations = true, IncludeHealthcheckAdvice = true
            }
        }
    ];

    public List<MasterServer> Servers { get; } =
    [
        new()
        {
            Id = "srv-001", ServerName = "SC-SLM-NB01.softcat.local", AccountId = "acc-001", AccountName = "Northbridge Financial Group",
            Owner = "Softcat Owned", Purpose = "SLM", ApplicationVersion = "9.34.1",
            OperatingSystem = "Windows Server 2022", CpuSpec = "8 vCPU", RamGb = 32,
            BackupMethod = "Druva", HardwareSpecStatus = "Green", ApplicationVersionStatus = "Green",
            CpuUsagePercent = 42, RamUsageGb = 19.4,
            Drives = [new() { DriveName = "C:\\", TotalGb = 120, FreeGb = 48 }],
            Services = [new() { ServiceName = "SnowLicenseManagerWeb", Status = "Running" }],
            Automations = [new() { AutomationName = "Daily Data Update Job", LastRunStatus = "Success", LastRunTime = "2026-12-02 03:15" }]
        }
    ];

    /// <summary>Release notes pages synced with the docs.flexera.com Sync button (shared.vendor_release_notes in Postgres).</summary>
    public List<SharedVendorReleaseNote> VendorReleaseNotes { get; } = [];

    public List<HotCustomerPeriod> HotPeriods { get; } = [];

    public List<SupportCase> Cases { get; } =
    [
        new()
        {
            Id = "cas-001", CaseNumber = "CS0482910", ServiceNowId = "sn-case-8812",
            AccountName = "Northbridge Financial Group", ContactName = "David Finch",
            AssignedUser = "Samira Patel", IsActive = true, Priority = "P2", State = "Open",
            ShortDescription = "M365 SIM connector token refresh warning in SLM", OpenedAt = "2026-12-01",
            CaseSource = "ServiceNow", UpdatedOnSn = "2026-12-02 08:40"
        }
    ];

    public List<ServiceNowAccountMapping> Mappings { get; } =
    [
        new()
        {
            Id = "map-001", ServiceNowAccountName = "Northbridge Financial PLC", ServiceNowId = "SN-ACC-1042",
            MappedAccountId = "acc-001", MappedAccountName = "Northbridge Financial Group",
            Status = "Mapped", FirstSeen = "2026-09-01", LastSeen = "2026-12-02"
        }
    ];

    public List<BugReport> Bugs { get; } =
    [
        new()
        {
            Id = "bug-001", Title = "Server Overview marked Success automations as Critical Red in legacy app",
            Description = "Resolved in SAMSync 2.0.", Repeatable = true, Severity = "Medium",
            CreatedBy = "Samira Patel", CreatedOn = "2026-11-20"
        }
    ];

    public List<FeatureRequest> Features { get; } =
    [
        new()
        {
            Id = "ftr-001", Title = "Unified login with internal colleague web app",
            Description = "Share Entra ID OIDC SSO and customer crosswalk across both portals.",
            Priority = "High", RequestedBy = "Owen Harrison", CreatedOn = "2026-11-15"
        }
    ];

    public List<AppUser> Users { get; } =
    [
        new() { Id = "usr-001", FullName = "Owen Harrison", Email = "owenha@softcat.com", Role = Roles.Admin, TeamName = "SAM Technical", Specialties = "Snow SLM, Atlas, Architecture", ServiceNowId = "sn-usr-101", IsActive = true },
        new() { Id = "usr-002", FullName = "Alex Mercer", Email = "alexme@softcat.com", Role = Roles.Consultant, TeamName = "SAM Consultancy", Specialties = "Snow Healthcheck, Flexera", ServiceNowId = "sn-usr-102", IsActive = true },
        new() { Id = "usr-003", FullName = "Samira Patel", Email = "samirapa@softcat.com", Role = Roles.Support, TeamName = "SAM Support", Specialties = "SIM Connectors, ServiceNow", ServiceNowId = "sn-usr-103", IsActive = true },
        new() { Id = "usr-004", FullName = "Jordan Blake", Email = "jordanbl@softcat.com", Role = Roles.Cjt, TeamName = "CJT Operations", Specialties = "SOW, Invoicing", IsActive = true },
        new() { Id = "usr-005", FullName = "Morgan Reid", Email = "morganre@softcat.com", Role = Roles.ReadOnly, TeamName = "SAM Intelligence", Specialties = "Reporting", IsActive = true }
    ];

    public List<ImpersonationLogEntry> ImpersonationLogs { get; } = [];

    public Dictionary<string, PageOverride> PageOverrides { get; } = new();
    public List<CustomPage> CustomPages { get; } = [];
    public List<SharedApiClient> ApiClients { get; } = [];

    public List<AccountContact> Contacts { get; } =
    [
        new()
        {
            Id = "cnt-001", AccountId = "acc-001", FullName = "David Finch", Email = "david.finch@example.test",
            ApplicationUsername = "dfinch", ApplicationRole = "IT Asset Manager", AccountPermission = "Administrator",
            InviteDate = "2025-03-01", LastActivityDate = "2026-11-28", IsLeadContact = true
        }
    ];

    public List<AccountProduct> AccountProducts { get; } =
    [
        new()
        {
            Id = "ap-001", AccountId = "acc-001", AccountName = "Northbridge Financial Group",
            ProductName = "Snow License Manager Enterprise", ProductSet = "Snow Core",
            ProductVendor = "Flexera / Snow", OrderReference = "ORD-88241", Schedule = "Annual",
            RenewalId = "ren-001", PassedAggregationTest = true, PassedPortalTest = true
        },
        new()
        {
            Id = "ap-002", AccountId = "acc-001", AccountName = "Northbridge Financial Group",
            ProductName = "SIM Connector — Microsoft 365", ProductSet = "SIM Connectors",
            ProductVendor = "Flexera / Snow", OrderReference = "ORD-88242", Schedule = "Annual",
            RenewalId = "ren-001", PassedAggregationTest = true, PassedPortalTest = true
        }
    ];

    public List<AccountRenewal> Renewals { get; } =
    [
        new()
        {
            Id = "ren-001", AccountId = "acc-001", AccountName = "Northbridge Financial Group",
            BillingSchedule = "Annual", DealLength = "3 Year", StartDate = "2023-07-01",
            EndDate = "2026-06-30", LicenseCount = 8500, Expired = false, NoticeServed = false,
            Note = "Includes Managed Service Tier 1 uplift", ApplicableProductIds = ["ap-001", "ap-002"]
        }
    ];

    public List<TimelineNote> Notes { get; } =
    [
        new()
        {
            Id = "note-001", EntityType = "Account", EntityId = "acc-001",
            AuthorName = "Samira Patel", AuthorRole = Roles.Support,
            Body = "Confirmed 8,500 Snow License Manager + M365 SIM Connector entitlement matches renewal ORD-88241.",
            CreatedAt = "2026-11-28 14:22"
        }
    ];
}
