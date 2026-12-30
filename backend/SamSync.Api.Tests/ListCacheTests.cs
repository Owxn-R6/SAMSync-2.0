using SamSync.Api.Services;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #181: the API's in-memory list cache, driven by the per-list change counters.</summary>
public sealed class ListCacheTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly Dictionary<string, long> _versions = new() { ["notes"] = 1 };
    private int _loads;

    private ListCache Cache() => new(_clock);

    private Task<IReadOnlyList<string>> Get(ListCache cache, string mode = "live", string? variant = null, string list = "notes")
        => cache.GetAsync(mode, list, variant, () => Task.FromResult<IReadOnlyDictionary<string, long>?>(_versions),
            () => Task.FromResult<IReadOnlyList<string>>([$"{mode} load {++_loads}"]));

    [Fact]
    public async Task Unchanged_data_is_served_from_the_cache()
    {
        var cache = Cache();
        var first = await Get(cache);
        Assert.Same(first, await Get(cache));
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task A_new_version_reloads()
    {
        var cache = Cache();
        await Get(cache);
        _versions["notes"] = 2;
        Assert.Equal(["live load 2"], await Get(cache));
        await Get(cache);
        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task Live_and_demo_never_share_an_entry()
    {
        var cache = Cache();
        Assert.Equal(["live load 1"], await Get(cache, "live"));
        Assert.Equal(["demo load 2"], await Get(cache, "demo"));
        // Issue #784: a switch drops what the other mode left behind
        Assert.Equal(["live load 3"], await Get(cache, "live"));

        cache.Clear("demo");
        Assert.Equal(["live load 3"], await Get(cache, "live"));
        Assert.Equal(["demo load 4"], await Get(cache, "demo"));
    }

    [Fact]
    public async Task The_safety_ttl_reloads_even_when_nothing_seems_to_change()
    {
        var cache = Cache();
        await Get(cache);
        _clock.Now += ListCache.SafetyTtl;
        await Get(cache);
        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task Another_query_replaces_the_entry_rather_than_adding_one()
    {
        var cache = Cache();
        await Get(cache, variant: "90");
        await Get(cache, variant: "30");
        await Get(cache, variant: "90");
        Assert.Equal(3, _loads);
    }

    [Fact]
    public async Task Nothing_is_cached_when_the_versions_are_unknown()
    {
        var cache = Cache();
        await Get(cache, list: "unknown");
        await Get(cache, list: "unknown");
        Assert.Equal(2, _loads);
    }
}
