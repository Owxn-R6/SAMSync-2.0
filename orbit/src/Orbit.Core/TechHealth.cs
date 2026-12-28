// TECHNICAL HEALTH SCORE (agreed 11 Dec 2026, see review\07-technical-health-score.md). Pure calculation: it takes a snapshot from a
// connector (SnowAtlas.cs) and returns the score, its five parts, and what to fix (with points). It never reads or saves anything.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

// How ORBIT writes numbers and ages, the same on every PC
public static class Words
{
    public static string Number(int n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
    public static string Ago(double hours) { return hours < 1 ? "under an hour ago" : hours < 48 ? (int)Math.Floor(hours) + " hours ago" : (int)Math.Floor(hours / 24) + " days ago"; }
    public static string Date(DateTime d) { return d.ToString("d MMM yyyy", CultureInfo.InvariantCulture); }
    public static string Short(double n) { return n.ToString("0.#", CultureInfo.InvariantCulture); }
}

// Which agent versions count as current, judged across EVERY customer
public class AgentCredit
{
    public Dictionary<string, double> Credit = new Dictionary<string, double>();
    public List<string> Current = new List<string>();
    public double Of(string key) { double c; return Credit.TryGetValue(key, out c) ? c : 0; }
}

public static class TechHealth
{
    // The weights live here, in one place, so they can be tuned once real numbers come in
    // KEEP IN STEP: technical-health.js in web/northstar/teams/sam-technical works the score out again when a customer's target changes, and demo/TechHealth.psm1 makes the demo data.
    // They use the same weights, bands and sums. Change all three, then run the tests. The five weights add up to 100
    const double CoverageMax = 40, ArrivingMax = 5, ExtendersMax = 20, ConnectorsMax = 25, AgentsMax = 10;
    // Which set of points a saved day used: day.w in the history. A day without one is from before 27 Dec 2026, when Rob put connectors up to 25. Change the points? Put this up by one and teach SamePoints the old set
    public const int PointsSet = 2;
    static readonly Dictionary<string, double[]> Changed = new Dictionary<string, double[]> { { "coverage", new[] { 40, CoverageMax } }, { "arriving", new[] { 10, ArrivingMax } }, { "extenders", new[] { 20, ExtendersMax } }, { "connectors", new[] { 15, ConnectorsMax } }, { "agents", new[] { 15, AgentsMax } } };
    // 75 and over is green, 50 and over amber, under that red
    const int Green = 75, Amber = 50;

    // State: supported, ending or unsupported. Line: the version family, e.g. 6.x. Label: the words people see
    class Support { public string State, Line, Label; }
    // One thing to fix. Points: what fixing it would add. Level: red, amber or info (only worth noting). Key: what ties it to its case, so never reword one
    class Fix { public string Text, Level, Key, Title; public double Points; }

    // ------------------------------------------------------------ helpers

    // Hours since a time, or null when there isn't one. Null means "not known", and is never counted as 0
    static double? HoursSince(string when, DateTime now)
    {
        DateTime d;
        return DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out d) ? (now - d).TotalHours : (double?)null;
    }
    // A version as numbers, so 7.10 comes after 7.9. Anything after the first three parts is ignored
    static Version Ver(string v)
    {
        var p = Regex.Replace(v ?? "", @"[^\d.].*$", "").Split('.').Where(x => x != "").Select(int.Parse).Concat(new[] { 0, 0, 0 }).Take(3).ToArray();
        return new Version(p[0], p[1], p[2]);
    }
    static bool IsUnix(string key) { return key.StartsWith("unix "); }
    static string AgentVer(string key) { return IsUnix(key) ? key.Substring(5) : key; }
    static bool Has(string text, string pattern) { return Regex.IsMatch(text ?? "", pattern, RegexOptions.IgnoreCase); }

    /// <summary>One Extender's RAG: red = not running (switched off, no heartbeat for 24 h or never, or its status says error/stopped),
    /// amber = running with problems (status says warning/started), green = running. now: when it was read.
    /// The one rule for every page that colours an Extender (ORBIT, SAMSync's account page, the admin console's read preview).
    /// KEEP IN STEP: the Extenders part in demo/TechHealth.psm1.</summary>
    public static string ExtenderState(string status, string lastHeartbeat, bool disabled, DateTime now)
    {
        double? beat = HoursSince(lastHeartbeat, now);
        if (disabled || beat == null || beat > 24 || Has(status, "error|stopped")) return "red";
        return Has(status, "warning|started") ? "amber" : "green";
    }
    static string S(int n) { return n == 1 ? "" : "s"; }

    // The two newest major.minor releases on at least 5% of all devices are current (full credit), the next one in wide use gets half, anything older none
    public static AgentCredit Judge(IEnumerable<Dictionary<string, object>> everyonesAgents)
    {
        var all = new Dictionary<string, int>(); var keys = new HashSet<string>(); double total = 0;
        foreach (var agents in everyonesAgents.Where(a => a != null))
            foreach (string k in agents.Keys)
            {
                int n = Json.Int(agents, k) ?? 0, had; string v = AgentVer(k);
                keys.Add(k); all.TryGetValue(v, out had); all[v] = had + n; total += n;
            }
        // In wide use: on 5% of devices or more. Stops one test PC on a brand new version making everybody else look old
        var wide = all.Where(x => total > 0 && x.Value / total >= 0.05).Select(x => x.Key).OrderByDescending(Ver).ToList();
        var r = new AgentCredit { Current = wide.Take(2).ToList() };
        foreach (string k in keys)
        {
            var v = Ver(AgentVer(k));
            r.Credit[k] = wide.Count == 0 ? 0 : v >= Ver(wide[Math.Min(1, wide.Count - 1)]) ? 1 : wide.Count >= 3 && v >= Ver(wide[2]) ? 0.5 : 0;
        }
        return r;
    }

    // Is this agent version still supported by Flexera? Uses agent-lifecycle.json (Flexera's announced dates).
    // supported | ending (end of life, support ending soon) | unsupported (support has ended)
    static Support SupportOf(string key, Dictionary<string, object> life, DateTime now)
    {
        bool unix = IsUnix(key); int major = Ver(AgentVer(key)).Major;
        var lines = Json.List(life, "lines");
        var line = lines.FirstOrDefault(x => Json.Int(x, "major") == major);
        if (line == null)
        {
            // 5 and older share one line in the list. A version newer than any in the list is taken as supported, because it has only just come out
            if (major <= 5) line = lines.FirstOrDefault(x => Json.Int(x, "major") == 0);
            else if (major > lines.Max(x => Json.Int(x, "major") ?? 0)) line = new Dictionary<string, object> { { "name", major + ".x" }, { "status", "Supported" } };
            if (line == null) return new Support { State = "supported", Line = major + ".x", Label = "Not in ORBIT's support list: check agent-lifecycle.json" };
        }
        var rule = unix && Json.Dict(line, "unix") != null ? Json.Dict(line, "unix") : line;
        string name = Json.Str(line, "name") + (unix ? " (Unix)" : "");
        DateTime? ends = Day(rule, "endOfSupport"), old = Day(rule, "endOfLife");
        if (ends != null)
        {
            int days = (int)Math.Ceiling((ends.Value - now).TotalDays);
            if (days <= 0) return new Support { State = "unsupported", Line = name, Label = "Out of support since " + Words.Date(ends.Value) };
            bool past = old != null && old <= now;
            if (past || days <= (Json.Int(life, "warnDays") ?? 0))
                return new Support { State = "ending", Line = name, Label = (past ? "End of life since " + Words.Date(old.Value) + "; s" : "S") + "upport ends " + Words.Date(ends.Value) + " (in " + days + " days)" };
            return new Support { State = "supported", Line = name, Label = "Supported until " + Words.Date(ends.Value) };
        }
        if (Json.Str(rule, "status") == "Unsupported") return new Support { State = "unsupported", Line = name, Label = "Out of support" };
        return new Support { State = "supported", Line = name, Label = "Supported" };
    }
    static DateTime? Day(Dictionary<string, object> d, string k)
    {
        string v = Json.Str(d, k);
        return v == "" ? (DateTime?)null : DateTime.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    // Releases behind Flexera's latest Extender, counting Flexera's own list of releases (agent-lifecycle.json) and any other one seen, in order
    static int? ReleaseGap(string release, string latest, IEnumerable<string> seen)
    {
        if (string.IsNullOrEmpty(release) || string.IsNullOrEmpty(latest)) return null;
        Func<string, Version> mm = v => { var x = Ver(v); return new Version(x.Major, x.Minor); };
        var list = seen.Concat(new[] { latest }).Where(x => !string.IsNullOrEmpty(x)).Select(mm).Distinct().OrderByDescending(x => x).ToList();
        int a = list.IndexOf(mm(release)), b = list.IndexOf(mm(latest));
        return a < 0 || b < 0 ? (int?)null : Math.Max(0, a - b);
    }

    // ------------------------------------------------------------ the score

    // snap: what SnowAtlas.cs read. target: the % this customer should reach. credit: which agents count as current. releasesSeen: every customer's Extender releases. life: agent-lifecycle.json
    public static Dictionary<string, object> Score(Dictionary<string, object> snap, int target, AgentCredit credit, IList<string> releasesSeen, Dictionary<string, object> life, DateTime now)
    {
        var parts = new List<Dictionary<string, object>>(); var fixes = new List<Fix>();
        var errors = Json.Dict(snap, "errors") ?? new Dictionary<string, object>();
        // Adds one part of the score. Pass null for got when it couldn't be measured: it's then left out, not scored as 0
        Action<string, string, double, double?, string> part = (key, name, max, got, note) => parts.Add(new Dictionary<string, object> { { "key", key }, { "name", name }, { "max", (int)max }, { "got", got == null ? (object)null : Math.Round(got.Value, 1) }, { "note", note } });
        // Every problem has its own key (e.g. "connector|Microsoft 365") so it can have its own ServiceNow case, and a short case title
        Action<string, double, string, string, string> fix = (text, points, level, key, title) => { if (points > 0.05) fixes.Add(new Fix { Text = text, Points = points, Level = level, Key = key, Title = title }); };

        // 1. Inventory coverage (40): hitting the customer's target earns 30; below it falls to 0 at HALF the target (35% for a 70% target), above it rises to 40 at 100%
        int? total = Json.Int(snap, "total"), reporting = Json.Int(snap, "reporting"), old90 = Json.Int(snap, "old90");
        int days = Json.Int(snap, "reportingDays") ?? 7; double? pct = null;
        // Read, and nothing there: say that, never "not read yet" (issue #640). KEEP IN STEP: health-parts.js looks for "no devices"
        DateTime read; string none = total != 0 ? null : Or(Json.Str(snap, "platform"), "Snow Atlas") + " has no devices for this customer"
            + (DateTime.TryParse(Json.Str(snap, "checkedAt"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out read) ? " (read " + Words.Date(read) + ")" : "");
        if (total > 0 && reporting != null)
        {
            double p = 100.0 * reporting.Value / total.Value, got = CoveragePoints(p, target); pct = p;
            part("coverage", "Inventory coverage", CoverageMax, got, CoverageNote(p, total.Value, target));
            var f = CoverageFix(total.Value, reporting.Value, target, days, got);
            if (f != null) fix(f.Text, f.Points, f.Level, f.Key, f.Title);
            if (old90 > 0) fix(Words.Number(old90.Value) + " devices not seen for 90+ days are still in the estate: archive or delete them.", 0.1, "info", "housekeeping|old90", "Devices unseen for 90+ days still in the estate");
        }
        else part("coverage", "Inventory coverage", CoverageMax, null, Or(Json.Str(errors, "inventory"), Or(none, "No devices to measure")));

        // 2. Data arriving (5): newest scan within 24 h = 5, within 72 h = 2.5, older = 0
        double? age = HoursSince(Json.Str(snap, "newestScan"), now);
        if (age != null)
        {
            double got = age <= 24 ? ArrivingMax : age <= 72 ? ArrivingMax / 2 : 0; string since = Words.Ago(age.Value).Replace(" ago", "");
            part("arriving", "Data arriving", ArrivingMax, got, "Newest scan arrived " + Words.Ago(age.Value));
            string checkTarget = Json.Str(snap, "platform") == "Snow License Manager" ? "Snow Inventory Server and the agents" : "the Extender and the agents";
            fix("No new scans for " + since + ": check " + checkTarget + " are sending inventory.", ArrivingMax - got, got == 0 ? "red" : "amber", "arriving|scans", "No new inventory scans for " + since);
        }
        else part("arriving", "Data arriving", ArrivingMax, null, Or(none, "Not known yet"));

        // 3. Extenders (20): status 14 (running = full, warning/started = half, error/stopped/silent 24 h = none) + release 6
        string latest = Json.Str(snap, "latestExtender"); var releases = releasesSeen.Concat(Json.List(life, "extenderReleases").Select(x => Json.Str(x, "release"))).ToList();
        var extenders = Json.List(snap, "extenders"); var inUse = extenders.Where(x => !Json.Bool(x, "disabled")).ToList();
        if (errors.ContainsKey("extenders")) part("extenders", "Extenders", ExtendersMax, null, Json.Str(errors, "extenders"));
        else if (inUse.Count == 0) part("extenders", "Extenders", ExtendersMax, null, "No Extenders: not counted");
        else
        {
            // The points are shared between their Extenders, so one bad one out of two loses half
            double each = ExtendersMax / inUse.Count, sum = 0; int bad = 0;
            foreach (var e in inUse)
            {
                string name = Json.Str(e, "name"), status = Json.Str(e, "status"), release = Json.Str(e, "release"), says = status == "" ? "not reporting" : status.ToLowerInvariant();
                double? beat = HoursSince(Json.Str(e, "lastHeartbeat"), now); int? gap = ReleaseGap(release, latest, releases);
                // Running is worth 70% of an Extender's points, and its release the other 30%. One release behind is still fine
                string state = ExtenderState(status, Json.Str(e, "lastHeartbeat"), false, now);
                double running = state == "red" ? 0 : state == "amber" ? 0.5 : 1;
                double upToDate = gap == null || gap <= 1 ? 1 : gap == 2 ? 0.5 : 0;
                sum += each * (0.7 * running + 0.3 * upToDate);
                if (running < 1)
                {
                    bad++;
                    fix("Extender " + name + " is " + says + (running == 0 ? (beat > 24 ? ", last heartbeat " + Words.Ago(beat.Value) : "") + ": restart it and check its log." : ": check its log."),
                        each * 0.7 * (1 - running), running == 0 ? "red" : "amber", "extender|" + name, "Snow Extender " + name + " " + says);
                }
                if (upToDate < 1) fix("Extender " + name + " is on " + release + ", " + gap + " releases behind " + latest + ": upgrade it.", each * 0.3 * (1 - upToDate), "amber", "extender-release|" + name, "Upgrade Snow Extender " + name + " from " + release + " to " + latest);
            }
            part("extenders", "Extenders", ExtendersMax, sum, bad > 0 ? bad + " of " + inUse.Count + " not running properly" : inUse.Count + " Extender" + S(inUse.Count) + " running");
        }

        // 4. Connectors (25): verified and synced within 48 h = full; 2-7 days or testing = half; any failure or 7+ days = none
        var connectors = Json.List(snap, "connectors"); var live = connectors.Where(x => !Json.Bool(x, "archived")).ToList();
        if (errors.ContainsKey("connectors")) part("connectors", "SaaS and cloud connectors", ConnectorsMax, null, Json.Str(errors, "connectors"));
        else if (live.Count == 0) part("connectors", "SaaS and cloud connectors", ConnectorsMax, null, "No connectors: not counted");
        else
        {
            double each = ConnectorsMax / live.Count, sum = 0; int bad = 0;
            foreach (var c in live)
            {
                string name = Json.Str(c, "name"), settings = Json.Str(c, "settings"), sync = Json.Str(c, "sync"), message = Json.Str(c, "message"), why; double earned;
                if (Json.Str(c, "kind") == "Container") { earned = Has(sync, "warn") ? 0.5 : Has(sync, "running|healthy|^ok$|active") ? 1 : 0; why = sync; }
                else
                {
                    double? last = HoursSince(Json.Str(c, "lastSync"), now); bool failed = Has(settings + " " + sync, "fail");
                    // 168 hours is 7 days
                    earned = failed || last == null || last > 168 ? 0 : settings == "Verified" && (sync == "Finished" || sync == "Running") && last <= 48 ? 1 : 0.5;
                    why = failed ? (Has(settings, "fail") ? "settings failing" : "sync failing") + (last == null ? "" : ", last good sync " + Words.Ago(last.Value)) : last == null ? "never synced" : "last sync " + Words.Ago(last.Value);
                }
                sum += each * earned;
                if (earned == 1) continue;
                bad++;
                fix("Connector " + name + ": " + why + (message == "" ? "" : " (" + message.TrimEnd('.') + ")") + ".", each * (1 - earned), earned == 0 ? "red" : "amber", "connector|" + name, "Snow Atlas connector " + name + ": " + why);
            }
            part("connectors", "SaaS and cloud connectors", ConnectorsMax, sum, bad > 0 ? bad + " of " + live.Count + " not working fully" : live.Count + " connector" + S(live.Count) + " working");
        }

        // 5. Agent versions (10): share of devices on a current agent. A version Flexera has ended (or is ending) support for earns nothing, and is called out with its dates
        var agents = Json.Dict(snap, "agents"); var versions = new List<Dictionary<string, object>>(); var systems = new List<Dictionary<string, object>>();
        var support = new Dictionary<string, object> { { "supported", 0 }, { "ending", 0 }, { "unsupported", 0 } };
        // How complete the versions are, when Snow Atlas couldn't give them all (SnowAtlas.ReadAgents)
        string agentsNote = Json.Str(snap, "agentsNote"), devs = Json.Bool(snap, "agentsSampled") ? " sampled devices" : " devices";
        if (agents != null && agents.Count > 0)
        {
            int n = agents.Keys.Sum(k => Json.Int(agents, k) ?? 0); double earned = 0, older = 0, share; int behind = 0;
            var ending = new List<Tuple<Support, int>>(); string newest = credit.Current.FirstOrDefault() ?? "";
            foreach (string k in agents.Keys.OrderBy(IsUnix).ThenByDescending(x => Ver(AgentVer(x))))
            {
                int count = Json.Int(agents, k) ?? 0; var sup = SupportOf(k, life, now); bool supported = sup.State == "supported";
                // Out of support earns nothing, however many customers still use it
                double worth = supported ? credit.Of(k) : 0;
                earned += count * worth; support[sup.State] = (int)support[sup.State] + count;
                if (!supported)
                {
                    int at = ending.FindIndex(x => x.Item1.Line == sup.Line);
                    if (at < 0) ending.Add(Tuple.Create(sup, count)); else ending[at] = Tuple.Create(ending[at].Item1, ending[at].Item2 + count);
                }
                else if (worth < 1) { behind += count; older += count * (1 - worth); }
                versions.Add(new Dictionary<string, object> { { "version", AgentVer(k) + (IsUnix(k) ? " (Unix)" : "") }, { "devices", count }, { "pct", Math.Round(100.0 * count / Math.Max(1, n), 1) },
                    { "current", worth >= 1 ? "current" : worth > 0 ? "one behind" : supported ? "old" : null }, { "support", sup.State }, { "supportLabel", sup.Label } });
            }
            // Not every operating system can run the newest agent. Devices already on the newest theirs can run aren't something to fix, so they're left out of the jobs. The score doesn't change
            var counts = Json.Dict(snap, "agentSystems");
            if (counts != null) systems = AgentSystems.Lines(counts, life, k => { string state = SupportOf(k, life, now).State; return new[] { state == "supported" && credit.Of(k) >= 1 ? "current" : "", state }; });
            foreach (var v in systems.SelectMany(x => Json.List(x, "versions")).Where(v => Json.Str(v, "at") == "limit" && Json.Str(v, "support") == "supported"))
            {
                string label = Json.Str(v, "version"); double worth = credit.Of(label.EndsWith(" (Unix)", StringComparison.Ordinal) ? "unix " + label.Substring(0, label.Length - 7) : label); int stuck = Json.Int(v, "devices") ?? 0;
                if (worth < 1) { behind -= stuck; older -= stuck * (1 - worth); }
            }
            // Where one job's devices should go: "26.2", or how many go to each when they can't all run the same one.
            // The case itself is worked out from the same lines: agentsTo in raise-case.js and AgentsTo in CaseWords.cs
            Func<int, Func<Dictionary<string, object>, bool>, string> to = (all, mine) =>
            {
                if (systems.Count == 0) return newest;
                var go = systems.Where(x => Json.Str(x, "best") != "").GroupBy(x => Json.Str(x, "best")).Select(g => Tuple.Create(g.Key, g.SelectMany(x => Json.List(x, "versions")).Where(mine).Sum(v => Json.Int(v, "devices") ?? 0))).Where(x => x.Item2 > 0).OrderByDescending(x => x.Item2).ToList();
                int check = all - go.Sum(x => x.Item2);
                if (go.Count == 1 && check <= 0) return go[0].Item1;
                return "the newest each can run" + (go.Count == 0 ? "" : ": " + string.Join(", ", go.Select(x => x.Item1 + " on " + Words.Number(x.Item2))) + (check > 0 ? ", and check the other " + Words.Number(check) : ""));
            };
            share = earned / Math.Max(1, n); int unsupported = (int)support["ending"] + (int)support["unsupported"];
            part("agents", "Agent versions", AgentsMax, AgentsMax * share, (int)Math.Floor(100 * share) + "% on a current agent (" + string.Join(" or ", credit.Current) + ")" + (unsupported > 0 ? "; " + Words.Number(unsupported) + " on an end-of-support agent" : "") + (agentsNote == "" ? "" : ". " + agentsNote));
            foreach (var g in ending)
            {
                bool unix = g.Item1.Line.EndsWith("(Unix)", StringComparison.Ordinal); int major = Ver(g.Item1.Line).Major;
                string go = to(g.Item2, v => { string label = Json.Str(v, "version"); int m = Ver(label).Major; return Json.Str(v, "at") == "ending" && label.EndsWith("(Unix)", StringComparison.Ordinal) == unix && (major == 5 ? m <= 5 : m == major); });
                fix(Words.Number(g.Item2) + devs + " (" + Words.Short(Math.Round(100.0 * g.Item2 / n, 1)) + "%) are on agent " + g.Item1.Line + ": " + char.ToLowerInvariant(g.Item1.Label[0]) + g.Item1.Label.Substring(1) + ". Upgrade them to " + go + ".",
                    Math.Max(0.1, AgentsMax * g.Item2 / n), "red", "agents|" + g.Item1.Line, "Upgrade " + Words.Number(g.Item2) + devs + " from Snow agent " + g.Item1.Line + " (end of support)");
            }
            string next = to(behind, v => Json.Str(v, "at") == "behind"); bool several = next.StartsWith("the newest", StringComparison.Ordinal);
            // behind is how many devices, for people to read. older is for the points: a device one version behind loses half, so it counts as half
            if (older >= 1) fix(Words.Number(behind) + devs + " are on an older (still supported) Snow agent: roll out " + next + ".", AgentsMax * older / n, share < 0.6 ? "amber" : "info", "agents|older", "Upgrade " + Words.Number(behind) + devs + " to " + (several ? "a newer Snow agent" : "Snow agent " + next));
        }
        else part("agents", "Agent versions", AgentsMax, null, Or(Json.Str(errors, "agents"), Or(none, Or(agentsNote, "Read once a week: not read yet"))));

        // The score: points earned out of the points that could be measured, scaled to 100
        double possible = 0, scored = 0;
        foreach (var p in parts.Where(x => x["got"] != null)) { possible += (int)p["max"]; scored += (double)p["got"]; }
        // With under 40 of the 100 points measurable there's no score, because it would be a guess. Math.Round takes a half to the even number, and the page copies that
        int? score = possible >= 40 ? (int)Math.Round(100 * scored / possible) : (int?)null; bool capped = false;
        if (score >= Green && pct < target) { score = Green - 1; capped = true; }   // never green while under the customer's target
        double scale = possible > 0 ? 100 / possible : 0;
        // What the pages get. They read these names directly, so renaming one means changing the pages too
        return new Dictionary<string, object>
        {
            { "id", Json.Str(snap, "id") }, { "name", Json.Str(snap, "name") }, { "platform", Json.Str(snap, "platform") }, { "checkedAt", Json.Str(snap, "checkedAt") },
            { "score", score }, { "band", score == null ? "unknown" : score >= Green ? "green" : score >= Amber ? "amber" : "red" }, { "capped", capped },
            { "target", target }, { "reportingPct", pct == null ? (object)null : Math.Round(pct.Value, 1) }, { "devices", total }, { "reporting", reporting }, { "days", days }, { "seen", Json.Dict(snap, "seen") }, { "old90", old90 }, { "newestScan", Json.Str(snap, "newestScan") },   // when the newest scan arrived, so Over time can say when stopped scans start to count (ahead.js)
            { "measured", (int)possible }, { "parts", parts },
            { "fixes", fixes.OrderByDescending(f => f.Points).Select(f => new Dictionary<string, object> { { "text", f.Text }, { "level", f.Level }, { "points", (int)Math.Round(f.Points * scale) }, { "key", f.Key }, { "title", f.Title } }).ToList() },
            { "extenders", extenders.Select(x => new Dictionary<string, object>(x) { ["state"] = ExtenderState(Json.Str(x, "status"), Json.Str(x, "lastHeartbeat"), Json.Bool(x, "disabled"), now), ["behind"] = ReleaseGap(Json.Str(x, "release"), latest, releases) }).ToList() }, { "connectors", connectors }, { "agents", agents }, { "agentsChecked", Json.Int(snap, "agentsChecked") }, { "agentVersions", versions }, { "agentSupport", support }, { "agentSystems", systems }, { "latestAgent", Json.Str(life, "latestAgent") }, { "extenderReleases", Json.List(life, "extenderReleases") }, { "latestExtender", latest }
        };
    }

    // A customer's saved days, all on the same points. Without this, changing the points would look like every customer had got better or worse overnight.
    // Only once their newest day uses today's points, so until their next reading everything still matches the score that's showing. It uses the points each day kept for each part (day.p, OrbitStore.Reasons).
    // A day from before those were kept stays as it was, because there's nothing to work it out from
    public static void SamePoints(IList<Dictionary<string, object>> days)
    {
        if (days.Count == 0 || Json.Int(days[days.Count - 1], "w") != PointsSet) return;
        foreach (var day in days.Where(d => Json.Int(d, "w") == null))
        {
            var p = Json.Dict(day, "p"); if (p == null) continue;
            var now = new Dictionary<string, object>(p); double possible = 0, scored = 0, met = 0;
            foreach (var part in Changed)
            {
                object got; if (!p.TryGetValue(part.Key, out got) || !(got is IConvertible)) continue;
                double was = Convert.ToDouble(got, CultureInfo.InvariantCulture), worth = was * part.Value[1] / part.Value[0];
                now[part.Key] = Math.Round(worth, 1); possible += part.Value[1]; scored += worth; if (part.Key == "coverage") met = was;
            }
            if (possible < 40) continue;
            int score = (int)Math.Round(100 * scored / possible);
            // Reaching the target earns 30, so under 30 means they were under it: never green, the same as Score
            day["s"] = score >= Green && now.ContainsKey("coverage") && p["coverage"] != null && met < 0.75 * CoverageMax ? Green - 1 : score; day["p"] = now; day["w"] = PointsSet;
        }
    }
    // Which points a reading was scored with: day.w for its day, or null for the ones before
    public static int? PointsOf(Dictionary<string, object> health) { var c = Json.List(health, "parts").FirstOrDefault(p => Json.Str(p, "key") == "connectors"); return c != null && Json.Int(c, "max") == (int)ConnectorsMax ? PointsSet : (int?)null; }

    // Devices reporting: the points, the words and what to fix. Used by the reading above and by a customer's own rules below, so they can't drift apart
    static double CoveragePoints(double pct, int target)
    {
        double half = target / 2.0, atTarget = 0.75 * CoverageMax;
        return pct < target ? atTarget * Math.Max(0, (pct - half) / half) : atTarget + (CoverageMax - atTarget) * (pct - target) / Math.Max(1, 100 - target);
    }
    static string CoverageNote(double pct, int total, int target) { return (int)Math.Floor(pct) + "% of " + Words.Number(total) + " active devices reporting (target " + target + "%)"; }
    static Fix CoverageFix(int total, int reporting, int target, int days, double got)
    {
        double p = 100.0 * reporting / total; int shown = (int)Math.Floor(p), missing = (int)Math.Ceiling(total * target / 100.0) - reporting;
        if (p < target) return new Fix { Text = "Only " + shown + "% of devices are reporting, under the " + target + "% target: get " + Words.Number(missing) + " more devices scanning.", Points = 0.75 * CoverageMax - got, Level = "red", Key = "coverage|inventory", Title = "Inventory coverage " + shown + "% is below the " + target + "% target" };
        if (p < 100) return new Fix { Text = Words.Number(total - reporting) + " active devices haven't scanned in " + days + " days.", Points = CoverageMax - got, Level = "info", Key = "coverage|unscanned", Title = "Devices not scanning in the last " + days + " days" };
        return null;
    }

    // ONE SCORE EVERYWHERE (22 Dec 2026). A customer can have their own check-in target and window (data.rules), which a reading doesn't know about.
    // This works their score out again from the reading ORBIT already has, and that's what ORBIT saves, so its pages and SAMSync (db/017) can only ever show the same number.
    // health.base keeps what the reading came with, so taking the rules off puts it back. Gives back a new health and leaves the one it was given alone.
    // KEEP IN STEP: rescore() in technical-health.js does the same on the page while somebody moves the slider. OneScore() in StoreTests.cs has the page's own answers
    public static Dictionary<string, object> Rescore(Dictionary<string, object> health, Dictionary<string, object> rule)
    {
        if (health == null) return null;
        var was = Json.Dict(health, "base");
        int wasTarget = Json.Int(was ?? health, "target") ?? 70, wasDays = Json.Int(was ?? health, "days") ?? 7;
        int target = Json.Int(rule, "target") ?? wasTarget, days = Json.Int(rule, "days") ?? wasDays;
        if (target < 1 || target > 100) target = wasTarget;   // a page can send anything
        bool same = target == wasTarget && days == wasDays;
        if (same && was == null) return health;
        int? total = Json.Int(health, "devices"), seen = Json.Int(Json.Dict(health, "seen"), days.ToString(CultureInfo.InvariantCulture)) ?? (days == (Json.Int(health, "days") ?? 7) ? Json.Int(health, "reporting") : null);
        var parts = Json.List(health, "parts").Select(p => new Dictionary<string, object>(p)).ToList();
        var coverage = parts.FirstOrDefault(p => Json.Str(p, "key") == "coverage");
        // Never counted for that window, or that part couldn't be read: the score stays as the reading had it
        if (total == null || total < 1 || seen == null || coverage == null || Json.Str(coverage, "got") == "") return health;

        double pct = 100.0 * seen.Value / total.Value, got = CoveragePoints(pct, target), possible = 0, scored = 0;
        coverage["got"] = Math.Round(got, 1); coverage["note"] = CoverageNote(pct, total.Value, target);
        foreach (var p in parts.Where(x => Json.Str(x, "got") != "")) { possible += Json.Int(p, "max") ?? 0; scored += Convert.ToDouble(p["got"], CultureInfo.InvariantCulture); }
        int? score = possible >= 40 ? (int)Math.Round(100 * scored / possible) : (int?)null; bool capped = false;
        if (score >= Green && pct < target) { score = Green - 1; capped = true; }
        var fixes = Json.List(health, "fixes").Where(f => !Json.Str(f, "key").StartsWith("coverage|", StringComparison.Ordinal)).ToList();
        var mine = CoverageFix(total.Value, seen.Value, target, days, got);
        if (mine != null) fixes.Insert(0, new Dictionary<string, object> { { "text", mine.Text }, { "level", mine.Level }, { "points", (int)Math.Round(mine.Points * 100 / Math.Max(1, possible)) }, { "key", mine.Key }, { "title", mine.Title } });

        var now = new Dictionary<string, object>(health);
        now["score"] = score; now["band"] = score == null ? "unknown" : score >= Green ? "green" : score >= Amber ? "amber" : "red"; now["capped"] = capped;
        now["target"] = target; now["days"] = days; now["reporting"] = seen.Value; now["reportingPct"] = Math.Round(pct, 1);
        now["parts"] = parts; now["fixes"] = fixes.OrderByDescending(f => Json.Int(f, "points") ?? 0).ToList();
        if (was == null) was = new Dictionary<string, object> { { "target", wasTarget }, { "days", wasDays }, { "trend", Value(health, "trend") }, { "past", Value(health, "past") } };
        // The arrow compares with last week, which was scored with the reading's own rules, so it's only shown while those are the rules
        now["trend"] = same ? Value(was, "trend") : null; now["past"] = same ? Value(was, "past") : null;
        if (same) now.Remove("base"); else now["base"] = was;
        return now;
    }
    static object Value(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v : null; }

    static string Or(string a, string b) { return a == "" ? b : a; }
}
