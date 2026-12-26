// The words in a case ORBIT raises by itself (OrbitStore.RaiseNew). They're the same as in a case somebody raises on the page, except for the last line, which says who raised it.
// KEEP IN STEP: caseSays, caseDraft, KIND and the dates in web/northstar/teams/sam-technical/raise-case.js. tests/case-words.json has made-up problems and the exact words for each,
// and both sides are checked against it (raise-case.test.js and AutoRaiseTests.cs). Change the page first, then this.
// CAREFUL: customers read the subject and the message. They're never told how they score, or that there is a score: no points, band or target (Rob, 23 Dec 2026)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

public static class CaseWords
{
    // The category each kind of problem gets in ServiceNow
    static readonly Dictionary<string, string> Kind = new Dictionary<string, string> { { "extender", "Snow Atlas · Extender" }, { "extender-release", "Snow Atlas · Extender upgrade" }, { "connector", "Snow Atlas · Connector" }, { "agents", "Snow Atlas · Agent upgrade" },
        { "coverage", "Snow Atlas · Inventory coverage" }, { "arriving", "Snow Atlas · Data arriving" }, { "housekeeping", "Snow Atlas · Housekeeping" } };
    // As browsers write them in British English, so September is Sept
    static readonly string[] Months = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sept", "Oct", "Nov", "Dec" };

    // What to say about one problem. Facts are [label, value], and one ORBIT doesn't have is "" and left out. Ours are only for our own notes
    class Says { public string Subject, Wrong, Doing, Need; public List<string[]> Facts = new List<string[]>(), Ours = new List<string[]>(); }

    // The whole case, as the page would send it (sendCase in raise-case.js). x: their reading. f: the problem in it. contact: "" when there's nobody to name
    public static Dictionary<string, object> Draft(string customer, Dictionary<string, object> x, Dictionary<string, object> f, string contact, DateTime utc)
    {
        string key = Json.Str(f, "key"), level = Json.Str(f, "level"), category, from = Json.Str(x, "platform"), read = Day(Time(Json.Str(x, "checkedAt"))), hello = (contact ?? "").Trim(); var s = Say(x, key, Json.Str(f, "text"));
        Func<IEnumerable<string[]>, List<string[]>> has = l => l.Where(v => v[1] != "").ToList(); Func<IEnumerable<string[]>, string, string> list = (l, dot) => string.Join("\n", l.Select(v => dot + v[0] + ": " + v[1]));
        var facts = has(s.Facts); var ours = facts.Concat(has(s.Ours)).ToList();
        var message = new List<string> { hello == "" ? "Hello," : "Hi " + Regex.Split(hello, @"\s+")[0] + ",", s.Wrong };
        if (facts.Count > 0) message.Add("What we can see\n" + list(facts, "- "));
        message.Add("What we'll do\n" + s.Doing); message.Add("What we need from you\n" + s.Need); message.Add("Raised automatically by ORBIT for SAM Technical, Softcat.");
        return new Dictionary<string, object> { { "title", s.Subject + " – " + customer }, { "kind", Kind.TryGetValue(key.Split('|')[0], out category) ? category : "Snow Atlas" }, { "priority", level == "red" ? "2 - High" : level == "amber" ? "3 - Moderate" : "4 - Low" },
            { "contact", contact ?? "" }, { "msg", string.Join("\n\n", message) },
            { "notes", Json.Str(f, "text") + "\n\n" + (ours.Count > 0 ? list(ours, "") + "\n\n" : "") + "Read from " + (from == "" ? "Snow Atlas" : from) + (read == "" ? "" : " on " + read) + ".\nRaised automatically by ORBIT for SAM Technical on " + Day(utc) + "." } };
    }

    // ------------------------------------------------------------ the words for each kind of problem, in the same order as caseSays
    static Says Say(Dictionary<string, object> x, string key, string text)
    {
        string kind = key.Split('|')[0], item = key.Length > kind.Length ? key.Substring(kind.Length + 1) : "";
        if (kind == "extender" || kind == "extender-release")
        {
            var e = Json.List(x, "extenders").FirstOrDefault(v => Json.Str(v, "name") == item) ?? new Dictionary<string, object>();
            string status = Said(e, "status"), release = Said(e, "release"), latest = Said(x, "latestExtender"); DateTime? beat = Time(Json.Str(e, "lastHeartbeat"));
            var facts = Facts("Extender", item, "Status", status, "Last heartbeat", Day(beat), "Release it's on", release, "Latest release", latest);
            if (kind == "extender-release") return new Says { Facts = facts, Subject = "Snow Extender " + item + " needs upgrading" + (latest == "" ? "" : " to " + latest),
                Wrong = "Your Snow Extender " + item + " is on " + (release == "" ? "an older release" : "release " + release) + (latest == "" ? "" : ", and the latest is " + latest) + ".",
                Doing = "We'll plan the upgrade with you, then check your inventory is still coming through.", Need = "Please tell us a day that suits, and who looks after the server it runs on." };
            // The same order as TechHealth.cs: stopped or silent for a day is worse than a warning
            bool quiet = beat == null || ((Time(Json.Str(x, "checkedAt")) ?? DateTime.UtcNow) - beat.Value).TotalDays > 1, stopped = Has(status, "error|stopped"), warns = Has(status, "warning");
            return new Says { Facts = facts, Subject = "Snow Extender " + item + " " + (stopped ? "has stopped" : quiet ? "isn't in touch" : warns ? "is running with a warning" : "isn't fully running"),
                Wrong = "Your Snow Extender " + item + " " + (stopped ? "has stopped" : quiet ? "isn't in touch with Snow Atlas" : warns ? "is running, but with a warning" : "isn't fully running") + ". Until that's sorted, some of your inventory may not reach Snow Atlas.",
                Doing = "We'll go through its log with you, find " + (stopped || quiet ? "out why" : "what's causing it") + " and make sure your inventory is coming through.",
                Need = "Please check the server it runs on is switched on and the Snow Extender service is running." + (stopped || quiet ? " If it isn't, start it again and let us know." : "") };
        }
        if (kind == "connector")
        {
            var k = Json.List(x, "connectors").FirstOrDefault(v => Json.Str(v, "name") == item) ?? new Dictionary<string, object>();
            string settings = Said(k, "settings"), sync = Said(k, "sync"), last = Day(Time(Json.Str(k, "lastSync"))); bool hosted = Json.Str(k, "kind") == "Container", failed = Has(settings + " " + sync, "fail");
            string how = hosted ? "isn't running properly" : failed ? "has stopped collecting data" : last != "" ? "hasn't collected new data since " + last : "hasn't collected any data yet";
            return new Says { Facts = Facts("Connector", item, "What it says", Said(k, "message"), "Settings check", settings, "Sync", sync, "Last sync", last), Ours = Facts("Type", Said(k, "type")),
                Subject = "Snow Atlas connector " + item + " " + (hosted || failed ? how : "isn't collecting new data"), Wrong = "Your " + item + " connector in Snow Atlas " + how + ". Until that's sorted, what you see for it will be out of date.",
                Doing = "Once you've checked it, we'll run it again and make sure your data is coming through.",
                Need = hosted ? "Please check it's still running where you host it, and tell us if anything has changed there." : failed ? "Please check the account and secret it signs in with. They may have expired or lost a permission. If it's easier, we can go through it together." : "Please check nothing has changed on the system it reads from, such as its address, account or permissions." };
        }
        if (kind == "agents")
        {
            // Without the operating systems, the agent to install is only in the problem's own words
            bool older = item == "older", unix = item.Contains("Unix"); int? line = Whole(item); Dictionary<string, int> moving; var go = AgentsTo(x, item, out moving); bool plan = go != null; if (!plan) go = new List<KeyValuePair<string, int>>();
            string to = plan ? (go.Count == 1 ? go[0].Key : "") : Regex.Match(text, @"(?:upgrade them to|roll out) ([0-9][0-9.]*[0-9])", RegexOptions.IgnoreCase).Groups[1].Value;
            // Devices already on the newest agent they can run aren't behind, so they're not in the case
            var rows = Json.List(x, "agentVersions").Select(v => { if (!older || !plan) return v; int left; moving.TryGetValue(Json.Str(v, "version"), out left); return new Dictionary<string, object>(v) { ["devices"] = left }; }).Where(v => { if (older && plan && Json.Int(v, "devices") == 0) return false; string name = Json.Str(v, "version"); int? major = Whole(name); bool ok = Json.Str(v, "support") == "supported";
                return older ? ok && Json.Str(v, "current") != "current" : !ok && name.Contains("Unix") == unix && (item.StartsWith('5') ? major <= 5 : major != null && major == line); }).ToList();
            int all = rows.Sum(v => Json.Int(v, "devices") ?? 0); if (all == 0) int.TryParse(Regex.Match(text, "^[0-9,]+").Value.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out all);
            bool over = rows.Any(v => Json.Str(v, "support") == "unsupported"); string some = text.Contains("sampled") ? "the devices we looked at" : "your devices", agent = to == "" ? "" : "Snow agent " + to;
            // rest: devices with no newer agent for their system, or whose system Snow Atlas didn't name
            int rest = plan ? all - go.Sum(g => g.Value) : 0; bool split = go.Count > 1 || (go.Count == 1 && rest > 0); var each = go.Select((g, i) => (i == 0 ? "Snow agent " : "") + g.Key + " on " + Many(g.Value, "device")).ToList();
            string say = split ? "Please install " + (each.Count > 1 ? string.Join(", ", each.Take(each.Count - 1)) + " and " + each[each.Count - 1] : each[0]) + "." + (go.Any(g => g.Key != Json.Str(x, "latestAgent")) ? " Some of your operating systems are too old for the newest one." : "") + (rest > 0 ? " We'll check which agent the other " + Words.Number(rest) + " can run." : "") + " Or tell us when suits and we'll plan it with you."
                : plan && go.Count == 0 ? "Please tell us which operating system " + (all == 1 ? "this device is" : "these devices are") + " on, so we can check which Snow agent " + (all == 1 ? "it" : "they") + " can run." : "";
            var facts = rows.Select(v => new[] { "Agent " + Json.Str(v, "version"), Many(Json.Int(v, "devices") ?? 0, "device") }).ToList();
            if (!older && rows.Count > 0) facts.AddRange(Facts("Support", new Regex(@" \(in [0-9]+ days?\)").Replace(Said(rows[0], "supportLabel"), "", 1)));
            facts.AddRange(Facts("Agent to install", split ? string.Join(", ", go.Select(g => g.Key + " on " + Words.Number(g.Value))) : agent));
            return new Says { Facts = facts, Subject = Many(all, "device") + " need" + (all == 1 ? "s" : "") + " " + (to == "" || split ? "a newer Snow agent" : agent),
                Wrong = Words.Number(all) + " of " + some + " " + (all == 1 ? "is" : "are") + " on " + (older ? "an older Snow agent. It's still supported, but there's a newer one" : "Snow agent " + item + ", which Flexera " + (over ? "no longer supports" : "is about to stop supporting")) + ".",
                Doing = "We'll send you the list of devices, help you plan it and check each one is reporting afterwards.",
                Need = say != "" ? say : "Please install " + (to == "" ? "the latest Snow agent" : agent) + " on " + (all == 1 ? "this device" : "these devices") + ", or tell us when suits and we'll plan it with you." };
        }
        if (kind == "coverage")
        {
            int all = Json.Int(x, "devices") ?? 0, seen = Json.Int(x, "reporting") ?? 0, gone = Math.Max(0, all - seen), days = Json.Int(x, "days") ?? 0, target = Json.Int(x, "target") ?? 0; if (days == 0) days = 7;
            string not = gone == 1 ? "hasn't" : "haven't";
            return new Says { Facts = all == 0 ? new List<string[]>() : Facts("Active devices", Words.Number(all), "Heard from in the last " + days + " days", Words.Number(seen) + " (" + (int)Math.Floor(100.0 * seen / all) + "%)", "Not heard from", Words.Number(gone)), Ours = Facts("Our target", target == 0 ? "" : target + "%"),
                Subject = (all == 0 ? "Some devices" : Many(gone, "device")) + " " + not + " sent inventory in the last " + days + " days",
                Wrong = (all == 0 ? "Some of your devices" : Words.Number(gone) + " of your " + Words.Number(all) + " active devices") + " " + not + " sent any inventory in the last " + days + " days, so your figures may be missing software that's in use.",
                Doing = "We'll send you the list of devices and work through it with you.", Need = "Please check these devices are still in use, and that the Snow agent is installed and running on them." };
        }
        if (kind == "arriving")
        {
            string since = Regex.Match(text, "^No new scans for (.+?):").Groups[1].Value;
            return new Says { Facts = Facts("Nothing new for", since).Concat(Json.List(x, "extenders").Where(e => !Json.Bool(e, "disabled")).Take(5).Select(e => { string beat = Day(Time(Json.Str(e, "lastHeartbeat"))); return new[] { "Extender " + Json.Str(e, "name"), string.Join(", ", new[] { Said(e, "status"), beat == "" ? "" : "last heartbeat " + beat }.Where(v => v != "")) }; })).ToList(),
                Subject = "No new inventory has arrived" + (since == "" ? "" : " for " + since), Wrong = "No new inventory has reached Snow Atlas" + (since == "" ? " recently" : " for " + since) + ", so your figures aren't up to date.",
                Doing = "We'll check the Extenders and agents from our side and find where it stops.", Need = "Please check the servers your Extenders run on are switched on and can reach the internet." };
        }
        if (kind == "housekeeping")
        {
            int old = Json.Int(x, "old90") ?? 0; string many = old == 0 ? "" : Many(old, "device"), some = old == 0 ? "Some devices" : many;
            return new Says { Facts = Facts("Not seen for over 90 days", many), Subject = some + " not seen for over 90 days", Wrong = some + " " + (old == 1 ? "hasn't" : "haven't") + " been seen for over 90 days, but " + (old == 1 ? "is" : "are") + " still in your Snow Atlas.",
                Doing = "Once you've confirmed, we'll archive them so your figures stay accurate.", Need = "We'll send you the list. Please tell us if any of them are still in use." };
        }
        return new Says { Subject = "Something in your Snow Atlas needs a look", Wrong = "We found something in your Snow Atlas that needs a look.", Doing = "We'll look into it and tell you what we find.", Need = "Nothing yet. We'll let you know if that changes." };
    }

    // Which agent each device in a problem should go to, biggest first, because an old operating system can't run the newest one. moving: how many on each version need to move.
    // null when the reading doesn't say which system each device is on. KEEP IN STEP: agentsTo in raise-case.js
    static List<KeyValuePair<string, int>> AgentsTo(Dictionary<string, object> x, string item, out Dictionary<string, int> moving)
    {
        moving = new Dictionary<string, int>(); var systems = Json.List(x, "agentSystems"); if (systems.Count == 0) return null;
        var go = new List<KeyValuePair<string, int>>(); bool unix = item.Contains("Unix"); int? line = Whole(item);
        foreach (var s in systems)
            foreach (var v in Json.List(s, "versions"))
            {
                string name = Json.Str(v, "version"), at = Json.Str(v, "at"), best = Json.Str(s, "best"); int? major = Whole(name); int devices = Json.Int(v, "devices") ?? 0, had;
                if (!(item == "older" ? at == "behind" : at == "ending" && name.Contains("Unix") == unix && (item.StartsWith('5') ? major <= 5 : major != null && major == line))) continue;
                moving.TryGetValue(name, out had); moving[name] = had + devices; if (best == "") continue;
                int i = go.FindIndex(g => g.Key == best); if (i < 0) go.Add(new KeyValuePair<string, int>(best, devices)); else go[i] = new KeyValuePair<string, int>(best, go[i].Value + devices);
            }
        return go.OrderByDescending(g => g.Value).ToList();
    }

    // ------------------------------------------------------------ small helpers
    static List<string[]> Facts(params string[] pairs) { return pairs.Where((_, i) => i % 2 == 0).Select((label, i) => new[] { label, pairs[2 * i + 1] }).ToList(); }
    static string Many(int n, string what) { return Words.Number(n) + " " + what + (n == 1 ? "" : "s"); }
    static bool Has(string text, string pattern) { return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase); }
    // The number at the start: 6 for "6.x", or null
    static int? Whole(string s) { int n; return int.TryParse(Regex.Match(s, "^[0-9]+").Value, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : (int?)null; }
    // What Snow Atlas says, or "" for anything that isn't words. It can say "Unknown" itself
    static string Said(Dictionary<string, object> d, string k)
    {
        object v; string s = (d.TryGetValue(k, out v) ? v as string ?? "" : "").Trim(); if (s.EndsWith('.')) s = s.Substring(0, s.Length - 1);
        return Has(s, @"^(unknown|n/?a|none|null|\?+|[-–—]+)\z") ? "" : s;
    }
    // A time from a reading. One with no zone is UTC. Null when there isn't one
    static DateTime? Time(string s)
    {
        DateTimeOffset t;
        return Regex.IsMatch(s, "^[0-9]{4}-[0-9]{2}-[0-9]{2}") && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out t) ? t.UtcDateTime : (DateTime?)null;
    }
    // Written as a UK date, never "3 days ago", because the customer may read it next week
    static string Day(DateTime? utc)
    {
        if (utc == null) return ""; var t = TimeZoneInfo.ConvertTimeFromUtc(utc.Value, OrbitStore.Uk);
        return t.Day + " " + Months[t.Month - 1] + " " + t.Year.ToString(CultureInfo.InvariantCulture) + ", " + t.ToString("HH:mm", CultureInfo.InvariantCulture);
    }
}
