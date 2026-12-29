using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>Issue #579: shared.* only. <see cref="PlatformDbContext"/> adds platform.* and <see cref="SamSyncDbContext"/> adds samsync.*.
/// Each inherits the one before, so whichever an app registers is one change tracker and one SaveChanges: a row and its outbox event
/// still commit together, and queries still join across schemas. orbit.* is in <see cref="OrbitDbContext"/> (issue #33).</summary>
public class SharedDbContext : DbContext
{
    public SharedDbContext(DbContextOptions<SharedDbContext> options) : base(options) { }
    protected SharedDbContext(DbContextOptions options) : base(options) { }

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
    public DbSet<SharedLicencePosition> LicencePositions => Set<SharedLicencePosition>();
    public DbSet<SharedLicenceDrift> LicenceDrift => Set<SharedLicenceDrift>();
    public DbSet<SharedRiskFactorKnown> RiskFactorsKnown => Set<SharedRiskFactorKnown>();
    public DbSet<SharedUsageAnomaly> UsageAnomalies => Set<SharedUsageAnomaly>();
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
    public DbSet<SharedApiClient> ApiClients => Set<SharedApiClient>();
    public DbSet<SharedPageOverride> SharedPageOverrides => Set<SharedPageOverride>();
    public DbSet<SharedCustomPage> SharedCustomPages => Set<SharedCustomPage>();
    public DbSet<SharedImpersonationHandoff> ImpersonationHandoffs => Set<SharedImpersonationHandoff>();
    public DbSet<SharedPasswordLink> PasswordLinks => Set<SharedPasswordLink>();
    public DbSet<SharedContactSuppression> ContactSuppressions => Set<SharedContactSuppression>();
    public DbSet<SharedContactSurveyResponse> ContactSurveyResponses => Set<SharedContactSurveyResponse>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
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
            e.Property(x => x.MutedNotificationTypes).HasColumnType("jsonb");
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

        modelBuilder.Entity<SharedLicencePosition>(e =>
        {
            e.ToTable("licence_positions", "shared");
            e.HasKey(x => new { x.AccountId, x.Source, x.Publisher, x.SnapshotDate });
        });

        modelBuilder.Entity<SharedLicenceDrift>(e =>
        {
            // A view (db/128), so EnsureCreated in tests never makes a table of it
            e.ToTable("licence_position_drift", "shared", t => t.ExcludeFromMigrations());
            e.HasNoKey();
        });

        modelBuilder.Entity<SharedRiskFactorKnown>(e =>
        {
            e.ToTable("risk_factors_known", "shared");
            e.HasKey(x => new { x.AccountId, x.Factor });
        });

        modelBuilder.Entity<SharedUsageAnomaly>(e =>
        {
            e.ToTable("usage_anomalies", "shared");
            e.HasKey(x => x.Id);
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

        modelBuilder.Entity<SharedApiClient>(e =>
        {
            e.ToTable("api_clients", "shared");
            e.HasKey(x => x.Id);
            // uuid in the database; a string here because the in-memory server ids aren't GUIDs. Unique, so EF deletes the old one first
            e.Property(x => x.ServerId).HasColumnType("uuid").HasConversion(v => Guid.Parse(v!), v => v.ToString());
            e.HasIndex(x => x.ServerId).IsUnique();
            e.Property(x => x.PermissionsJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedPageOverride>(e =>
        {
            e.ToTable("page_overrides", "shared");
            e.HasKey(x => new { x.AppKey, x.RoutePath });
            e.Property(x => x.LayoutJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<SharedCustomPage>(e =>
        {
            e.ToTable("custom_pages", "shared");
            e.HasKey(x => new { x.AppKey, x.Slug });
            e.Property(x => x.LayoutJson).HasColumnType("jsonb");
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

        modelBuilder.Entity<SharedContactSurveyResponse>(e =>
        {
            e.ToTable("contact_survey_responses", "shared");
            e.HasKey(x => x.Id);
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
            e.Property(x => x.DataSnapshotJson).HasColumnType("jsonb");
            e.Property(x => x.RenderedHtmlSha256).HasColumnName("rendered_html_sha256");
            e.Ignore(x => x.VersionLabel);
        });
    }
}
