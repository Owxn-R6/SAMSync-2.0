// ORBIT's engine: scores the Snow Atlas readings the connector platform stores for SAMSync's customers (issue #91).
// ORBIT reads no platform itself: connections are set up in the admin console and read by the shared connector library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

public class OrbitEngine
{
    readonly string folder, fleetFile;

    // folder: where agent-lifecycle.json is. fleetFile: tech-health.json, used to judge which agent versions are current
    public OrbitEngine(string folder, string fleetFile) { this.folder = folder; this.fleetFile = fleetFile; }

    // Issue #91: scores the readings the connector platform stored (orbit.platform_checks), instead of reading Snow Atlas from here.
    // readings: each customer's latest stored reading, as Snow Atlas returned it, by ORBIT's customer name. Gives back a health for
    // each one worth scoring; a reading whose inventory part failed is left out, so the last good score stays
    public Dictionary<string, Dictionary<string, object>> ScoreStored(IDictionary<string, Dictionary<string, object>> readings, DateTime now)
    {
        var fleet = File.Exists(fleetFile) ? Json.List(ReadFile(fleetFile), "customers") : new List<Dictionary<string, object>>();
        var snaps = readings.Where(r => r.Value != null).Select(r =>
        {
            var snap = new Dictionary<string, object>(r.Value); snap["id"] = r.Key; snap["name"] = r.Key;
            return snap;
        }).ToList();
        // Which agent versions and Extender releases count as current is judged across everyone
        var everyone = fleet.Where(c => !readings.ContainsKey(Json.Str(c, "name"))).Concat(snaps).ToList();
        var credit = TechHealth.Judge(everyone.Select(c => Json.Dict(c, "agents")));
        var seen = everyone.SelectMany(c => Json.List(c, "extenders")).Select(x => Json.Str(x, "release")).ToList();
        var life = ReadFile(Path.Combine(folder, "agent-lifecycle.json"));
        var scored = new Dictionary<string, Dictionary<string, object>>();
        foreach (var snap in snaps)
        {
            var errors = Json.Dict(snap, "errors");
            if ((errors != null && errors.ContainsKey("inventory")) || Json.Int(snap, "total") == null) continue;
            // A customer with their own check-in target keeps it. Everyone else gets the standard 70%
            var own = fleet.FirstOrDefault(c => Json.Str(c, "name") == Json.Str(snap, "name"));
            scored[Json.Str(snap, "name")] = TechHealth.Score(snap, Json.Int(own, "target") ?? 70, credit, seen, life, now);
        }
        return scored;
    }

    static Dictionary<string, object> ReadFile(string path) { return (Dictionary<string, object>)Json.Read(File.ReadAllText(path, Encoding.UTF8)); }
}
