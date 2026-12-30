using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>shared.*, platform.* and samsync.*, Sync's own tables.</summary>
public sealed class SamSyncDbContext(DbContextOptions<SamSyncDbContext> options) : PlatformDbContext(options)
{
    public DbSet<SamAccountActivity> AccountActivities => Set<SamAccountActivity>();
    public DbSet<SamActivityContact> ActivityContacts => Set<SamActivityContact>();
    public DbSet<SamProblem> Problems => Set<SamProblem>();
    public DbSet<SamProblemCase> ProblemCases => Set<SamProblemCase>();
    public DbSet<SamProblemSuggestion> ProblemSuggestions => Set<SamProblemSuggestion>();
    public DbSet<SamCaseVector> CaseVectors => Set<SamCaseVector>();
    public DbSet<SamAccountPlan> AccountPlans => Set<SamAccountPlan>();
    public DbSet<SamAccountPlanItem> AccountPlanItems => Set<SamAccountPlanItem>();
    public DbSet<SamAccountPlaybook> AccountPlaybooks => Set<SamAccountPlaybook>();
    public DbSet<SamAccountSaving> AccountSavings => Set<SamAccountSaving>();
    public DbSet<SamContractHours> ContractHours => Set<SamContractHours>();
    public DbSet<SamTimeEntry> TimeEntries => Set<SamTimeEntry>();
    public DbSet<SamVendorAudit> VendorAudits => Set<SamVendorAudit>();
    public DbSet<SamVendorAuditMilestone> VendorAuditMilestones => Set<SamVendorAuditMilestone>();
    public DbSet<SamLookupItem> LookupCatalog => Set<SamLookupItem>();
    public DbSet<SamAccountProfile> AccountProfiles => Set<SamAccountProfile>();
    public DbSet<SamAccountPlatform> AccountPlatforms => Set<SamAccountPlatform>();
    public DbSet<SamHotCustomerPeriod> HotCustomerPeriods => Set<SamHotCustomerPeriod>();
    public DbSet<SamConsultancyProject> ConsultancyProjects => Set<SamConsultancyProject>();
    public DbSet<SamSowLine> SowLines => Set<SamSowLine>();
    public DbSet<SamConsultancyTask> ConsultancyTasks => Set<SamConsultancyTask>();
    public DbSet<SamDocumentEntity> Documents => Set<SamDocumentEntity>();
    public DbSet<SamDocumentRecommendation> DocumentRecommendations => Set<SamDocumentRecommendation>();
    public DbSet<SamMasterServer> MasterServers => Set<SamMasterServer>();

    public DbSet<SamMonitorRelease> MonitorReleases => Set<SamMonitorRelease>();
    public DbSet<SamMonitorServer> MonitorServers => Set<SamMonitorServer>();
    public DbSet<SamMonitorUpdatesOff> MonitorUpdatesOff => Set<SamMonitorUpdatesOff>();
    public DbSet<SamServerAccount> ServerAccounts => Set<SamServerAccount>();
    public DbSet<SamServerPerformanceLog> ServerPerformanceLogs => Set<SamServerPerformanceLog>();
    public DbSet<SamCalendarScheduleRule> CalendarScheduleRules => Set<SamCalendarScheduleRule>();
    public DbSet<SamService> Services => Set<SamService>();
    public DbSet<SamCalendarRuleAccountSetting> CalendarRuleAccountSettings => Set<SamCalendarRuleAccountSetting>();
    public DbSet<SamCalendarEvent> CalendarEvents => Set<SamCalendarEvent>();
    public DbSet<SamEmailTemplate> EmailTemplates => Set<SamEmailTemplate>();
    public DbSet<SamCustomReport> CustomReports => Set<SamCustomReport>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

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

        modelBuilder.Entity<SamAccountSaving>(e =>
        {
            e.ToTable("account_savings", "samsync");
            e.HasKey(x => x.Id);
            e.Property(x => x.PotentialValue).HasPrecision(12, 2);
            e.Property(x => x.RealisedValue).HasPrecision(12, 2);
        });

        modelBuilder.Entity<SamVendorAudit>(e =>
        {
            e.ToTable("vendor_audits", "samsync");
            e.HasKey(x => x.Id);
            e.Property(x => x.ExposureValue).HasPrecision(12, 2);
            e.Property(x => x.SettledValue).HasPrecision(12, 2);
        });

        modelBuilder.Entity<SamVendorAuditMilestone>(e =>
        {
            e.ToTable("vendor_audit_milestones", "samsync");
            e.HasKey(x => x.Id);
            // So a new audit is saved before its key dates (db/137's foreign key)
            e.HasOne<SamVendorAudit>().WithMany().HasForeignKey(x => x.AuditId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SamAccountPlaybook>(e =>
        {
            e.ToTable("account_playbooks", "samsync");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.AccountId, x.PlaybookId }).IsUnique().HasFilter("closed_at IS NULL").HasDatabaseName("ux_account_playbooks_open");
        });

        modelBuilder.Entity<SamContractHours>(e =>
        {
            e.ToTable("contract_hours", "samsync");
            e.HasKey(x => x.AccountId);
        });

        modelBuilder.Entity<SamTimeEntry>(e =>
        {
            e.ToTable("time_entries", "samsync");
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

        modelBuilder.Entity<SamCaseVector>(e =>
        {
            e.ToTable("case_vectors", "samsync");
            e.HasKey(x => x.CaseId);
        });

        modelBuilder.Entity<SamProblemSuggestion>(e =>
        {
            e.ToTable("problem_suggestions", "samsync");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Signature).IsUnique();
            e.Property(x => x.CaseIdsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamLookupItem>(e =>
        {
            e.ToTable("lookup_catalog", "samsync");
            e.HasKey(x => x.Id);
            e.Property(x => x.MetadataJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamAccountPlatform>(e =>
        {
            e.ToTable("account_platforms", "samsync");
            e.HasKey(x => x.Id);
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

        modelBuilder.Entity<SamSowLine>(e =>
        {
            e.ToTable("sow_lines", "samsync");
            e.HasKey(x => x.Id);
            // Declared so a line is saved before the one that takes it back (db/141's foreign key)
            e.HasOne<SamSowLine>().WithMany().HasForeignKey(x => x.TakesBackId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SamConsultancyTask>(e =>
        {
            e.ToTable("consultancy_tasks", "samsync");
            e.HasKey(x => x.Id);
            // Declared so EF inserts a playbook run before its tasks (FK in db/131)
            e.HasOne<SamAccountPlaybook>().WithMany().HasForeignKey(x => x.PlaybookRunId).OnDelete(DeleteBehavior.SetNull);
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
            e.Property(x => x.FoldersJson).HasColumnType("jsonb");
            e.Property(x => x.DatabaseJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamMonitorRelease>(e =>
        {
            e.ToTable("monitor_releases", "samsync");
            e.HasKey(x => x.Version);
        });

        modelBuilder.Entity<SamMonitorServer>(e =>
        {
            e.ToTable("monitor_servers", "samsync");
            e.HasKey(x => x.ServerId);
            e.Property(x => x.ServerId).ValueGeneratedNever();
            e.Property(x => x.SettingsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SamMonitorUpdatesOff>(e =>
        {
            e.ToTable("monitor_updates_off", "samsync");
            e.HasKey(x => x.AccountId);
            e.Property(x => x.AccountId).ValueGeneratedNever();
        });

        modelBuilder.Entity<SamServerAccount>(e =>
        {
            e.ToTable("server_accounts", "samsync");
            e.HasKey(x => new { x.ServerId, x.AccountId });
        });

        modelBuilder.Entity<SamServerPerformanceLog>(e =>
        {
            e.ToTable("server_performance_logs", "samsync");
            e.HasKey(x => x.Id);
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

        modelBuilder.Entity<SamService>(e =>
        {
            e.ToTable("services", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamCalendarEvent>(e =>
        {
            e.ToTable("calendar_events", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamEmailTemplate>(e =>
        {
            e.ToTable("email_templates", "samsync");
            e.HasKey(x => x.Id);
        });

        modelBuilder.Entity<SamCustomReport>(e =>
        {
            e.ToTable("custom_reports", "samsync");
            e.HasKey(x => x.Id);
            e.Property(x => x.PagesJson).HasColumnType("jsonb");
        });
    }
}
