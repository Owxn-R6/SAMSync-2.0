#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace SamSyncOrbit.SnowAtlasHealth;

/// <summary>What one scoring gives back: the whole health (ORBIT's shape, as JSON), and the parts the database keeps in their own columns.</summary>
public sealed record SnowAtlasHealthResult(
    string HealthJson,
    int? Score,
    string Band,
    int? Devices,
    int? Reporting,
    int? Old90,
    string ExtendersJson,
    IReadOnlyList<SnowAtlasFix> Fixes);

/// <summary>One thing to fix. Key ties it to its signal or case, so it never changes for the same problem. Level: red, amber or info.</summary>
public sealed record SnowAtlasFix(string Key, string Level, string Title, string Text, int Points);

/// <summary>
/// Turns a Snow Atlas reading into ORBIT's technical health score, the same way ORBIT's engine does (OrbitEngine.Health):
/// which agent versions and Extender releases count as current is judged across every customer, so the other customers' latest readings come in too.
/// </summary>
public sealed class SnowAtlasScorer
{
    private readonly Dictionary<string, object> _life;

    public SnowAtlasScorer(string agentLifecycleFile)
    {
        _life = (Dictionary<string, object>)Json.Read(File.ReadAllText(agentLifecycleFile, Encoding.UTF8));
    }

    public static SnowAtlasScorer FromOptions(SnowAtlasHealthOptions options)
        => new(Path.Combine(options.DataFolder, "agent-lifecycle.json"));

    /// <param name="snapshotJson">This customer's reading (the technical_health record's payload).</param>
    /// <param name="targetPct">This customer's check-in target.</param>
    /// <param name="othersSnapshotJson">Every other customer's latest reading. Anything that isn't a reading is ignored.</param>
    public SnowAtlasHealthResult Score(string snapshotJson, int targetPct, IEnumerable<string> othersSnapshotJson, DateTime nowUtc)
    {
        var snap = Json.Read(snapshotJson) as Dictionary<string, object> ?? throw new ArgumentException("Not a Snow Atlas reading.", nameof(snapshotJson));
        var others = othersSnapshotJson.Select(TryRead).Where(x => x is not null).Select(x => x!).ToList();
        var everyone = others.Concat([snap]).ToList();
        var credit = TechHealth.Judge(everyone.Select(c => Json.Dict(c, "agents")));
        var seen = everyone.SelectMany(c => Json.List(c, "extenders")).Select(x => Json.Str(x, "release")).ToList();
        var health = TechHealth.Score(snap, targetPct, credit, seen, _life, nowUtc);

        var fixes = Json.List(health, "fixes")
            .Select(f => new SnowAtlasFix(Json.Str(f, "key"), Json.Str(f, "level"), Json.Str(f, "title"), Json.Str(f, "text"), Json.Int(f, "points") ?? 0))
            .ToList();

        return new SnowAtlasHealthResult(
            HealthJson: Json.Write(health),
            Score: Json.Int(health, "score"),
            Band: Json.Str(health, "band"),
            Devices: Json.Int(health, "devices"),
            Reporting: Json.Int(health, "reporting"),
            Old90: Json.Int(health, "old90"),
            ExtendersJson: Json.Write(Json.List(snap, "extenders")),
            Fixes: fixes);
    }

    private static Dictionary<string, object>? TryRead(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return Json.Read(json) as Dictionary<string, object>;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
