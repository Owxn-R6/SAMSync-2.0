using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>shared.* plus platform.*: events, outbox, automation runs, connector plumbing and generated files.</summary>
public class PlatformDbContext : SharedDbContext
{
    public PlatformDbContext(DbContextOptions<PlatformDbContext> options) : base(options) { }
    protected PlatformDbContext(DbContextOptions options) : base(options) { }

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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // shared.document_snapshots points at a platform table. Declared so EF inserts the generated file before rows that point at it (FK in db/002, db/013).
        modelBuilder.Entity<DocumentSnapshot>().HasOne<PlatformGeneratedFile>().WithMany().HasForeignKey(x => x.GeneratedFileId).OnDelete(DeleteBehavior.SetNull);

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

public static class SharedDataServiceCollectionExtensions
{
    /// <summary>For an app that needs shared.* and platform.* but not Sync's own tables.</summary>
    public static IServiceCollection AddPlatformPostgres(this IServiceCollection services, string connectionString)
    {
        services.AddDbContextPool<PlatformDbContext>(options =>
            options.UseSharedPostgres(connectionString));
        return services;
    }

    /// <summary>For an app that needs samsync.* too.</summary>
    public static IServiceCollection AddSamSyncPostgres(this IServiceCollection services, string connectionString)
    {
        services.AddDbContextPool<SamSyncDbContext>(options =>
            options.UseSharedPostgres(connectionString));
        return services.ForwardPlatformDbContext();
    }

    /// <summary>Shared libraries ask for <see cref="PlatformDbContext"/>. They must get the scope's own SamSyncDbContext, not a second
    /// context, or their outbox row would be saved apart from the caller's change.</summary>
    /// <remarks>Null when no SamSyncDbContext is registered (an app running without a database).</remarks>
    public static IServiceCollection ForwardPlatformDbContext(this IServiceCollection services)
    {
        services.TryAddScoped<PlatformDbContext>(sp => sp.GetService<SamSyncDbContext>()!);
        return services;
    }

    /// <summary>Every context connects this way, so a dropped or busy database is retried (issue #29).
    /// A transaction you open yourself must run inside <c>Database.CreateExecutionStrategy().ExecuteAsync</c>.</summary>
    public static DbContextOptionsBuilder<TContext> UseSharedPostgres<TContext>(this DbContextOptionsBuilder<TContext> options, string connectionString)
        where TContext : DbContext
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
