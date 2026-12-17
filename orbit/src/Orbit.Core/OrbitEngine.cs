// ORBIT's engine: tests one customer's connection, or reads their technical health (moved from PowerShell to C# on 13 Dec 2026).
// It also scores the Snow Atlas readings the connector platform stores for SAMSync's customers (ScoreStored, issue #91).
// It runs inside ORBIT itself, so a customer's key is never written to a file, a log, or another program's command line.
//   In:  { mode: test | check, name, baseUrl, tenantId, clientId, secret, demo }
//   Out: { ok, steps } for a test, { ok, steps, health } for a check, as JSON text. Null means it couldn't finish
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

public class OrbitEngine
{
    readonly string folder, fleetFile;
    // Flexera's own public list. Nothing about a customer is sent to it
    const string FlexeraExtenderList = "https://sasnowproducts.blob.core.windows.net/extender/Extender_version.json";
    // SAMPLE: goes with the demo folder when real connections are turned on. Null when its file isn't there
    readonly MadeUpAtlas madeUp;

    // folder: where agent-lifecycle.json is. fleetFile: tech-health.json, used to judge which agent versions are current
    public OrbitEngine(string folder, string fleetFile) 
    {
        this.folder = folder; this.fleetFile = fleetFile;
        string made = Path.Combine(folder, "fake-atlas", "scenarios.json"); if (File.Exists(made)) madeUp = new MadeUpAtlas(made);
    }

    // Three minutes at most for one customer. After that it counts as "couldn't finish"
    public string Run(Dictionary<string, object> q)
    {
        bool demo = Json.Bool(q, "demo"); string address = Json.Str(q, "baseUrl");
        try
        {
            using (var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3)))
            using (var atlas = new SnowAtlas(address, Json.Str(q, "tenantId"), Json.Str(q, "clientId"), Json.Str(q, "secret"),
                demo ? address + "/extender/Extender_version.json" : FlexeraExtenderList, demo ? 0 : 500, limit.Token, demo && address == MadeUpAtlas.Address ? madeUp : null))
            {
                var steps = atlas.Test();
                bool ok = !steps.Any(s => (bool)s["must"] && (string)s["state"] != "ok");
                var answer = new Dictionary<string, object> { { "ok", ok }, { "steps", steps } };
                if (ok && Json.Str(q, "mode") == "check") answer["health"] = Health(atlas, Json.Str(q, "name"));
                return Json.Write(answer);
            }
        }
        catch (Exception) { return null; }   // the service says "couldn't finish"; details stay out of the answer in case they hold something private
    }

    // Turns a reading into a score. With no device counts there's nothing worth scoring, so the last good score stays
    Dictionary<string, object> Health(SnowAtlas atlas, string name)
    {
        var fleet = File.Exists(fleetFile) ? Json.List(ReadFile(fleetFile), "customers") : new List<Dictionary<string, object>>();
        // A customer with their own check-in target keeps it. Everyone else gets the standard 70% in 7 days
        var own = fleet.FirstOrDefault(c => Json.Str(c, "name") == name);
        int target = Json.Int(own, "target") ?? 70, days = Json.Int(own, "days") ?? 7;
        var snap = atlas.Snapshot(name, name, days);
        if (Json.Dict(snap, "errors").ContainsKey("inventory")) throw new AtlasException("No inventory", 0);
        // Which agent versions and Extender releases count as current is judged across every customer, so the others' numbers come along too
        var everyone = fleet.Where(c => c != own).Concat(new[] { snap }).ToList();
        var credit = TechHealth.Judge(everyone.Select(c => Json.Dict(c, "agents")));
        var seen = everyone.SelectMany(c => Json.List(c, "extenders")).Select(x => Json.Str(x, "release")).ToList();
        return TechHealth.Score(snap, target, credit, seen, ReadFile(Path.Combine(folder, "agent-lifecycle.json")), DateTime.UtcNow);
    }

    // Issue #91: scores the readings the connector platform stored (orbit.platform_checks), instead of reading Snow Atlas from here.
    // readings: each customer's latest stored reading, as Snow Atlas returned it, by ORBIT's customer name. Gives back a health for
    // each one worth scoring, the same as Health does; a reading whose inventory part failed is left out, so the last good score stays
    public Dictionary<string, Dictionary<string, object>> ScoreStored(IDictionary<string, Dictionary<string, object>> readings, DateTime now)
    {
        var fleet = File.Exists(fleetFile) ? Json.List(ReadFile(fleetFile), "customers") : new List<Dictionary<string, object>>();
        var snaps = readings.Where(r => r.Value != null).Select(r =>
        {
            var snap = new Dictionary<string, object>(r.Value); snap["id"] = r.Key; snap["name"] = r.Key;
            return snap;
        }).ToList();
        // Which agent versions and Extender releases count as current is judged across everyone, the same as Health
        var everyone = fleet.Where(c => !readings.ContainsKey(Json.Str(c, "name"))).Concat(snaps).ToList();
        var credit = TechHealth.Judge(everyone.Select(c => Json.Dict(c, "agents")));
        var seen = everyone.SelectMany(c => Json.List(c, "extenders")).Select(x => Json.Str(x, "release")).ToList();
        var life = ReadFile(Path.Combine(folder, "agent-lifecycle.json"));
        var scored = new Dictionary<string, Dictionary<string, object>>();
        foreach (var snap in snaps)
        {
            var errors = Json.Dict(snap, "errors");
            if ((errors != null && errors.ContainsKey("inventory")) || Json.Int(snap, "total") == null) continue;
            // A customer with their own check-in target keeps it. Everyone else gets the standard 70%. KEEP IN STEP with Health
            var own = fleet.FirstOrDefault(c => Json.Str(c, "name") == Json.Str(snap, "name"));
            scored[Json.Str(snap, "name")] = TechHealth.Score(snap, Json.Int(own, "target") ?? 70, credit, seen, life, now);
        }
        return scored;
    }

    static Dictionary<string, object> ReadFile(string path) { return (Dictionary<string, object>)Json.Read(File.ReadAllText(path, Encoding.UTF8)); }
}
