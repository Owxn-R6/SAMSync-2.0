using Microsoft.EntityFrameworkCore;

namespace Orbit.Api.Data;

/// <summary>
/// ORBIT's own EF Core context for the 5 orbit.* tables that PlatformDbContext doesn't map yet.
/// shared.*, platform.* and the other 4 orbit.* tables stay on PlatformDbContext (AddSharedPostgres).
/// The tables already exist (db/002_init_40_tables.sql); ORBIT never runs EF migrations against them.
/// </summary>
public sealed class OrbitDbContext(DbContextOptions<OrbitDbContext> options) : DbContext(options)
{
    public DbSet<OrbitConfiguration> Configurations => Set<OrbitConfiguration>();
    public DbSet<OrbitEngagementSnapshot> EngagementSnapshots => Set<OrbitEngagementSnapshot>();
    public DbSet<OrbitEngagementPlan> EngagementPlans => Set<OrbitEngagementPlan>();
    public DbSet<OrbitCampaign> Campaigns => Set<OrbitCampaign>();
    public DbSet<OrbitCampaignAccount> CampaignAccounts => Set<OrbitCampaignAccount>();
    public DbSet<OrbitReadSnapshot> ReadSnapshots => Set<OrbitReadSnapshot>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrbitConfiguration>(e =>
        {
            e.ToTable("configurations", "orbit");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ConfigKey, x.EnvironmentStage }).IsUnique();
            e.Property(x => x.ValueJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<OrbitEngagementSnapshot>(e =>
        {
            e.ToTable("engagement_snapshots", "orbit");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.AccountId, x.SnapshotDate }).IsUnique();
            e.Property(x => x.EngagementScore).HasColumnType("numeric(5,2)");
            e.Property(x => x.SetupDepthScore).HasColumnType("numeric(5,2)");
            e.Property(x => x.DataJson).HasColumnType("jsonb");
            e.Property(x => x.CommercialJson).HasColumnType("jsonb");
            e.Property(x => x.HistoryJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<OrbitEngagementPlan>(e =>
        {
            e.ToTable("engagement_plans", "orbit");
            e.HasKey(x => x.Id);
            e.Property(x => x.PlanItemsJson).HasColumnType("jsonb");
            e.Property(x => x.OutcomesJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<OrbitCampaign>(e =>
        {
            e.ToTable("campaigns", "orbit");
            e.HasKey(x => x.Id);
            e.Property(x => x.TargetCriteriaJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<OrbitCampaignAccount>(e =>
        {
            e.ToTable("campaign_accounts", "orbit");
            e.HasKey(x => new { x.CampaignId, x.AccountId });
        });

        modelBuilder.Entity<OrbitReadSnapshot>(e =>
        {
            e.ToTable("read_snapshots", "orbit");
            e.HasKey(x => new { x.Route, x.QueryKey });
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });
    }
}
