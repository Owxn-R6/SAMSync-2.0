using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

// Issue #33: platform.*, events, outbox, automation runs, connector plumbing and generated files.
public sealed partial class PlatformDbContext
{
    public DbSet<PlatformOutboxEvent> OutboxEvents => Set<PlatformOutboxEvent>();
    public DbSet<PlatformAppEvent> AppEvents => Set<PlatformAppEvent>();
    public DbSet<PlatformNotification> Notifications => Set<PlatformNotification>();
    public DbSet<PlatformGeneratedFile> GeneratedFiles => Set<PlatformGeneratedFile>();
    public DbSet<PlatformAutomationJobRun> AutomationJobRuns => Set<PlatformAutomationJobRun>();
    public DbSet<PlatformSyncWatermark> SyncWatermarks => Set<PlatformSyncWatermark>();
    public DbSet<PlatformAutomationRule> AutomationRules => Set<PlatformAutomationRule>();
    public DbSet<PlatformConnectionSecret> ConnectionSecrets => Set<PlatformConnectionSecret>();
    public DbSet<PlatformConnectorTestLog> ConnectorTestLogs => Set<PlatformConnectorTestLog>();
    public DbSet<PlatformOutboundSyncJob> OutboundSyncJobs => Set<PlatformOutboundSyncJob>();
    public DbSet<ServiceNowCodeMapping> ServiceNowCodeMappings => Set<ServiceNowCodeMapping>();
    public DbSet<ServiceNowAutoRaise> ServiceNowAutoRaise => Set<ServiceNowAutoRaise>();
    public DbSet<PlatformBulkImportBatch> BulkImportBatches => Set<PlatformBulkImportBatch>();
    public DbSet<PlatformDatasetPollRun> DatasetPollRuns => Set<PlatformDatasetPollRun>();
    public DbSet<PlatformDatasetPollRunItem> DatasetPollRunItems => Set<PlatformDatasetPollRunItem>();

    private static void ConfigurePlatform(ModelBuilder modelBuilder)
    {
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
    }
}
