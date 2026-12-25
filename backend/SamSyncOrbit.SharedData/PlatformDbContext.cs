using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

public sealed partial class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    // Tables are listed per schema in PlatformDbContext.Shared.cs, .SamSync.cs and .Platform.cs; orbit.* is in OrbitDbContext (issue #33).
    // One context on purpose: Sync's queries join across these schemas and save them in one SaveChanges.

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
        ConfigureShared(modelBuilder);
        ConfigureSamSync(modelBuilder);
        ConfigurePlatform(modelBuilder);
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
