using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

// Issue #140: one switch, kept in the LIVE database (shared.app_settings), picks which database every customer-data
// read and write uses: the live one, or a separate demo database that only ever holds made-up data.
// Sign-in, users and credentials always stay on the live database. Background jobs (connectors, Flexera, automation,
// notifications) only know the live connection, so real data can never reach the demo database. The one exception writes only
// made-up data: the automation engine's demo feed (SamSync.Automation/DemoFeed.cs, issue #561), which refuses any database but demo.
// KEEP IN STEP: orbit/src/Orbit.Web/DataMode.cs reads the same row.
public static class DataModes
{
    public const string Live = "live";
    public const string Demo = "demo";
    public const string SettingKey = "data_mode";
    /// <summary>The DI key of a SamSyncDbContext (and the same instance as PlatformDbContext) that always points at the live database.</summary>
    public const string LiveDbKey = "live";

    public static bool IsKnown(string? mode) => mode is Live or Demo;
}

/// <summary>Thrown when the data mode can't be read or the demo database isn't set up. Fail closed: never fall back to live.</summary>
public sealed class DataModeUnavailableException(string message) : Exception(message);

/// <summary>Reads the data mode from the live database, cached for a few seconds so a switch reaches every replica quickly.</summary>
public sealed class DataModeReader(Func<CancellationToken, Task<string?>> read, TimeSpan? cacheFor = null)
{
    private readonly TimeSpan _cacheFor = cacheFor ?? TimeSpan.FromSeconds(5);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _mode;
    private DateTimeOffset _readAt;

    public static DataModeReader ForPostgres(string liveConnection) => new(async ct =>
    {
        await using var conn = new NpgsqlConnection(liveConnection);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT value FROM shared.app_settings WHERE key = @k", conn);
        cmd.Parameters.AddWithValue("k", DataModes.SettingKey);
        return await cmd.ExecuteScalarAsync(ct) as string;
    });

    public async Task<string> GetAsync(CancellationToken ct = default)
    {
        if (_mode is not null && DateTimeOffset.UtcNow - _readAt < _cacheFor) return _mode;
        await _gate.WaitAsync(ct);
        try
        {
            if (_mode is not null && DateTimeOffset.UtcNow - _readAt < _cacheFor) return _mode;
            _mode = null;
            string? value;
            try
            {
                value = await read(ct);
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException or System.Net.Sockets.SocketException)
            {
                throw new DataModeUnavailableException("The data mode could not be read from the live database.");
            }
            if (!DataModes.IsKnown(value))
                throw new DataModeUnavailableException("shared.app_settings has no valid data_mode row (run db/032).");
            _mode = value;
            _readAt = DateTimeOffset.UtcNow;
            return value!;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>The mode this request uses. Set once by the request's middleware; anything that asks before then fails closed.</summary>
public sealed class ActiveDataMode
{
    private string? _mode;

    public bool IsResolved => _mode is not null;
    public bool IsDemo => Current == DataModes.Demo;

    public string Current => _mode ?? throw new DataModeUnavailableException("This request's data mode was not resolved.");

    public void Set(string mode)
    {
        if (!DataModes.IsKnown(mode)) throw new DataModeUnavailableException($"Unknown data mode '{mode}'.");
        _mode = mode;
    }
}

/// <summary>Copies the staff directory (never credentials) from live to demo, so demo rows can name and reference real staff.</summary>
public static class DemoUserMirror
{
    // db/003's made-up staff. Live holds them too, archived, so a copy would archive them in demo (issue #786).
    public const string SeedStaffIdPrefix = "11111111-1111-1111-1111-1111111111";

    public static async Task<int> SyncAsync(SharedDbContext live, SharedDbContext demo, CancellationToken ct = default)
    {
        var liveUsers = await live.Users.AsNoTracking().ToListAsync(ct);
        var demoUsers = await demo.Users.ToDictionaryAsync(u => u.Id, ct);
        var changed = 0;
        foreach (var u in liveUsers)
        {
            var found = demoUsers.TryGetValue(u.Id, out var d);
            if (found && u.Id.ToString().StartsWith(SeedStaffIdPrefix, StringComparison.Ordinal)) continue;
            if (!found)
            {
                // A live user may share an email with a made-up demo user; the live one wins.
                var clash = await demo.Users.FirstOrDefaultAsync(x => x.Email == u.Email, ct);
                if (clash is not null)
                {
                    clash.Email = $"{clash.Id:N}@demo.invalid";
                    await demo.SaveChangesAsync(ct);   // before the insert, or the unique email index rejects it
                }
                demo.Users.Add(d = new SharedUser { Id = u.Id });
            }
            else if (d!.FullName == u.FullName && d.Email == u.Email && d.AppRole == u.AppRole && d.TeamName == u.TeamName && d.SubRole == u.SubRole
                     && d.IsActive == u.IsActive && d.ArchivedAt == u.ArchivedAt)
            {
                continue;
            }
            d!.FullName = u.FullName;
            d.Email = u.Email;
            d.AppRole = u.AppRole;
            d.TeamName = u.TeamName;
            d.SubRole = u.SubRole;
            d.Specialties = u.Specialties;
            d.IsActive = u.IsActive;
            d.ArchivedAt = u.ArchivedAt;
            d.UpdatedAt = DateTimeOffset.UtcNow;
            changed++;
        }
        if (changed > 0) await demo.SaveChangesAsync(ct);
        return changed;
    }
}

public static class DataModeServiceCollectionExtensions
{
    /// <summary>
    /// SamSyncDbContext follows the request's data mode; the keyed "live" one always uses the live database.
    /// Without a demo connection, demo mode fails closed (503) instead of showing live data.
    /// </summary>
    public static IServiceCollection AddSharedPostgresWithDemoMode(this IServiceCollection services, string liveConnection, string? demoConnection,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureLive = null)
    {
        services.AddSingleton(DataModeReader.ForPostgres(liveConnection));
        services.AddScoped<ActiveDataMode>();
        services.AddDbContext<SamSyncDbContext>((sp, options) =>
        {
            var demo = sp.GetRequiredService<ActiveDataMode>().IsDemo;
            if (demo && string.IsNullOrWhiteSpace(demoConnection))
                throw new DataModeUnavailableException("Demo mode is on but ConnectionStrings__Demo is not set.");
            options.UseSharedPostgres((demo ? demoConnection : liveConnection)!);
        });
        services.ForwardPlatformDbContext();
        services.AddKeyedScoped<PlatformDbContext>(DataModes.LiveDbKey, (sp, key) => sp.GetRequiredKeyedService<SamSyncDbContext>(key));
        services.AddKeyedScoped(DataModes.LiveDbKey, (sp, _) =>
        {
            var builder = new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(liveConnection);
            configureLive?.Invoke(sp, builder);
            return new SamSyncDbContext(builder.Options);
        });
        return services;
    }

    /// <summary>The live-database context: the keyed one when demo mode is wired up, otherwise the only one there is.</summary>
    public static PlatformDbContext? GetLivePlatformDb(this IServiceProvider services)
        => services.GetKeyedService<PlatformDbContext>(DataModes.LiveDbKey) ?? services.GetService<PlatformDbContext>();

    /// <summary><see cref="GetLivePlatformDb"/> for Sync's apps, which also need samsync.*.</summary>
    public static SamSyncDbContext? GetLiveSamSyncDb(this IServiceProvider services)
        => services.GetKeyedService<SamSyncDbContext>(DataModes.LiveDbKey) ?? services.GetService<SamSyncDbContext>();

    /// <summary>
    /// Issue #319: reference data (catalog, lookups, Document Studio, release notes, page overrides, calendar rules) has one
    /// copy, in live, so in demo mode it is read from and saved to live. Customer data stays on <paramref name="db"/>.
    /// Returns <paramref name="db"/> itself outside demo mode, so live mode behaves exactly as before.
    /// </summary>
    public static TContext ReferenceDb<TContext>(this TContext db, TContext? live, ActiveDataMode? mode) where TContext : SharedDbContext
        => live is not null && mode is { IsResolved: true, IsDemo: true } ? live : db;

    /// <summary>The request's context for reference data: see <see cref="ReferenceDb"/>.</summary>
    public static SamSyncDbContext? GetReferenceSamSyncDb(this IServiceProvider services)
        => services.GetService<SamSyncDbContext>()?.ReferenceDb(
            services.GetKeyedService<SamSyncDbContext>(DataModes.LiveDbKey), services.GetService<ActiveDataMode>());

    /// <summary>
    /// After a live write that a demo row is about to point at (a new product, lookup or calendar rule), copies reference
    /// data to demo now rather than at the next 5-minute mirror, or the demo row's foreign key fails. Does nothing outside demo mode.
    /// </summary>
    public static async Task MirrorReferenceIfDemoAsync(this SamSyncDbContext db, SamSyncDbContext reference, CancellationToken ct = default)
    {
        if (ReferenceEquals(db, reference)) return;
        // A second demo context: the mirror clears its context's change tracker, which would drop db's pending changes.
        await using var demo = new SamSyncDbContext((DbContextOptions<SamSyncDbContext>)db.GetService<IDbContextOptions>());
        await DemoReferenceMirror.SyncAsync(reference, demo, ct);
    }
}

/// <summary>Issue #141: AI case summary settings, shared by the summary worker, SAMSync's API and the admin console.</summary>
public static class AiSummaries
{
    public const string ModeKey = "ai_summaries_mode";
    public const string DailyLimitKey = "ai_summaries_daily_limit";
    public const string AuditAction = "CaseSummaryGenerated";
    public static readonly string[] Modes = ["off", "manual", "automatic"];
}

/// <summary>Issue #682: the meaning-based problem matching switch (app_settings). Off unless an Admin turns it on.</summary>
public static class AiMatching
{
    public const string SwitchKey = "ai_matching_enabled";
    public const string AuditAction = "AiMatchingRun";

    public static async Task<bool> IsOnAsync(SamSyncDbContext db, CancellationToken ct = default)
        => await db.AppSettings.AsNoTracking().AnyAsync(s => s.Key == SwitchKey && s.Value == "true", ct);
}
