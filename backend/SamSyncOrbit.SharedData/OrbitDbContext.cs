using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #33: the orbit.* tables SAMSync's code touches, kept out of <see cref="PlatformDbContext"/> so code that
/// reads or writes ORBIT's schema says so. ORBIT itself (orbit/) uses plain Npgsql, not this.
/// Open one with <see cref="On"/>: it has no connection of its own.
/// </summary>
public sealed class OrbitDbContext(DbContextOptions<OrbitDbContext> options) : DbContext(options)
{
    public DbSet<OrbitAccountSetting> AccountSettings => Set<OrbitAccountSetting>();
    public DbSet<OrbitPlatformCheck> PlatformChecks => Set<OrbitPlatformCheck>();
    public DbSet<OrbitSignal> Signals => Set<OrbitSignal>();
    public DbSet<OrbitAccountMetricDaily> AccountMetricsDaily => Set<OrbitAccountMetricDaily>();

    /// <summary>
    /// An ORBIT context on <paramref name="db"/>'s connection and transaction. It therefore follows the request's
    /// data mode (live or demo) and can save in the same transaction (<see cref="SaveChangesTogetherAsync"/>).
    /// Disposing it leaves <paramref name="db"/>'s connection open.
    /// </summary>
    public static OrbitDbContext On(PlatformDbContext db)
    {
        // The same options (provider, retries, naming, interceptors, in-memory store), but db's connection object:
        // a transaction can only span two contexts that share one.
        var relational = db.Database.IsRelational();
        var extensions = db.GetService<IDbContextOptions>().Extensions.ToDictionary(e => e.GetType(), e =>
            relational && e is RelationalOptionsExtension r ? r.WithConnectionString(null).WithConnection(db.Database.GetDbConnection()) : e);
        var orbit = new OrbitDbContext(new DbContextOptions<OrbitDbContext>(extensions));
        if (db.Database.CurrentTransaction is { } tx) orbit.Database.UseTransaction(tx.GetDbTransaction());
        return orbit;
    }

    /// <summary>
    /// Saves both in one transaction, all or nothing, as one SaveChanges did when these tables were in PlatformDbContext.
    /// Joins <paramref name="db"/>'s transaction when it has one.
    /// </summary>
    public static async Task SaveChangesTogetherAsync(PlatformDbContext db, OrbitDbContext orbit, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational())
        {
            // The in-memory provider has no transactions
            await db.SaveChangesAsync(ct);
            await orbit.SaveChangesAsync(ct);
            return;
        }
        if (db.Database.CurrentTransaction is { } open)
        {
            await orbit.Database.UseTransactionAsync(open.GetDbTransaction(), ct);
            await db.SaveChangesAsync(ct);
            await orbit.SaveChangesAsync(ct);
            return;
        }
        // Changes are accepted only after the commit, so a retry after a dropped connection saves them all again
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                await orbit.Database.UseTransactionAsync(tx.GetDbTransaction(), ct);
                await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
                await orbit.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
                await tx.CommitAsync(ct);
            }
            finally
            {
                await orbit.Database.UseTransactionAsync(null, ct);
            }
        });
        db.ChangeTracker.AcceptAllChanges();
        orbit.ChangeTracker.AcceptAllChanges();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrbitAccountSetting>(e =>
        {
            e.ToTable("account_settings", "orbit");
            e.HasKey(x => x.AccountId);
        });

        modelBuilder.Entity<OrbitPlatformCheck>(e =>
        {
            e.ToTable("platform_checks", "orbit");
            e.HasKey(x => x.Id);
            e.Property(x => x.SummaryJson).HasColumnType("jsonb");
            e.Property(x => x.ExtenderAgentsJson).HasColumnType("jsonb");
            e.Property(x => x.DetailJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<OrbitSignal>(e =>
        {
            e.ToTable("signals", "orbit");
            e.HasKey(x => x.Id);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<OrbitAccountMetricDaily>(e =>
        {
            e.ToTable("account_metrics_daily", "orbit");
            e.HasKey(x => x.Id);
            e.Property(x => x.BreakdownJson).HasColumnType("jsonb");
            e.Property(x => x.HealthJson).HasColumnType("jsonb");
        });
    }
}
