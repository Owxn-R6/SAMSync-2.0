using System.Security.Cryptography;
using System.Text.Json;
using Admin.Api.Auth;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Data;

public sealed record DemoAccountSummary(Guid Id, string Name, string? SoftcatAcctCode, string? ServicenowAccountId = null);

public sealed record DemoImpersonationLog(
    string Id,
    string Action,
    string ImpersonationSessionId,
    string AdminUserId,
    string AdminFullName,
    string AdminEmail,
    string TargetUserId,
    string TargetFullName,
    string TargetEmail,
    string TargetRole,
    string? Reason,
    string? StopReason,
    string OccurredAt);

public sealed class AdminInMemoryStore
{
    public object SyncRoot { get; } = new();

    public List<SharedUser> Users { get; }
    public List<SharedAccessRequest> AccessRequests { get; }
    public List<SharedApiClient> ApiClients { get; }
    public List<SharedPageOverride> PageOverrides { get; }
    public List<SharedCustomPage> CustomPages { get; }
    public List<SharedPlatformConnection> Connections { get; }
    public List<SharedConnectionDataset> ConnectionDatasets { get; }
    public List<PlatformConnectorTestLog> ConnectorTestLogs { get; }
    public List<PlatformOutboundSyncJob> OutboundSyncJobs { get; }
    public List<ServiceNowCodeMapping> ServiceNowCodeMappings { get; } = [];
    public List<ServiceNowAutoRaise> ServiceNowAutoRaise { get; } = [];
    public List<PlatformDatasetPollRun> DatasetPollRuns { get; } = [];
    public List<PlatformDatasetPollRunItem> DatasetPollRunItems { get; } = [];
    /// <summary>Made-up case records in the shape the ServiceNow connector stores.</summary>
    public List<string> ServiceNowCaseRecords { get; } =
    [
        """{"priority":{"value":"1","display_value":"1 - Critical"},"state":{"value":"1","display_value":"New"}}""",
        """{"priority":{"value":"2","display_value":"2 - High"},"state":{"value":"10","display_value":"Open"}}""",
        """{"priority":{"value":"3","display_value":"3 - Moderate"},"state":{"value":"18","display_value":"Awaiting Info"}}""",
        """{"priority":{"value":"4","display_value":"4 - Low"},"state":{"value":"3","display_value":"Closed"}}""",
    ];
    public List<DemoAccountSummary> Accounts { get; }
    public List<PlatformAutomationRule> AutomationRules { get; }
    public List<PlatformAutomationJobRun> JobRuns { get; }
    public List<PlatformSyncWatermark> Watermarks { get; }
    public List<SharedAuditLog> AuditLogs { get; }
    public List<DemoImpersonationLog> ImpersonationLogs { get; }
    public List<DocumentAsset> DocumentAssets { get; }
    public List<DocumentTheme> DocumentThemes { get; }
    public List<DocumentSectionBlock> DocumentSectionBlocks { get; }
    public List<DocumentTemplate> DocumentTemplates { get; }
    public List<DocumentSnapshot> DocumentSnapshots { get; }
    public List<PlatformGeneratedFile> GeneratedFiles { get; }
    public List<SamEmailTemplate> EmailTemplates { get; }

    public AdminInMemoryStore()
    {
        var now = DateTimeOffset.UtcNow;

        var demoAdminId = AdminDemoAuthHandler.DemoAdminId;
        var secondAdminId = Guid.Parse("10000000-0000-0000-0000-000000000002");
        var leadId = Guid.Parse("10000000-0000-0000-0000-000000000003");
        var consultantId = Guid.Parse("10000000-0000-0000-0000-000000000004");
        var supportId = Guid.Parse("10000000-0000-0000-0000-000000000005");

        Users =
        [
            new SharedUser
            {
                Id = demoAdminId,
                FullName = "Sam Taylor",
                Email = "sam.taylor@example.com",
                AppRole = "Admin",
                TeamName = "SAM Platform Engineering",
                Specialties = "Architecture, Automation, Snow Atlas",
                ServicenowUserId = "SN-USR-001",
                IsActive = true,
                CreatedAt = now.AddDays(-120),
                UpdatedAt = now.AddDays(-2),
            },
            new SharedUser
            {
                Id = secondAdminId,
                FullName = "Jamie Carter",
                Email = "jamie.carter@example.com",
                AppRole = "Admin",
                TeamName = "SAM Operations",
                Specialties = "ORBIT, Tech Health, Snow SLM",
                ServicenowUserId = "SN-USR-002",
                IsActive = true,
                CreatedAt = now.AddDays(-120),
                UpdatedAt = now.AddDays(-1),
            },
            new SharedUser
            {
                Id = leadId,
                FullName = "Claire Bennett",
                Email = "claire.bennett@example.com",
                AppRole = "Lead",
                TeamName = "SAM Advisory",
                Specialties = "Microsoft, Commercial QBR",
                ServicenowUserId = "SN-USR-014",
                IsActive = true,
                CreatedAt = now.AddDays(-90),
                UpdatedAt = now.AddDays(-4),
            },
            new SharedUser
            {
                Id = consultantId,
                FullName = "Liam Patel",
                Email = "liam.patel@example.com",
                AppRole = "Consultant",
                TeamName = "SAM Delivery",
                Specialties = "Healthchecks, Flexera",
                ServicenowUserId = "SN-USR-022",
                IsActive = true,
                CreatedAt = now.AddDays(-60),
                UpdatedAt = now.AddDays(-5),
            },
            new SharedUser
            {
                Id = supportId,
                FullName = "Hannah Brooks",
                Email = "hannah.brooks@example.com",
                AppRole = "Support",
                TeamName = "SAM Support Desk",
                Specialties = "ServiceNow Cases, Aternity",
                ServicenowUserId = "SN-USR-031",
                IsActive = true,
                CreatedAt = now.AddDays(-45),
                UpdatedAt = now.AddDays(-3),
            },
        ];

        AccessRequests =
        [
            new SharedAccessRequest
            {
                Id = Guid.Parse("20000000-0000-0000-0000-000000000001"),
                FullName = "Marcus Sterling",
                Email = "marcus.sterling@example.com",
                TeamName = "Commercial Renewal Desk",
                RequestedRole = "CJT",
                Justification = "Needs visibility into Sync renewal schedules and ORBIT QBR readiness.",
                Status = "Pending",
                CreatedAt = now.AddHours(-6),
                UpdatedAt = now.AddHours(-6),
            }
        ];

        var samplePerms = new Dictionary<string, string>
        {
            ["accounts"] = "read",
            ["cases"] = "write",
            ["releases"] = "read",
            ["automation"] = "write",
        };
        var dummySecretHash = PasswordHashing.HashPassword("sam_sec_demo_placeholder_0001");
        ApiClients =
        [
            new SharedApiClient
            {
                Id = Guid.Parse("30000000-0000-0000-0000-000000000001"),
                Name = "Platform Integration Client",
                Description = "Service credentials for integrations across Sync & ORBIT",
                ClientId = "sam_cli_demo_int_001",
                SecretPrefix = "sam_sec_demo_p",
                SecretHash = dummySecretHash,
                PermissionsJson = UnifiedApiPermissionCatalog.SerializePermissions(samplePerms),
                IsActive = true,
                LastUsedAt = now.AddMinutes(-18),
                LastUsedIp = "10.0.4.12",
                CreatedByEmail = "sam.taylor@example.com",
                CreatedAt = now.AddDays(-14),
                UpdatedAt = now.AddDays(-1),
            }
        ];

        PageOverrides =
        [
            new SharedPageOverride
            {
                AppKey = "samsync",
                RoutePath = "/",
                Title = "Sync Operations Hub",
                Description = "Daily customer operations, healthchecks, and renewal triage.",
                CustomHtml = "<div style=\"background:var(--info-bg);border:1px solid var(--info-border);padding:10px 14px;border-radius:6px;\"><strong>Platform Notice:</strong> Shared admin governance is now managed via the Unified Admin Console.</div>",
                UpdatedBy = "Sam Taylor",
                UpdatedAt = now.AddDays(-1),
            },
            new SharedPageOverride
            {
                AppKey = "orbit",
                RoutePath = "/",
                Title = "ORBIT Customer Intelligence",
                Description = "Live Snow Atlas, SLM, Aternity, and Engagement telemetry.",
                CustomHtml = "",
                UpdatedBy = "Jamie Carter",
                UpdatedAt = now.AddDays(-2),
            }
        ];

        CustomPages =
        [
            new SharedCustomPage
            {
                AppKey = "samsync",
                Slug = "runbook-links",
                Title = "SAM Ops Runbooks",
                Description = "Standard operating procedures for consultants.",
                HtmlContent = "<div class=\"card\"><h3>Runbook Index</h3><p>Refer to Confluence SAM Operations Space for Snow Atlas onboarding checklists.</p></div>",
                UpdatedBy = "Sam Taylor",
                UpdatedAt = now.AddDays(-5),
            }
        ];

        var acct1 = Guid.Parse("40000000-0000-0000-0000-000000000001");
        var acct2 = Guid.Parse("40000000-0000-0000-0000-000000000002");
        Accounts =
        [
            new DemoAccountSummary(acct1, "Contoso Health NHS Trust", "SC-ACC-1042"),
            new DemoAccountSummary(acct2, "Northwind Financial Group", "SC-ACC-2091"),
        ];

        var connAtlasId = Guid.Parse("50000000-0000-0000-0000-000000000001");
        var connSnId = Guid.Parse("50000000-0000-0000-0000-000000000002");

        Connections =
        [
            new SharedPlatformConnection
            {
                Id = connAtlasId,
                AccountId = acct1,
                PlatformType = "SnowAtlas",
                ConnectionName = "Contoso Snow Atlas EU",
                BaseUrl = "https://eu.snowsoftware.io/api",
                TenantOrSiteKey = "contoso-nhs-prod",
                AuthMode = "OAuthClientCredentials",
                KeyVaultSecretRef = "kv-snowatlas-contoso-secret",
                IsSpeShared = false,
                IsEnabled = true,
                RateLimitRpm = 60,
                ConsecutiveFailures = 0,
                CircuitState = "Closed",
                HasCredentials = true,
                ClientIdDisplay = "snow-atlas-contoso-svc",
                SecretHint = "••••a8f2",
                LastTestedAt = now.AddHours(-2),
                LastTestStatus = "Succeeded",
                CreatedAt = now.AddDays(-40),
                UpdatedAt = now.AddHours(-2),
            },
            new SharedPlatformConnection
            {
                Id = connSnId,
                AccountId = null,
                PlatformType = "ServiceNow",
                ConnectionName = "Demo ServiceNow Prod",
                BaseUrl = "https://example.service-now.com",
                TenantOrSiteKey = "demo-prod",
                AuthMode = "OAuthClientCredentials",
                KeyVaultSecretRef = "kv-servicenow-oauth-prod",
                IsSpeShared = true,
                IsEnabled = true,
                RateLimitRpm = 90,
                ConsecutiveFailures = 0,
                CircuitState = "Closed",
                HasCredentials = true,
                ClientIdDisplay = "samsync-sn-integration",
                SecretHint = "••••9c14",
                LastTestedAt = now.AddMinutes(-35),
                LastTestStatus = "Succeeded",
                CreatedAt = now.AddDays(-90),
                UpdatedAt = now.AddMinutes(-35),
            }
        ];

        ConnectionDatasets =
        [
            new SharedConnectionDataset
            {
                Id = Guid.Parse("51000000-0000-0000-0000-000000000001"),
                ConnectionId = connAtlasId,
                DatasetKey = "devices_summary",
                DisplayName = "Snow Atlas Device Health Summary",
                Direction = "Inbound",
                TargetSchema = "orbit",
                TargetTable = "platform_checks",
                PollingIntervalMinutes = 60,
                IsEnabled = true,
                SelectedFieldsJson = "[\"tenantId\",\"totalDevices\",\"activeDevices\",\"staleDevices\",\"quarantineCount\",\"extenderAgents\",\"summary\",\"updatedAt\"]",
                FilterConfigJson = "{}",
                LastWatermark = now.AddMinutes(-22).ToString("O"),
                LastPolledAt = now.AddMinutes(-22),
                LastPollStatus = "Succeeded",
                LastRecordCount = 40,
                CreatedAt = now.AddDays(-30),
                UpdatedAt = now.AddMinutes(-22),
            },
            new SharedConnectionDataset
            {
                Id = Guid.Parse("51000000-0000-0000-0000-000000000002"),
                ConnectionId = connSnId,
                DatasetKey = "cases",
                DisplayName = "ServiceNow Customer Service Cases",
                Direction = "Bidirectional",
                TargetSchema = "shared",
                TargetTable = "cases",
                PollingIntervalMinutes = 15,
                IsEnabled = true,
                SelectedFieldsJson = "[\"sys_id\",\"number\",\"account\",\"contact\",\"assigned_to\",\"priority\",\"state\",\"active\",\"short_description\",\"sys_updated_on\"]",
                FilterConfigJson = "{}",
                LastWatermark = now.AddMinutes(-12).ToString("yyyy-MM-dd HH:mm:ss"),
                LastPolledAt = now.AddMinutes(-12),
                LastPollStatus = "Succeeded",
                LastRecordCount = 14,
                CreatedAt = now.AddDays(-60),
                UpdatedAt = now.AddMinutes(-12),
            }
        ];

        ConnectorTestLogs =
        [
            new PlatformConnectorTestLog
            {
                Id = Guid.Parse("52000000-0000-0000-0000-000000000001"),
                ConnectionId = connSnId,
                PlatformType = "ServiceNow",
                TestMode = "Scheduled",
                Status = "Succeeded",
                HttpStatusCode = 200,
                LatencyMs = 142,
                Message = "HTTP 200 OK from /api/now/table/sys_user.",
                TriggeredBy = "ScheduledPoller",
                TestedAt = now.AddMinutes(-35),
            },
            new PlatformConnectorTestLog
            {
                Id = Guid.Parse("52000000-0000-0000-0000-000000000002"),
                ConnectionId = connAtlasId,
                PlatformType = "SnowAtlas",
                TestMode = "Saved",
                Status = "Succeeded",
                HttpStatusCode = 200,
                LatencyMs = 188,
                Message = "HTTP 200 OK from /api/v1/tenants.",
                TriggeredBy = "sam.taylor@example.com",
                TestedAt = now.AddHours(-2),
            }
        ];

        OutboundSyncJobs =
        [
            new PlatformOutboundSyncJob
            {
                Id = Guid.Parse("53000000-0000-0000-0000-000000000001"),
                ConnectionId = connSnId,
                SourceApp = "samsync",
                EntityTable = "shared.cases",
                EntityId = Guid.Parse("54000000-0000-0000-0000-000000000001"),
                Operation = "Create",
                ExternalId = "CS0014829",
                IdempotencyKey = "case-create-54000000000000000000000000000001",
                PayloadJson = "{\"short_description\":\"Annual Healthcheck Follow-up\",\"priority\":\"3\"}",
                Status = "Succeeded",
                RetryCount = 0,
                MaxRetries = 5,
                NextAttemptAt = now.AddHours(-1),
                ResponseJson = "{\"sys_id\":\"sn-sys-001\",\"number\":\"CS0014829\"}",
                CreatedAt = now.AddHours(-1),
                ProcessedAt = now.AddHours(-1).AddSeconds(2),
            },
            new PlatformOutboundSyncJob
            {
                Id = Guid.Parse("53000000-0000-0000-0000-000000000002"),
                ConnectionId = connSnId,
                SourceApp = "orbit",
                EntityTable = "shared.cases",
                EntityId = Guid.Parse("54000000-0000-0000-0000-000000000002"),
                Operation = "Create",
                ExternalId = null,
                IdempotencyKey = "case-create-54000000000000000000000000000002",
                PayloadJson = "{\"short_description\":\"ORBIT: Stale device threshold breached\",\"priority\":\"2\"}",
                Status = "DeadLetter",
                RetryCount = 5,
                MaxRetries = 5,
                NextAttemptAt = now.AddMinutes(-20),
                LastError = "HTTP 503 Service Unavailable from ServiceNow table endpoint.",
                CreatedAt = now.AddHours(-3),
                ProcessedAt = now.AddMinutes(-20),
            }
        ];

        AutomationRules =
        [
            new PlatformAutomationRule
            {
                Id = Guid.Parse("60000000-0000-0000-0000-000000000001"),
                Name = "Renewal Expiry Check",
                Description = "Scans shared.account_renewals for upcoming 30/60/90 day expiries.",
                TargetApp = "samsync",
                JobKey = "renewals.expiry_check",
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 720,
                ConditionsJson = "{}",
                ActionsJson = "[{\"type\":\"mark_expired_renewals\"}]",
                IsEnabled = true,
                IsBuiltIn = true,
                LastRunAt = now.AddHours(-3),
                LastRunStatus = "Succeeded",
                CreatedByEmail = "system@samsync",
                CreatedAt = now.AddDays(-60),
                UpdatedAt = now.AddHours(-3),
            },
            new PlatformAutomationRule
            {
                Id = Guid.Parse("60000000-0000-0000-0000-000000000002"),
                Name = "ORBIT Snow Atlas Poller",
                Description = "Polls enabled Snow Atlas tenants and updates orbit.platform_checks.",
                TargetApp = "orbit",
                JobKey = "orbit.atlas.poll",
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 60,
                ConditionsJson = "{}",
                ActionsJson = "[]",
                IsEnabled = true,
                IsBuiltIn = true,
                LastRunAt = now.AddMinutes(-22),
                LastRunStatus = "Succeeded",
                CreatedByEmail = "system@samsync",
                CreatedAt = now.AddDays(-30),
                UpdatedAt = now.AddMinutes(-22),
            }
        ];

        JobRuns =
        [
            new PlatformAutomationJobRun
            {
                Id = Guid.NewGuid(),
                JobName = "orbit.atlas.poll",
                TargetApp = "orbit",
                TriggerSource = "Schedule",
                Status = "Succeeded",
                StartedAt = now.AddMinutes(-22),
                FinishedAt = now.AddMinutes(-21),
                SummaryJson = "{\"tenantsChecked\":40,\"warnings\":1}",
            },
            new PlatformAutomationJobRun
            {
                Id = Guid.NewGuid(),
                JobName = "renewals.expiry_check",
                TargetApp = "samsync",
                TriggerSource = "Schedule",
                Status = "Succeeded",
                StartedAt = now.AddHours(-3),
                FinishedAt = now.AddHours(-3).AddSeconds(4),
                SummaryJson = "{\"expiringSoon\":3}",
            }
        ];

        Watermarks =
        [
            new PlatformSyncWatermark
            {
                Id = Guid.NewGuid(),
                IntegrationName = "SnowAtlas",
                RunId = JobRuns[0].Id.ToString(),
                Status = "Idle",
                LastAttemptAt = now.AddMinutes(-21),
                LastSuccessfulSyncAt = now.AddMinutes(-21),
                RetrievedRecordCount = 40,
                UpsertedRecordCount = 40,
                UpdatedAt = now.AddMinutes(-21),
            }
        ];

        AuditLogs =
        [
            new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = demoAdminId,
                SourceApp = "admin",
                Action = "ApiClientCreated",
                EntitySchema = "shared",
                EntityTable = "api_clients",
                EntityId = ApiClients[0].Id,
                DiffJson = JsonSerializer.Serialize(new { name = ApiClients[0].Name, clientId = ApiClients[0].ClientId }),
                OccurredAt = now.AddDays(-1),
            },
            new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = secondAdminId,
                SourceApp = "orbit",
                Action = "PlatformConnectionTested",
                EntitySchema = "shared",
                EntityTable = "platform_connections",
                EntityId = Connections[0].Id,
                DiffJson = JsonSerializer.Serialize(new { displayName = Connections[0].ConnectionName, status = "Success" }),
                OccurredAt = now.AddHours(-2),
            }
        ];

        ImpersonationLogs = [];

        var seedBundle = DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData();
        DocumentAssets = [.. seedBundle.Assets];
        DocumentThemes = [seedBundle.DefaultTheme];
        DocumentSectionBlocks = [.. seedBundle.Sections];
        DocumentTemplates = [.. seedBundle.Templates];

        var sampleTemplate = DocumentTemplates.FirstOrDefault(t => t.TemplateKey == "classic-snow-healthcheck") ?? DocumentTemplates[0];
        var sampleGenFileId = Guid.Parse("75000000-0000-0000-0000-000000000001");
        var sampleSnapshotId = Guid.Parse("76000000-0000-0000-0000-000000000001");
        var sampleHtml = "<!DOCTYPE html><html><body><h1>Contoso Health NHS Trust — Annual Snow Healthcheck</h1><p>Demo seeded snapshot.</p></body></html>";

        GeneratedFiles =
        [
            new PlatformGeneratedFile
            {
                Id = sampleGenFileId,
                SourceApp = "samsync",
                AccountId = acct1,
                RequestedByUserId = demoAdminId,
                ArtifactType = "HealthcheckPdf",
                Status = "Completed",
                ProgressPct = 100,
                BlobUri = "memory://generated-files/demo/contoso-healthcheck-v1.pdf",
                MetadataJson = JsonSerializer.Serialize(new { templateKey = sampleTemplate.TemplateKey, versionNumber = 1 }),
                RequestedAt = now.AddHours(-4),
                CompletedAt = now.AddHours(-4).AddSeconds(3),
            }
        ];

        DocumentSnapshots =
        [
            new DocumentSnapshot
            {
                Id = sampleSnapshotId,
                SourceApp = "samsync",
                DocumentId = Guid.Parse("77000000-0000-0000-0000-000000000001"),
                AccountId = acct1,
                TemplateId = sampleTemplate.Id,
                TemplateVersion = sampleTemplate.Version,
                VersionNumber = 1,
                Title = "Contoso Health NHS Trust — Classic Snow Healthcheck (Demo Snapshot)",
                Status = "Final",
                IsFrozen = true,
                DataSnapshotJson = "{\"customerName\":\"Contoso Health NHS Trust\"}",
                RenderedHtml = sampleHtml,
                RenderedHtmlSha256 = HtmlSanitizer.ComputeSha256Hex(sampleHtml),
                PdfBlobUri = "memory://generated-files/demo/contoso-healthcheck-v1.pdf",
                PdfSizeBytes = 1024,
                GeneratedFileId = sampleGenFileId,
                CreatedAt = now.AddHours(-4),
                CreatedByUserId = demoAdminId,
                CreatedByEmail = "sam.taylor@example.com",
            }
        ];

        EmailTemplates = [.. SamEmailTemplate.SeedDefaults()];
    }

    // Always has a capital, small letters, a special character and (with the 2 digits on the end) a number,
    // so it passes SamSyncOrbit.SharedData.Auth.PasswordRules
    public static string GenerateTemporaryPassword()
        => "S@mSync-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToUpperInvariant() + RandomNumberGenerator.GetInt32(10, 100);
}
