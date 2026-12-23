using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #319: reference data (catalog, lookups, Document Studio, calendar rules) has one shared copy in live, but demo
/// rows still point at it by foreign key (account products → products, documents → templates, profiles → lookups,
/// calendar events → rules). This copies it live → demo so those keys resolve. Run it after <see cref="DemoUserMirror"/>:
/// the rows name their authors. Demo-only rows are kept; a demo row that clashes with a live row on its unique name is
/// a seeded duplicate, so its references move to the live row and it goes.
/// </summary>
public static class DemoReferenceMirror
{
    public static Task<int> SyncAsync(PlatformDbContext live, PlatformDbContext demo, CancellationToken ct = default)
        => demo.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            demo.ChangeTracker.Clear();   // a retry starts again from what the database holds
            await using var tx = demo.Database.IsRelational() ? await demo.Database.BeginTransactionAsync(ct) : null;
            var changed = 0;
            // Parents first: themes point at assets, templates at themes.
            changed += await MirrorAsync<DocumentAsset>(live, demo, x => x.Id, x => x.AssetKey, x => x.AssetKey += Aside(x.Id), ct);
            changed += await MirrorAsync<DocumentTheme>(live, demo, x => x.Id, x => x.Slug, x => x.Slug += Aside(x.Id), ct);
            changed += await MirrorAsync<DocumentSectionBlock>(live, demo, x => x.Id, x => x.SectionKey, x => x.SectionKey += Aside(x.Id), ct);
            changed += await MirrorAsync<DocumentTemplate>(live, demo, x => x.Id, x => x.TemplateKey, x => x.TemplateKey += Aside(x.Id), ct);
            changed += await MirrorAsync<SharedProduct>(live, demo, x => x.Id, x => x.ProductName, x => x.ProductName += Aside(x.Id), ct);
            changed += await MirrorAsync<SamLookupItem>(live, demo, x => x.Id, x => $"{x.Category}\n{x.Code}", x => x.Code += Aside(x.Id), ct);
            changed += await MirrorAsync<SamCalendarScheduleRule>(live, demo, x => x.Id, null, null, ct);
            if (tx is not null) await tx.CommitAsync(ct);
            return changed;
        });

    private static string Aside(Guid id) => $" ~demo {id:N}";

    private static async Task<int> MirrorAsync<T>(PlatformDbContext live, PlatformDbContext demo, Func<T, Guid> id,
        Func<T, string>? uniqueKey, Action<T>? setAside, CancellationToken ct) where T : class
    {
        var liveRows = await live.Set<T>().AsNoTracking().ToListAsync(ct);
        var liveIds = liveRows.Select(id).ToHashSet();
        var demoRows = await demo.Set<T>().ToListAsync(ct);
        var byId = demoRows.ToDictionary(id);

        // Free each unique name a live row needs before the live row takes it.
        var duplicates = new List<(T Row, Guid LiveId)>();
        if (uniqueKey is not null)
        {
            var byKey = demoRows.GroupBy(uniqueKey).ToDictionary(g => g.Key, g => g.First());
            foreach (var row in liveRows)
            {
                if (!byKey.TryGetValue(uniqueKey(row), out var d) || id(d) == id(row)) continue;
                setAside!(d);
                // A demo row that is itself a live row only swapped names; the upsert below fixes it.
                if (!liveIds.Contains(id(d))) duplicates.Add((d, id(row)));
            }
            await demo.SaveChangesAsync(ct);
        }

        foreach (var row in liveRows)
        {
            if (byId.TryGetValue(id(row), out var d)) demo.Entry(d).CurrentValues.SetValues(row);
            else demo.Add(row);
        }
        var changed = demo.ChangeTracker.Entries<T>().Count(e => e.State is EntityState.Added or EntityState.Modified);
        await demo.SaveChangesAsync(ct);

        foreach (var (row, liveId) in duplicates)
        {
            await RepointAsync<T>(demo, id(row), liveId, ct);
            demo.Remove(row);
        }
        if (duplicates.Count > 0) await demo.SaveChangesAsync(ct);
        return changed + duplicates.Count;
    }

    // Every single-column foreign key that points at T's table, read from the demo database's own catalog.
    private static async Task RepointAsync<T>(PlatformDbContext demo, Guid from, Guid to, CancellationToken ct)
    {
        if (!demo.Database.IsRelational()) return;
        var entity = demo.Model.FindEntityType(typeof(T))!;
        var updates = await demo.Database.SqlQueryRaw<string>(
            """
            SELECT format('UPDATE %I.%I SET %I = @to WHERE %I = @from', n.nspname, cl.relname, a.attname, a.attname) AS "Value"
            FROM pg_constraint c
            JOIN pg_class cl ON cl.oid = c.conrelid
            JOIN pg_namespace n ON n.oid = cl.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = c.conkey[1]
            WHERE c.contype = 'f' AND cardinality(c.conkey) = 1 AND c.confrelid = to_regclass({0})
            """, $"{entity.GetSchema()}.{entity.GetTableName()}").ToListAsync(ct);
        foreach (var sql in updates)
            await demo.Database.ExecuteSqlRawAsync(sql, [new NpgsqlParameter("to", to), new NpgsqlParameter("from", from)], ct);
    }
}
