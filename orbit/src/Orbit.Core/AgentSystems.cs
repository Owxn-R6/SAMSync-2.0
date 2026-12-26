// Which operating system each device is on, and the newest Snow agent that system can run (25 Dec 2026). An old server can't take the newest agent,
// so ORBIT never asks a customer to install one that won't work. The list of what each one can run is Flexera's own, in agent-lifecycle.json.
// Only short names such as "Windows Server 2019" are kept, never a device's name. The shared Snow Atlas library compiles this file too (backend/SamSyncOrbit.SnowAtlas)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

public static class AgentSystems
{
    public const string Unknown = "Not known";

    // The short name for what Snow Atlas says: "Microsoft Windows Server 2012 R2 Standard" is "Windows Server 2012 R2". Anything it doesn't know is "Other", so nothing odd is ever kept
    public static string Name(string raw)
    {
        string s = (raw ?? "").Trim(); Match m;
        if (s == "") return Unknown;
        if ((m = Find(s, @"windows.*server\D*(20\d\d)(\s*r2)?")).Success) return "Windows Server " + m.Groups[1].Value + (m.Groups[2].Success ? " R2" : "");
        if (Find(s, "windows.*server").Success) return "Windows Server";
        if ((m = Find(s, @"windows\s+(xp|vista|7|8\.1|8|10|11)\b")).Success) { string v = m.Groups[1].Value.ToLowerInvariant(); return "Windows " + (v == "xp" ? "XP" : v == "vista" ? "Vista" : v); }
        if (Find(s, "windows").Success) return "Windows";
        if ((m = Find(s, @"(?:mac\s?os|os\s?x)\D*(\d+)(?:\.(\d+))?")).Success) return "macOS " + m.Groups[1].Value + (m.Groups[1].Value == "10" && m.Groups[2].Success ? "." + m.Groups[2].Value : "");
        if (Find(s, @"mac\s?os|os\s?x").Success) return "macOS";
        if ((m = Find(s, @"\baix\D*(\d+\.\d+)?")).Success) return "AIX" + After(m);
        if (Find(s, @"\bhp-?ux\b").Success) return "HP-UX";
        if ((m = Find(s, @"sunos\s*5\.(\d+)")).Success || (m = Find(s, @"solaris\D*(\d+)?")).Success) return "Solaris" + After(m);
        // Linux: the big number is what decides the agent, except for Ubuntu and SUSE, where the small one matters too
        if ((m = Find(s, @"red\s?hat\D*(\d+)?|\brhel\D*(\d+)?")).Success) return "Red Hat" + After(m);
        if ((m = Find(s, @"centos\D*(\d+)?")).Success) return "CentOS" + After(m);
        if ((m = Find(s, @"oracle\D*linux\D*(\d+)?")).Success) return "Oracle Linux" + After(m);
        if ((m = Find(s, @"debian\D*(\d+)?")).Success) return "Debian" + After(m);
        if ((m = Find(s, @"ubuntu\D*(\d+\.\d+)?")).Success) return "Ubuntu" + After(m);
        if ((m = Find(s, @"(?:suse|\bsles\b)\D*(\d+)(?:\.(\d+)|\s*sp\s*(\d+))?")).Success) return "SUSE " + m.Groups[1].Value + (m.Groups[2].Success ? "." + m.Groups[2].Value : m.Groups[3].Success ? "." + m.Groups[3].Value : "");
        if ((m = Find(s, @"amazon\s*linux\D*(\d+)?")).Success) return "Amazon Linux" + After(m);
        return Find(s, "linux").Success ? "Linux" : "Other";
    }

    // Windows, Windows Server, Mac, Linux, Unix or Other, for the pages to group them by
    public static string Family(string name)
    {
        if (name.StartsWith("Windows Server", StringComparison.Ordinal)) return "Windows Server";
        if (name.StartsWith("Windows", StringComparison.Ordinal)) return "Windows";
        if (name.StartsWith("macOS", StringComparison.Ordinal)) return "Mac";
        if (Find(name, "^(aix|hp-ux|solaris)").Success) return "Unix";
        return name == "Other" || name == Unknown ? "Other" : "Linux";
    }

    // The entry for a system Flexera has stopped making agents for, or null when it can run the newest. "Windows Server 2008" also covers "Windows Server 2008 SP2", and the longest match wins, so R2 has its own
    public static Dictionary<string, object> Older(string name, Dictionary<string, object> life)
    {
        return Json.List(life, "olderSystems").Where(x => Is(name, Json.Str(x, "name")))
            .OrderByDescending(x => Json.Str(x, "name").Length).FirstOrDefault();
    }

    static bool Is(string name, string n) { return name == n || name.StartsWith(n + " ", StringComparison.Ordinal) || name.StartsWith(n + ".", StringComparison.Ordinal); }

    // The newest agent a system can run. "" when Flexera makes none for it, and null when Flexera's lists don't say: a name without a version ("Windows Server"),
    // or a system in neither list, like Red Hat 5 or one that has only just come out. So nobody is told to install a guess
    public static string Best(string name, Dictionary<string, object> life)
    {
        var old = Older(name, life); if (old != null) return Json.Str(old, "agent");
        string newest = Json.Str(life, "latestAgent");
        object l = null; life?.TryGetValue("newestSystems", out l);
        return newest != "" && (l as object[] ?? new object[0]).OfType<string>().Any(n => Is(name, n)) ? newest : null;
    }

    // One line for each system, biggest first, for the pages and the cases: how many devices are on each agent, and where they can get to.
    // counts: system, then agent, then devices, as SnowAtlas.ReadAgents counted them. state gives [current, support] for one agent.
    // at: newest | limit (as new as that system can go) | ending (support has ended or is about to) | current (fine for now) | behind. move: how many should be upgraded
    public static List<Dictionary<string, object>> Lines(Dictionary<string, object> counts, Dictionary<string, object> life, Func<string, string[]> state)
    {
        string newest = Json.Str(life, "latestAgent"); var all = new List<Dictionary<string, object>>();
        foreach (string name in counts.Keys)
        {
            var on = Json.Dict(counts, name); if (on == null) continue;
            string best = Best(name, life); int devices = 0, move = 0; var versions = new List<Dictionary<string, object>>();
            foreach (string key in on.Keys.OrderByDescending(k => Num(Bare(k))))
            {
                int n = Json.Int(on, key) ?? 0; var s = state(key); bool top = best == "" || (best != null && Num(Bare(key)) >= Num(best));
                string at = top ? (best == newest ? "newest" : "limit") : s[1] != "supported" ? "ending" : s[0] == "current" ? "current" : "behind";
                devices += n; if (at == "ending" || at == "behind") move += n;
                versions.Add(new Dictionary<string, object> { { "version", Bare(key) + (Unix(key) ? " (Unix)" : "") }, { "devices", n }, { "at", at }, { "support", s[1] } });
            }
            all.Add(new Dictionary<string, object> { { "name", name }, { "family", Family(name) }, { "devices", devices }, { "best", best }, { "move", move }, { "versions", versions } });
        }
        return all.OrderByDescending(x => (int)x["devices"]).ThenBy(x => (string)x["name"], StringComparer.Ordinal).ToList();
    }
    static bool Unix(string key) { return key.StartsWith("unix ", StringComparison.Ordinal); }
    static string Bare(string key) { return Unix(key) ? key.Substring(5) : key; }
    // As a number, so 7.10 comes after 7.9
    static int Num(string v)
    {
        var p = v.Split('.'); int a, b = 0; int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out a);
        if (p.Length > 1) int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out b);
        return a * 1000 + b;
    }

    static Match Find(string s, string pattern) { return Regex.Match(s, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
    static string After(Match m) { var g = m.Groups.Cast<Group>().Skip(1).FirstOrDefault(x => x.Success); return g == null ? "" : " " + g.Value.ToString(CultureInfo.InvariantCulture); }
}
