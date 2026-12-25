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
        return Json.List(life, "olderSystems").Where(x => { string n = Json.Str(x, "name"); return name == n || name.StartsWith(n + " ", StringComparison.Ordinal) || name.StartsWith(n + ".", StringComparison.Ordinal); })
            .OrderByDescending(x => Json.Str(x, "name").Length).FirstOrDefault();
    }

    static Match Find(string s, string pattern) { return Regex.Match(s, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
    static string After(Match m) { var g = m.Groups.Cast<Group>().Skip(1).FirstOrDefault(x => x.Success); return g == null ? "" : " " + g.Value.ToString(CultureInfo.InvariantCulture); }
}
