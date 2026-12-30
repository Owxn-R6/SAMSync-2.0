using System.Collections.Concurrent;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Services;

/// <summary>
/// Issue #181: the lists the app loads, kept in memory per data mode (live and demo never share an entry). Before serving,
/// one version query (<see cref="ISamSyncRepository.GetDataVersionsAsync"/>) says whether the list's tables changed,
/// whoever wrote to them; only then is it read again. Each replica keeps its own copy and the version check keeps it right.
/// At most one entry per mode and list, so memory stays at about one copy of what the app downloads.
/// </summary>
public sealed class ListCache(TimeProvider clock)
{
    /// <summary>Read again after this however the versions look: the safety net for anything the counters miss.</summary>
    public static readonly TimeSpan SafetyTtl = TimeSpan.FromMinutes(5);

    private sealed record Entry(string? Variant, long Version, DateTimeOffset LoadedAt, object Data);

    private readonly ConcurrentDictionary<(string Mode, string List), Entry> _entries = new();

    /// <summary>variant: the query it was loaded with (one per list is kept). Unknown versions mean no caching.</summary>
    public async Task<IReadOnlyList<T>> GetAsync<T>(string mode, string list, string? variant,
        Func<Task<IReadOnlyDictionary<string, long>?>> versions, Func<Task<IReadOnlyList<T>>> load)
    {
        // Versions first: a write landing during the load then shows up as a new version next time, never as a stale hit
        if ((await versions())?.TryGetValue(list, out var version) != true) return await load();
        // After a switch nothing from the other mode stays in memory
        foreach (var other in _entries.Keys.Where(k => k.Mode != mode)) _entries.TryRemove(other, out _);
        var key = (mode, list);
        if (_entries.TryGetValue(key, out var e) && e.Variant == variant && e.Version == version
            && clock.GetUtcNow() - e.LoadedAt < SafetyTtl)
            return (IReadOnlyList<T>)e.Data;
        var data = await load();
        _entries[key] = new Entry(variant, version, clock.GetUtcNow(), data);
        return data;
    }

    /// <summary>After this replica's own write: the counters can take a few seconds to move, and the writer must see it now.</summary>
    public void Clear(string mode)
    {
        foreach (var key in _entries.Keys.Where(k => k.Mode == mode)) _entries.TryRemove(key, out _);
    }

    public static string ModeOf(IServiceProvider requestServices)
        => requestServices.GetService<ActiveDataMode>() is { IsResolved: true } active ? active.Current : DataModes.Live;
}

/// <summary>The request's view of <see cref="ListCache"/>: its data mode and its repository's versions.</summary>
public sealed class CachedLists(ListCache cache, ISamSyncRepository repo, IServiceProvider services)
{
    public Task<IReadOnlyList<T>> GetAsync<T>(string list, Func<Task<IReadOnlyList<T>>> load, CancellationToken ct, string? variant = null)
        => cache.GetAsync(ListCache.ModeOf(services), list, variant, () => repo.GetDataVersionsAsync(ct), load);
}
