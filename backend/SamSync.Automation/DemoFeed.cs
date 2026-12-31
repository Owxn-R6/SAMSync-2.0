using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SnowAtlasHealth;

namespace SamSync.Automation;

/// <summary>
/// Issue #561: an emulated customer data feed for the demo database. Each demo customer gets its own made-up Snow Atlas
/// tenant (MadeUpAtlas, in this process: nothing goes on the network), read by the real Snow Atlas adapter and stored by the
/// real pipeline, so ORBIT scores it exactly like a real connection's reading. Deterministic per customer (seeded by the
/// account ID) with a small change each day, so trends and review packs move. Runs after each poll-due, once a day per customer.
/// Each poll also checks in the made-up servers, so Estate Health doesn't show them all as silent.
/// Only ever writes to the demo database: it refuses any database whose name lacks "demo" or that is the live one.
/// </summary>
public sealed class DemoFeed(
    Func<SamSyncDbContext> openDemo,
    string liveConnection,
    ConnectorUpsertPipeline pipeline,
    OutboundUrlValidator urlValidator,
    IJobLock jobLock,
    ILogger<DemoFeed> logger)
{
    public const string ConnectionName = "Demo feed (made up)";
    public static readonly TimeSpan Every = TimeSpan.FromHours(24);   // a real Snow Atlas dataset reads once a day too
    private const string LatestExtender = "26.2.0";
    /// <summary>Saved on each feed connection. Raise it when the generator changes what it makes (2: issue #566, 3: licence positions, #548,
    /// 4: issue #566 again, so the readings a failed save left marked are taken again).</summary>
    public const string Generator = "{\"demoFeed\":4}";

    public async Task<int> RunDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var turn = await jobLock.AcquireAsync("automation:demo-feed", wait: false, ct);
        if (turn is null) return 0;

        await using var db = openDemo();
        await EnsureDemoAsync(db, liveConnection, ct);
        await CheckInServersAsync(db, now, ct);

        var accounts = await db.Accounts.AsNoTracking().Where(a => a.ArchivedAt == null).Select(a => a.Id).ToListAsync(ct);
        var feeds = await db.PlatformConnections
            .Where(c => c.PlatformType == "SnowAtlas" && c.ConnectionName == ConnectionName && c.AccountId != null && c.ArchivedAt == null)
            .ToDictionaryAsync(c => c.AccountId!.Value, ct);
        var feedIds = feeds.Values.Select(c => c.Id).ToList();
        var lastRead = await db.ConnectorRecords.AsNoTracking().Where(r => feedIds.Contains(r.ConnectionId))
            .GroupBy(r => r.ConnectionId).Select(g => new { g.Key, At = g.Max(r => r.SyncedAt) }).ToDictionaryAsync(x => x.Key, x => x.At, ct);

        // A connection made by an older generator is read again straight away, so a fix reaches the demo without waiting a day
        var due = accounts.Where(id => !feeds.TryGetValue(id, out var c) || c.MetadataJson.Replace(" ", "", StringComparison.Ordinal) != Generator   // jsonb reads back with spaces
            || !lastRead.TryGetValue(c.Id, out var at) || at + Every <= now).ToList();
        if (due.Count == 0) return 0;

        foreach (var id in due.Where(id => !feeds.ContainsKey(id)))
        {
            var tenant = TenantId(id);
            var conn = new SharedPlatformConnection
            {
                Id = Guid.NewGuid(), AccountId = id, PlatformType = "SnowAtlas", ConnectionName = ConnectionName,
                BaseUrl = SnowAtlasRegions.DemoBaseUrl, TenantOrSiteKey = tenant, AuthMode = "OAuthClientCredentials",
                // Nothing polls it: the feed reads it itself, and the automation engine never polls the demo database
                IsEnabled = false, CreatedAt = now, UpdatedAt = now,
            };
            db.PlatformConnections.Add(conn);
            feeds[id] = conn;
        }
        await db.SaveChangesAsync(ct);

        var day = LondonClock.Date(now);
        var adapter = new SnowAtlasHealthAdapter(urlValidator, new SnowAtlasHealthOptions { SpacingMs = 0 }, MadeUp(due, day));
        var read = 0;
        foreach (var id in due)
        {
            var conn = feeds[id];
            var client = "demo-" + id.ToString("N");
            var ctx = new ConnectorConnectionContext(conn.Id, "SnowAtlas", SnowAtlasRegions.DemoBaseUrl, conn.AuthMode, conn.TenantOrSiteKey,
                new ConnectorCredentials(ClientId: client, ClientSecret: MadeUpAtlas.KeyFor(client)));
            var result = await adapter.PollDatasetAsync(ctx, new ConnectorPollRequest(SnowAtlasDatasets.TechnicalHealth), ct);
            if (!result.Succeeded)
            {
                logger.LogWarning("The demo feed couldn't read the made-up Snow Atlas for a demo customer: {Message}", result.Message);
                continue;
            }
            // Marked in the same save as the reading (issue #566): a failed save leaves it due, instead of marked and skipped for a day
            conn.MetadataJson = Generator;
            await pipeline.UpsertAndProjectAsync(db, conn, null, SnowAtlasDatasets.TechnicalHealth, result.Records, ct);
            read++;
        }
        logger.LogInformation("The demo feed stored {Count} made-up Snow Atlas reading(s) in the demo database.", read);
        return read;
    }

    /// <summary>The made-up servers of db/demo/demo_seed_servers.sql (KEEP IN STEP): db/003's one, then md5('demo-server-2' to '8').</summary>
#pragma warning disable CA5351 // md5 only rebuilds the seed's fixed ids. It protects nothing
    public static readonly Guid[] MadeUpServers =
    [
        Guid.Parse("92929292-9292-9292-9292-929292929101"),
        .. Enumerable.Range(2, 7).Select(n => Guid.Parse(Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes($"demo-server-{n}"))))),
    ];
#pragma warning restore CA5351

    /// <summary>
    /// No monitor runs for the made-up servers, so each poll checks them in: only those ids, their readings left as seeded (the red
    /// one stays red) and no alert raised. A CPU and memory reading every six hours, 30 days kept.
    /// </summary>
    private static async Task CheckInServersAsync(SamSyncDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var servers = await db.MasterServers.Where(s => MadeUpServers.Contains(s.Id) && s.ArchivedAt == null).ToListAsync(ct);
        if (servers.All(s => s.Id == MadeUpServers[0])) return;   // only db/003's own: the seed hasn't run, so neither have its grants

        var ids = servers.Select(s => s.Id).ToList();
        var at = now.ToUniversalTime();
        await db.MasterServers.Where(s => ids.Contains(s.Id)).ExecuteUpdateAsync(u => u.SetProperty(s => s.LastTelemetryAt, at), ct);
        await db.MonitorServers.Where(m => ids.Contains(m.ServerId)).ExecuteUpdateAsync(u => u.SetProperty(m => m.ReportedAt, at), ct);
        await db.ServerPerformanceLogs.Where(l => ids.Contains(l.ServerId) && l.CheckedInAt < at.AddDays(-30)).ExecuteDeleteAsync(ct);

        var recent = await db.ServerPerformanceLogs.Where(l => ids.Contains(l.ServerId) && l.CheckedInAt > at.AddHours(-6))
            .Select(l => l.ServerId).Distinct().ToListAsync(ct);
        db.ServerPerformanceLogs.AddRange(servers.Where(s => !recent.Contains(s.Id)).Select(s => new SamServerPerformanceLog
        {
            Id = Guid.NewGuid(), ServerId = s.Id, CheckedInAt = at,
            CpuUsagePct = s.LatestCpuUsagePct ?? 0, RamUsageGb = s.LatestRamUsageGb ?? 0,
        }));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    /// <summary>Fails closed unless the target is a demo database (the db scripts' and apply-db.ps1's rule) and not the live one.</summary>
    public static async Task EnsureDemoAsync(SamSyncDbContext db, string liveConnection, CancellationToken ct)
    {
        var name = await db.Database.SqlQueryRaw<string>("SELECT current_database() AS \"Value\"").SingleAsync(ct);
        if (!IsDemoTarget(name, db.Database.GetConnectionString() ?? "", liveConnection))
            throw new InvalidOperationException($"The demo feed only writes to the demo database, and {name} isn't it.");
    }

    /// <summary>currentDatabase: what the server says it is, not what the setting claims.</summary>
    public static bool IsDemoTarget(string currentDatabase, string targetConnection, string liveConnection)
    {
        var live = new NpgsqlConnectionStringBuilder(liveConnection);
        var target = new NpgsqlConnectionStringBuilder(targetConnection);
        var isLive = string.Equals(currentDatabase, live.Database, StringComparison.OrdinalIgnoreCase)
                     && string.Equals(target.Host, live.Host, StringComparison.OrdinalIgnoreCase) && target.Port == live.Port;
        return currentDatabase.Contains("demo", StringComparison.OrdinalIgnoreCase) && !isLive;
    }

    public static string TenantId(Guid accountId) => "demo-" + accountId.ToString("N");

    /// <summary>A made-up Snow Atlas with one tenant per demo customer.</summary>
    public static MadeUpAtlas MadeUp(IEnumerable<Guid> accounts, DateOnly day)
    {
        var all = new { latestExtender = LatestExtender, tenants = accounts.Select(a => Tenant(a, day)).ToList() };
        return new MadeUpAtlas((Dictionary<string, object>)Json.Read(JsonSerializer.Serialize(all)));
    }

    /// <summary>
    /// One demo customer's tenant in scenarios.json's shape (orbit/demo/fake-atlas). Its health band and estate come from the
    /// account ID alone; the day only nudges the numbers a little. Fictional names only.
    /// </summary>
#pragma warning disable CA5394 // these random numbers only make sample data. They protect nothing
    public static object Tenant(Guid accountId, DateOnly day)
    {
        var seed = Seed(accountId);
        var fixedPart = new Random(seed);
        var drift = new Random(seed ^ day.DayNumber);
        var band = fixedPart.Next(10) switch { < 5 => "healthy", < 8 => "at-risk", _ => "critical" };
        var devices = fixedPart.Next(250, 2500);
        var code = accountId.ToString("N")[..4].ToUpperInvariant();
        double Nudge(double value, double by) => value + (drift.NextDouble() * 2 - 1) * by;

        var (reporting, newest, old90Pct, agents) = band switch
        {
            "healthy" => (fixedPart.Next(86, 96), 0.5 + fixedPart.NextDouble() * 3, 0.01,
                new Dictionary<string, double> { ["26.1"] = 0.6, ["7.5"] = 0.35, ["7.4"] = 0.05 }),
            "at-risk" => (fixedPart.Next(62, 74), 6 + fixedPart.NextDouble() * 30, 0.04,
                new Dictionary<string, double> { ["26.1"] = 0.25, ["7.5"] = 0.3, ["7.4"] = 0.25, ["7.2"] = 0.2 }),
            _ => (fixedPart.Next(32, 48), 80 + fixedPart.NextDouble() * 60, 0.1,
                new Dictionary<string, double> { ["7.4"] = 0.4, ["7.2"] = 0.35, ["6.8"] = 0.25 }),
        };

        var extenders = new List<object>
        {
            band switch
            {
                "healthy" => Extender($"EXT-{code}-01", "Running", LatestExtender, 0.3),
                "at-risk" => Extender($"EXT-{code}-01", "Running with warning", "25.4.0", 3),
                _ => Extender($"EXT-{code}-01", "Stopped with error", "25.3.0", 200 + fixedPart.Next(100)),
            },
        };
        if (devices > 1200) extenders.Add(Extender($"EXT-{code}-02", "Running", LatestExtender, 0.6));

        var connectors = new List<object> { Connector("Microsoft 365", "Microsoft365", 0, 1, Math.Max(1, Nudge(6, 4)), null) };
        if (band != "healthy")
            connectors.Add(Connector("Azure", "Azure", 1, 2, 50 + fixedPart.Next(40), "Connection failure: 401 Unauthorized."));
        if (fixedPart.Next(2) == 0) connectors.Add(Connector("AWS", "AWS", 0, 1, Math.Max(1, Nudge(10, 5)), null));

        // The licence keeps its dates: it ends on the same day each year, so renewals roll forward like a real one
        var ends = new DateOnly(day.Year, 1, 1).AddDays(fixedPart.Next(365));
        if (ends <= day) ends = ends.AddYears(1);
        var endsIn = ends.DayNumber - day.DayNumber;

        // Issue #548: the platform licence plus two or three other publishers' licences, each with what's in use, so the licence
        // position has something to show. Use climbs through each quarter (a true-up resets it): at-risk customers drift towards
        // a shortfall and critical ones into one, so ORBIT's compliance drift note shows on some demo customers and not others
        var phase = day.DayNumber % 90 / 90.0;
        var licences = new List<Dictionary<string, object>>
        {
            Licence($"SA-DEMO-{code}", "Snow Atlas Platform", "Flexera", "app-snow-atlas", (int)(Math.Ceiling(devices * 1.2 / 50) * 50), devices, endsIn),
        };
        foreach (var (publisher, product) in OtherLicences.OrderBy(_ => fixedPart.Next()).Take(2 + fixedPart.Next(2)))
        {
            var owned = (int)(Math.Ceiling(devices * (0.5 + fixedPart.NextDouble()) / 10) * 10);
            var use = band switch { "healthy" => 0.75 + 0.1 * phase, "at-risk" => 0.9 + 0.15 * phase, _ => 1.0 + 0.2 * phase } + fixedPart.NextDouble() * 0.05;
            licences.Add(Licence($"LIC-{code}-{licences.Count}", product, publisher, "app-" + product.ToLowerInvariant().Replace(' ', '-'), owned, (int)Math.Round(Nudge(owned * use, owned * 0.01)), endsIn));
        }

        return new Dictionary<string, object>
        {
            ["tenant"] = TenantId(accountId),
            ["name"] = "Demo customer " + code,
            ["clientId"] = "demo-" + accountId.ToString("N"),
            ["devices"] = (int)Math.Round(Nudge(devices, devices * 0.01)),
            ["reportingPct"] = Math.Clamp(Nudge(reporting, 2), 1, 100),
            ["newestScanHours"] = Math.Max(0.1, Nudge(newest, newest * 0.2)),
            ["old90"] = Math.Max(0, (int)Math.Round(Nudge(devices * old90Pct, 2))),
            ["agents"] = agents,
            ["extenders"] = extenders,
            ["connectors"] = connectors,
            ["containers"] = Array.Empty<object>(),
            ["licences"] = licences,
        };
    }
#pragma warning restore CA5394

    // Publishers and products for the made-up licences. Product names only: no customer, contract or price
    private static readonly (string Publisher, string Product)[] OtherLicences =
    [
        ("Microsoft", "Microsoft 365 E3"), ("Adobe", "Acrobat Pro"), ("Oracle", "Database Enterprise Edition"), ("Autodesk", "AutoCAD"),
    ];

    // scenarios.json's licence shape, with vendor, application and inUse (what MadeUpAtlas answers the compliance summary from)
    private static Dictionary<string, object> Licence(string reference, string product, string vendor, string application, int quantity, int inUse, int endsIn) => new()
    {
        ["ref"] = reference, ["product"] = product, ["vendor"] = vendor, ["application"] = application, ["quantity"] = quantity, ["inUse"] = Math.Max(0, inUse),
        ["startedDaysAgo"] = 365 - endsIn, ["endsInDays"] = endsIn,
    };

    /// <summary>FNV-1a over all 16 bytes. Issue #566: the first 4 bytes alone were the same for every seeded demo account
    /// (11111111-1111-..., 22222222-2222-...), so they all got one band.</summary>
    public static int Seed(Guid accountId)
    {
        var hash = 2166136261u;
        foreach (var b in accountId.ToByteArray()) hash = (hash ^ b) * 16777619u;
        return (int)(hash & int.MaxValue);
    }

    private static Dictionary<string, object> Extender(string name, string status, string release, double heartbeatHours) => new()
    {
        ["name"] = name, ["status"] = status, ["release"] = release, ["heartbeatHours"] = heartbeatHours,
    };

    private static Dictionary<string, object?> Connector(string name, string type, int settings, int sync, double lastSyncHours, string? message) => new()
    {
        ["name"] = name, ["type"] = type, ["settings"] = settings, ["sync"] = sync, ["lastSyncHours"] = lastSyncHours, ["message"] = message,
    };
}
