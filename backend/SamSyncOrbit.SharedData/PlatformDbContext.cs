using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    // shared.*
    public DbSet<SharedUser> Users => Set<SharedUser>();
    public DbSet<SharedLocalCredential> LocalCredentials => Set<SharedLocalCredential>();
    public DbSet<SharedAccessRequest> AccessRequests => Set<SharedAccessRequest>();
    public DbSet<SharedUserPreference> UserPreferences => Set<SharedUserPreference>();
    public DbSet<SharedAccount> Accounts => Set<SharedAccount>();
    public DbSet<SharedAccountIdentifier> AccountIdentifiers => Set<SharedAccountIdentifier>();
    public DbSet<SharedContact> Contacts => Set<SharedContact>();
    public DbSet<SharedPlatformConnection> PlatformConnections => Set<SharedPlatformConnection>();
    public DbSet<SharedConnectionDataset> ConnectionDatasets => Set<SharedConnectionDataset>();
    public DbSet<SharedConnectorRecord> ConnectorRecords => Set<SharedConnectorRecord>();
    public DbSet<SharedVendorReleaseNote> VendorReleaseNotes => Set<SharedVendorReleaseNote>();
    public DbSet<SharedProduct> Products => Set<SharedProduct>();
    public DbSet<SharedAccountProduct> AccountProducts => Set<SharedAccountProduct>();
    public DbSet<SharedAccountRenewal> AccountRenewals => Set<SharedAccountRenewal>();
    public DbSet<SharedRenewalProduct> RenewalProducts => Set<SharedRenewalProduct>();
    public DbSet<SharedCase> Cases => Set<SharedCase>();
    public DbSet<SharedTimelineNote> TimelineNotes => Set<SharedTimelineNote>();
    public DbSet<SharedAuditLog> AuditLogs => Set<SharedAuditLog>();
    public DbSet<SharedAppSetting> AppSettings => Set<SharedAppSetting>();
    public DbSet<SharedCaseSummary> CaseSummaries => Set<SharedCaseSummary>();
    public DbSet<SharedVendorCaseLink> VendorCaseLinks => Set<SharedVendorCaseLink>();
    public DbSet<DocumentAsset> DocumentAssets => Set<DocumentAsset>();
    public DbSet<DocumentTheme> DocumentThemes => Set<DocumentTheme>();
    public DbSet<DocumentSectionBlock> DocumentSectionBlocks => Set<DocumentSectionBlock>();
    public DbSet<DocumentTemplate> DocumentTemplates => Set<DocumentTemplate>();
    public DbSet<DocumentSnapshot> DocumentSnapshots => Set<DocumentSnapshot>();

    // samsync.*
    public DbSet<SamAccountActivity> AccountActivities => Set<SamAccountActivity>();
    public DbSet<SamActivityContact> ActivityContacts => Set<SamActivityContact>();
    public DbSet<SamProblem> Problems => Set<SamProblem>();
    public DbSet<SamProblemCase> ProblemCases => Set<SamProblemCase>();
    public DbSet<SamProblemSuggestion> ProblemSuggestions => Set<SamProblemSuggestion>();
    public DbSet<SamAccountPlan> AccountPlans => Set<SamAccountPlan>();
    public DbSet<SamAccountPlanItem> AccountPlanItems => Set<SamAccountPlanItem>();
    public DbSet<SamLookupItem> LookupCatalog => Set<SamLookupItem>();
    public DbSet<SamAccountProfile> AccountProfiles => Set<SamAccountProfile>();
    public DbSet<SamHotCustomerPeriod> HotCustomerPeriods => Set<SamHotCustomerPeriod>();
    public DbSet<SamConsultancyProject> ConsultancyProjects => Set<SamConsultancyProject>();
    public DbSet<SamConsultancyTask> ConsultancyTasks => Set<SamConsultancyTask>();
    public DbSet<SamDocumentEntity> Documents => Set<SamDocumentEntity>();
    public DbSet<SamDocumentRecommendation> DocumentRecommendations => Set<SamDocumentRecommendation>();
    public DbSet<SamMasterServer> MasterServers => Set<SamMasterServer>();
    public DbSet<SamServerPerformanceLog> ServerPerformanceLogs => Set<SamServerPerformanceLog>();

    // orbit.* is in OrbitDbContext (issue #33)

    // platform.*
    public DbSet<PlatformOutboxEvent> OutboxEvents => Set<PlatformOutboxEvent>();
    public DbSet<PlatformAppEvent> AppEvents => Set<PlatformAppEvent>();
    public DbSet<PlatformNotification> Notifications => Set<PlatformNotification>();
    public DbSet<PlatformGeneratedFile> GeneratedFiles => Set<PlatformGeneratedFile>();
    public DbSet<PlatformAutomationJobRun> AutomationJobRuns => Set<PlatformAutomationJobRun>();
    public DbSet<PlatformSyncWatermark> SyncWatermarks => Set<PlatformSyncWatermark>();
    public DbSet<PlatformAutomationRule> AutomationRules => Set<PlatformAutomationRule>();
    public DbSet<SharedApiClient> ApiClients => Set<SharedApiClient>();
    public DbSet<SamCalendarScheduleRule> CalendarScheduleRules => Set<SamCalendarScheduleRule>();
    public DbSet<SamCalendarRuleAccountSetting> CalendarRuleAccountSettings => Set<SamCalendarRuleAccountSetting>();
    public DbSet<SamCalendarEvent> CalendarEvents => Set<SamCalendarEvent>();
    public DbSet<SharedPageOverride> SharedPageOverrides => Set<SharedPageOverride>();
    public DbSet<SharedCustomPage> SharedCustomPages => Set<SharedCustomPage>();
    public DbSet<SharedImpersonationHandoff> ImpersonationHandoffs => Set<SharedImpersonationHandoff>();
    public DbSet<SharedPasswordLink> PasswordLinks => Set<SharedPasswordLink>();
    public DbSet<SharedContactSuppression> ContactSuppressions => Set<SharedContactSuppression>();
    public DbSet<PlatformConnectionSecret> ConnectionSecrets => Set<PlatformConnectionSecret>();
    public DbSet<PlatformConnectorTestLog> ConnectorTestLogs => Set<PlatformConnectorTestLog>();
    public DbSet<PlatformOutboundSyncJob> OutboundSyncJobs => Set<PlatformOutboundSyncJob>();
    public DbSet<ServiceNowCodeMapping> ServiceNowCodeMappings => Set<ServiceNowCodeMapping>();
    public DbSet<ServiceNowAutoRaise> ServiceNowAutoRaise => Set<ServiceNowAutoRaise>();
    public DbSet<PlatformBulkImportBatch> BulkImportBatches => Set<PlatformBulkImportBatch>();
    public DbSet<PlatformDatasetPollRun> DatasetPollRuns => Set<PlatformDatasetPollRun>();
    public DbSet<PlatformDatasetPollRunItem> DatasetPollRunItems => Set<PlatformDatasetPollRunItem>();

    /// <summary>Issue #30: set by the automation engine while a rule runs, so the events its changes raise carry the rule (loop protection).
    /// The context is pooled: whoever sets these clears them.</summary>
    public Guid? AutomationRuleId { get; set; }
    public int AutomationDepth { get; set; }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Automation.AppEventCapture.Capture(this);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Automation.AppEventCapture.Capture(this);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // shared.*
        modelBuilder.Entity<SharedUser>(e =>
        {
            e.ToTable("users", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasColumnType("citext");
        });

        modelBuilder.Entity<SharedLocalCredential>(e =>
        {
            e.ToTable("local_credentials", "shared");
            e.HasKey(x => x.UserId);
        });

        modelBuilder.Entity<SharedAccessRequest>(e =>
        {
            e.ToTable("access_requests", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasColumnType("citext");
        });

        modelBuilder.Entity<SharedUserPreference>(e =>
        {
            e.ToTable("user_preferences", "shared");
            e.HasKey(x => x.UserId);
            e.Property(x => x.ChannelsJson).HasColumnType("jsonb");
            e.Property(x => x.DashboardPrefsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedAccount>(e =>
        {
            e.ToTable("accounts", "shared");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SharedAccountIdentifier>(e =>
        {
            e.ToTable("account_identifiers", "shared");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SharedContact>(e =>
        {
            e.ToTable("contacts", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasColumnType("citext");
        });

        modelBuilder.Entity<SharedPlatformConnection>(e =>
        {
            e.ToTable("platform_connections", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.MetadataJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedConnectionDataset>(e =>
        {
            e.ToTable("connection_datasets", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.SelectedFieldsJson).HasColumnType("jsonb");
            e.Property(x => x.FilterConfigJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedConnectorRecord>(e =>
        {
            e.ToTable("connector_records", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.PayloadSha256).HasColumnName("payload_sha256");
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedVendorReleaseNote>(e =>
        {
            e.ToTable("vendor_release_notes", "shared");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Url).IsUnique();
            e.Property(x => x.ContentSha256).HasColumnName("content_sha256");
        });

        modelBuilder.Entity<SharedProduct>(e =>
        {
            e.ToTable("products", "shared");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SharedAccountProduct>(e =>
        {
            e.ToTable("account_products", "shared");
            e.HasKey(x => x.Id);
            // Mapped so one SaveChanges can insert a new catalogue product and its account product in the right order
            e.HasOne<SharedProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SharedAccountRenewal>(e =>
        {
            e.ToTable("account_renewals", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.RenewalKeysJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedRenewalProduct>(e =>
        {
            e.ToTable("renewal_products", "shared");
            e.HasKey(x => new { x.RenewalId, x.AccountProductId });
            e.HasOne<SharedAccountRenewal>().WithMany().HasForeignKey(x => x.RenewalId);
            e.HasOne<SharedAccountProduct>().WithMany().HasForeignKey(x => x.AccountProductId);
        });

        modelBuilder.Entity<SharedCase>(e =>
        {
            e.ToTable("cases", "shared");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SharedTimelineNote>(e =>
        {
            e.ToTable("timeline_notes", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.AttachmentsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamAccountActivity>(e =>
        {
            e.ToTable("account_activities", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamAccountPlan>(e =>
        {
            e.ToTable("account_plans", "samsync");
            e.HasKey(x => x.AccountId);
        });

        modelBuilder.Entity<SamAccountPlanItem>(e =>
        {
            e.ToTable("account_plan_items", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamProblem>(e =>
        {
            e.ToTable("problems", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamActivityContact>(e =>
        {
            e.ToTable("activity_contacts", "samsync");
            e.HasKey(x => new { x.ActivityId, x.ContactId });
        });

        modelBuilder.Entity<SamProblemCase>(e =>
        {
            e.ToTable("problem_cases", "samsync");
            e.HasKey(x => new { x.ProblemId, x.CaseId });
        });

        modelBuilder.Entity<SamProblemSuggestion>(e =>
        {
            e.ToTable("problem_suggestions", "samsync");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Signature).IsUnique();
            e.Property(x => x.CaseIdsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedAppSetting>(e =>
        {
            e.ToTable("app_settings", "shared");
            e.HasKey(x => x.Key);
        });

        modelBuilder.Entity<SharedCaseSummary>(e =>
        {
            e.ToTable("case_summaries", "shared");
            e.HasKey(x => x.CaseId);
            e.Property(x => x.SummaryJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedVendorCaseLink>(e =>
        {
            e.ToTable("vendor_case_links", "shared");
            e.HasKey(x => new { x.VendorCaseId, x.CustomerCaseId });
        });

        modelBuilder.Entity<SharedAuditLog>(e =>
        {
            e.ToTable("audit_log", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.DiffJson).HasColumnType("jsonb");
        });

        // samsync.*
        modelBuilder.Entity<SamLookupItem>(e =>
        {
            e.ToTable("lookup_catalog", "samsync");
            e.HasKey(x => x.Id);
            e.Property(x => x.MetadataJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamAccountProfile>(e =>
        {
            e.ToTable("account_profiles", "samsync");
            e.HasKey(x => x.AccountId);
            e.Property(x => x.L3EscalationUserId).HasColumnName("l3_escalation_user_id");
            e.Property(x => x.L3EscalationLookupId).HasColumnName("l3_escalation_lookup_id");
            e.Property(x => x.IntelFlagsJson).HasColumnType("jsonb");
            e.Property(x => x.IntelVendorsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamHotCustomerPeriod>(e =>
        {
            e.ToTable("hot_customer_periods", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamConsultancyProject>(e =>
        {
            e.ToTable("consultancy_projects", "samsync");
            e.HasKey(x => x.Id);
            e.Property(x => x.CurrencyCode).HasColumnType("char(3)");
        });

        modelBuilder.Entity<SamConsultancyTask>(e =>
        {
            e.ToTable("consultancy_tasks", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamDocumentEntity>(e =>
        {
            e.ToTable("documents", "samsync");
            e.HasKey(x => x.Id);
            // Declared so EF inserts the generated file before rows that point at it (FK in db/002, db/013).
            e.HasOne<PlatformGeneratedFile>().WithMany().HasForeignKey(x => x.GeneratedFileId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.TotalConsultancyDays).HasComputedColumnSql("in_hours_days + out_of_hours_days", stored: true);
            e.Property(x => x.SupportCases12m).HasColumnName("support_cases_12m");
            e.Property(x => x.IncludedProductIdsJson).HasColumnType("jsonb");
            e.Property(x => x.SectionFlagsJson).HasColumnType("jsonb");
            e.Property(x => x.SignoffJson).HasColumnType("jsonb");
            e.Property(x => x.AssessmentMetricsJson).HasColumnType("jsonb");
            e.Property(x => x.CurrenciesJson).HasColumnType("jsonb");
            e.Property(x => x.AgentsJson).HasColumnType("jsonb");
            e.Property(x => x.CustomFieldsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamDocumentRecommendation>(e =>
        {
            e.ToTable("document_recommendations", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamMasterServer>(e =>
        {
            e.ToTable("master_servers", "samsync");
            e.HasKey(x => x.Id);
            e.Property(x => x.DrivesJson).HasColumnType("jsonb");
            e.Property(x => x.ServicesJson).HasColumnType("jsonb");
            e.Property(x => x.AutomationsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamServerPerformanceLog>(e =>
        {
            e.ToTable("server_performance_logs", "samsync");
            e.HasKey(x => x.Id);
        });

        // platform.*
        modelBuilder.Entity<PlatformOutboxEvent>(e =>
        {
            e.ToTable("outbox_events", "platform");
            e.HasKey(x => x.Id);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PlatformAppEvent>(e =>
        {
            e.ToTable("app_events", "platform");
            e.HasKey(x => x.Id);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PlatformNotification>(e =>
        {
            e.ToTable("notifications", "platform");
            e.HasKey(x => x.Id);
            e.Property(x => x.DeliveryLogsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PlatformGeneratedFile>(e =>
        {
            e.ToTable("generated_files", "platform");
            e.HasKey(x => x.Id);
            e.Property(x => x.MetadataJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PlatformAutomationJobRun>(e =>
        {
            e.ToTable("automation_job_runs", "platform");
            e.HasKey(x => x.Id);
            e.Property(x => x.SummaryJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PlatformSyncWatermark>(e =>
        {
            e.ToTable("sync_watermarks", "platform");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<PlatformAutomationRule>(e =>
        {
            e.ToTable("automation_rules", "platform");
            e.HasKey(x => x.Id);
            e.Property(x => x.ConditionsJson).HasColumnType("jsonb");
            e.Property(x => x.ActionsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedApiClient>(e =>
        {
            e.ToTable("api_clients", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.PermissionsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamCalendarScheduleRule>(e =>
        {
            e.ToTable("calendar_schedule_rules", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamCalendarRuleAccountSetting>(e =>
        {
            e.ToTable("calendar_rule_account_settings", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamCalendarEvent>(e =>
        {
            e.ToTable("calendar_events", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SharedPageOverride>(e =>
        {
            e.ToTable("page_overrides", "shared");
            e.HasKey(x => new { x.AppKey, x.RoutePath });
        });

        modelBuilder.Entity<SharedCustomPage>(e =>
        {
            e.ToTable("custom_pages", "shared");
            e.HasKey(x => new { x.AppKey, x.Slug });
        });

        modelBuilder.Entity<SharedImpersonationHandoff>(e =>
        {
            e.ToTable("impersonation_handoffs", "shared");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SharedPasswordLink>(e =>
        {
            e.ToTable("password_links", "shared");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TokenHash).IsUnique();
        });

        modelBuilder.Entity<SharedContactSuppression>(e =>
        {
            e.ToTable("contact_suppressions", "shared");
            e.HasKey(x => x.Email);
        });

        modelBuilder.Entity<PlatformConnectionSecret>(e =>
        {
            e.ToTable("connection_secrets", "platform");
            e.HasKey(x => x.ConnectionId);
            e.Property(x => x.Ciphertext).HasColumnType("bytea");
            e.Property(x => x.Nonce).HasColumnType("bytea");
            e.Property(x => x.AuthTag).HasColumnType("bytea");
        });

        modelBuilder.Entity<PlatformConnectorTestLog>(e =>
        {
            e.ToTable("connector_test_logs", "platform");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<ServiceNowCodeMapping>(e =>
        {
            e.ToTable("servicenow_code_mappings", "platform");
            e.HasKey(x => new { x.Field, x.Label });
        });

        modelBuilder.Entity<ServiceNowAutoRaise>(e =>
        {
            e.ToTable("servicenow_auto_raise", "platform");
            e.HasKey(x => x.ConnectionId);
            e.Property(x => x.ConnectionId).ValueGeneratedNever();
        });

        modelBuilder.Entity<PlatformBulkImportBatch>(e =>
        {
            e.ToTable("bulk_import_batches", "platform");
            e.HasKey(x => x.Id);
            e.Property(x => x.ChangesJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PlatformDatasetPollRun>(e =>
        {
            e.ToTable("dataset_poll_runs", "platform");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<PlatformDatasetPollRunItem>(e =>
        {
            e.ToTable("dataset_poll_run_items", "platform");
            e.HasKey(x => new { x.RunId, x.Position });
            // db/078's foreign key: mapped so EF inserts the run before its items in one SaveChanges
            e.HasOne<PlatformDatasetPollRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlatformOutboundSyncJob>(e =>
        {
            e.ToTable("outbound_sync_jobs", "platform");
            e.HasKey(x => x.Id);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            e.Property(x => x.ResponseJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<DocumentAsset>(e =>
        {
            e.ToTable("document_assets", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.Sha256).HasColumnName("sha256");
            e.Property(x => x.ContentBytes).HasColumnType("bytea");
        });

        modelBuilder.Entity<DocumentTheme>(e =>
        {
            e.ToTable("document_themes", "shared");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<DocumentSectionBlock>(e =>
        {
            e.ToTable("document_section_blocks", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.VisibilityRuleJson).HasColumnType("jsonb");
            e.Property(x => x.BlocksJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<DocumentTemplate>(e =>
        {
            e.ToTable("document_templates", "shared");
            e.HasKey(x => x.Id);
            e.Property(x => x.SchemaJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<DocumentSnapshot>(e =>
        {
            e.ToTable("document_snapshots", "shared");
            e.HasKey(x => x.Id);
            // Declared so EF inserts the generated file before rows that point at it (FK in db/002, db/013).
            e.HasOne<PlatformGeneratedFile>().WithMany().HasForeignKey(x => x.GeneratedFileId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.DataSnapshotJson).HasColumnType("jsonb");
            e.Property(x => x.RenderedHtmlSha256).HasColumnName("rendered_html_sha256");
            e.Ignore(x => x.VersionLabel);
        });
    }
}

public static class SharedDataServiceCollectionExtensions
{
    public static IServiceCollection AddSharedPostgres(this IServiceCollection services, string connectionString)
    {
        services.AddDbContextPool<PlatformDbContext>(options =>
            options.UseSharedPostgres(connectionString));
        return services;
    }

    /// <summary>Every PlatformDbContext connects this way, so a dropped or busy database is retried (issue #29).
    /// A transaction you open yourself must run inside <c>Database.CreateExecutionStrategy().ExecuteAsync</c>.</summary>
    public static DbContextOptionsBuilder<PlatformDbContext> UseSharedPostgres(this DbContextOptionsBuilder<PlatformDbContext> options, string connectionString)
    {
        UseSharedPostgres((DbContextOptionsBuilder)options, connectionString);
        return options;
    }

    public static DbContextOptionsBuilder UseSharedPostgres(this DbContextOptionsBuilder options, string connectionString)
        => options.UseNpgsql(Capped(connectionString), npgsql => npgsql.EnableRetryOnFailure(3, TimeSpan.FromSeconds(5), null))
                  .UseSnakeCaseNamingConvention();

    /// <summary>The dev server allows 50 connections in all, shared by every app and both databases. Npgsql's default of 100 per pool let
    /// two page loads take 31 and lock ORBIT out, so each pool is capped and idle connections close after a minute. A size set in the string wins.</summary>
    public static string Capped(string connectionString)
    {
        var b = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        if (!connectionString.Contains("Pool Size", StringComparison.OrdinalIgnoreCase) && !connectionString.Contains("MaxPoolSize", StringComparison.OrdinalIgnoreCase))
        {
            b.MaxPoolSize = 8;
            b.ConnectionIdleLifetime = 60;
        }
        return b.ConnectionString;
    }
}
