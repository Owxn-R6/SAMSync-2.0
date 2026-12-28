// Checks how the Snow Atlas reader copes when Snow Atlas misbehaves. Uses a small pretend server on this PC only, and no real details.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static Program;

static class EngineTests
{
    const int Port = 8799;
    static int slow, stolen;
    static string raw;

    // Snow Atlas reader (SnowAtlas.cs), which the shared connector library runs: its steps, then a reading if the required ones pass
    static Answer Ask(string address)
    {
        using (var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1)))
        using (var atlas = new SnowAtlas(address, "t", "c", "not-a-real-secret", address + "/extender/Extender_version.json", 0, limit.Token, null))
        {
            var steps = atlas.Test(); bool ok = !steps.Any(x => (bool)x["must"] && (string)x["state"] != "ok");
            var a = With("ok", ok, "steps", steps);
            if (ok) try { var snap = atlas.Snapshot("Test", "Test", 7); if (!Json.Dict(snap, "errors").ContainsKey("inventory")) a["health"] = snap; } catch (Exception) { a["ok"] = false; }
            raw = Json.Write(a);
            return new Answer(raw);
        }
    }
    static string FirstStep(Answer a) { var s = a["steps"] as object[]; return s == null ? "" : Json.Str((System.Collections.Generic.Dictionary<string, object>)s[0], "text"); }

    public static void Run()
    {
        Agents();
        Section("When Snow Atlas misbehaves");
        var server = new HttpListener(); string at = "http://localhost:" + Port; server.Prefixes.Add(at + "/"); server.Start();
        Task.Run(() => { while (server.IsListening) { HttpListenerContext c; try { c = server.GetContext(); } catch (Exception) { return; } try { Reply(c); } catch (Exception) { } } });
        var r = Ask(at + "/html"); Check("a page that is not Snow Atlas is recognised", !r.Ok && FirstStep(r).Contains("isn't Snow Atlas"));
        r = Ask(at + "/down"); Check("a server error is reported", !r.Ok && FirstStep(r).Contains("HTTP 503"));
        r = Ask(at + "/redirect"); Check("a redirect is refused, and the key is not sent on", !r.Ok && FirstStep(r).Contains("HTTP 307") && stolen == 0);
        var w = Stopwatch.StartNew(); r = Ask(at + "/busy"); Check("\"slow down\" is waited out, then it carries on", r.Ok && r["health"] != null && w.Elapsed.TotalSeconds >= 2);
        r = Ask(at + "/page"); Check("a maintenance page half-way is not read as health", !r.Ok && r["health"] == null);
        r = Ask(at + "/odd"); Check("odd or empty entries do not break it", r.Ok && r["health"] != null);
        Check("the key is never in an answer", raw != null && !raw.Contains("not-a-real-secret"));
        server.Stop();
        // Port 1 has nobody listening
        r = Ask("http://localhost:1"); Check("nobody answering is reported plainly", !r.Ok && FirstStep(r).StartsWith("Couldn't reach Snow Atlas"));
    }

    // 100 devices on each of four versions: two current, one a step behind (half the points), one old (none). 200 need upgrading
    static void Agents()
    {
        Section("Agent versions");
        var agents = With("26.1", 100, "7.5", 100, "7.4", 100, "7.2", 100); var life = With("lines", new object[] { With("major", 7, "name", "7.x"), With("major", 26, "name", "26.x") });
        var h = TechHealth.Score(With("total", 400, "reporting", 400, "agents", agents), 70, TechHealth.Judge(new[] { agents }), new string[0], life, DateTime.UtcNow);
        var part = Json.List(h, "parts").First(p => Json.Str(p, "key") == "agents"); var old = Json.List(h, "fixes").FirstOrDefault(f => Json.Str(f, "key") == "agents|older");
        Check("every device on an older agent is counted", Json.Str(old, "text").StartsWith("200 devices ") && Json.Str(old, "title").StartsWith("Upgrade 200 devices "));
        Check("one version behind still loses only half the points", Convert.ToDouble(part["got"]) == 6.2);

        Systems();

        // Issue #640: read, with no devices, is said in words and scores as before (not counted)
        var empty = TechHealth.Score(With("total", 0, "reporting", 0, "agents", With(), "platform", "Snow Atlas", "checkedAt", "2026-12-28T06:00:00Z"), 70, TechHealth.Judge(new[] { With() }), new string[0], life, DateTime.UtcNow);
        Check("no devices is said for each device part, with the read date", new[] { "coverage", "arriving", "agents" }.All(k => { var q = Json.List(empty, "parts").First(p => Json.Str(p, "key") == k); return q["got"] == null && Json.Str(q, "note") == "Snow Atlas has no devices for this customer (read 28 Dec 2026)"; }));

        // Issue #422: each Extender carries its RAG for the pages; a switched-off one is red but still left out of the score
        var ago = DateTime.UtcNow.AddHours(-1).ToString("O");
        var ex = TechHealth.Score(With("total", 10, "reporting", 10, "extenders", new object[] { With("name", "A", "status", "Running", "lastHeartbeat", ago), With("name", "B", "status", "Running with warning", "lastHeartbeat", ago), With("name", "C", "disabled", true) }),
            70, TechHealth.Judge(new[] { With() }), new string[0], life, DateTime.UtcNow);
        Check("each Extender has its state: green, amber, and red when switched off", string.Join(",", Json.List(ex, "extenders").Select(e => Json.Str(e, "state"))) == "green,amber,red"
            && Json.Str(Json.List(ex, "parts").First(p => Json.Str(p, "key") == "extenders"), "note") == "1 of 2 not running properly");

        // Issue #24: live scores come from the real readings only. The sample tech-health.json has a Wide World Importers on an 85% target
        // and most of its devices on 26.1, which would have cost a 7.4 customer its agent points
        var now = DateTime.UtcNow;
        var reading = With("id", "Wide World Importers", "name", "Wide World Importers", "total", 100, "reporting", 75, "reportingDays", 7, "errors", With(), "agents", With("7.4", 100));
        var stored = new OrbitEngine(Path.Combine(AppContext.BaseDirectory, "engine")).ScoreStored(new System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, object>> { { "Wide World Importers", reading } }, now)["Wide World Importers"];
        var alone = TechHealth.Score(reading, 70, TechHealth.Judge(new[] { Json.Dict(reading, "agents") }), new string[0], ReadLife(), now);
        Check("a stored reading is scored against the real readings only, never the sample fleet", File.Exists(Path.Combine(AppContext.BaseDirectory, "tech-health.json"))
            && Json.Write(stored) == Json.Write(alone) && Json.Int(stored, "target") == 70 && Convert.ToDouble(Json.List(stored, "parts").First(p => Json.Str(p, "key") == "agents")["got"]) == 10);

        // The points changed on 27 Dec 2026. Days saved before then go onto the new ones once there's a new score to compare them with, so a trend only ever shows what happened at the customer
        Func<object, object, object, object, object, int, Dictionary<string, object>> before = (c, a, e, k, g, s) => With("d", "2026-12-20", "s", s, "p", With("coverage", c, "arriving", a, "extenders", e, "connectors", k, "agents", g));
        var days = new List<Dictionary<string, object>> { before(30, 10, 20, 15, 15, 90), before(30, 10, 20, 0, 15, 75), before(20, 10, 20, 15, 15, 74), before(30, 5, null, 7.5, null, 65), With("d", "2026-11-01", "s", 61), With("d", "2026-12-27", "s", 66, "p", With("coverage", 30), "w", TechHealth.PointsSet) };
        var early = days.Take(5).ToList(); TechHealth.SamePoints(early); Check("until there's a score on the new points, the old ones stay", string.Join(",", early.Select(d => Json.Str(d, "s"))) == "90,75,74,65,61");
        TechHealth.SamePoints(days); string line = string.Join(",", days.Select(d => Json.Str(d, "s"))); Check("then every day is on the new points, still never green under target, and one with no parts is left alone", line == "90,65,74,64,61,66");
        TechHealth.SamePoints(days); Check("and only once", string.Join(",", days.Select(d => Json.Str(d, "s"))) == line && Convert.ToDouble(Json.Dict(days[3], "p")["connectors"]) == 12.5 && Json.Dict(days[3], "p")["agents"] == null);
        Check("a new reading says which points it used", TechHealth.PointsOf(stored) == TechHealth.PointsSet && TechHealth.PointsOf(With("parts", new[] { With("key", "connectors", "max", 15) })) == null);
    }

    // Which operating system each device is on, and that nobody is asked to install an agent it can't run
    static void Systems()
    {
        var names = new[] { "Microsoft Windows Server 2012 R2 Standard", "Microsoft Windows 11 Enterprise", "macOS 15.2", "Mac OS X 10.15.7", "Red Hat Enterprise Linux 9.4", "Ubuntu 22.04.3 LTS", "SUSE Linux Enterprise Server 15 SP2", "IBM AIX 7.1", "Oracle Solaris 11", "Something else", "" };
        Check("each operating system gets its short name", string.Join("|", names.Select(AgentSystems.Name)) == "Windows Server 2012 R2|Windows 11|macOS 15|macOS 10.15|Red Hat 9|Ubuntu 22.04|SUSE 15.2|AIX 7.1|Solaris 11|Other|Not known");
        var life = ReadLife();
        Check("and the newest agent it can run, or none when that isn't known", string.Join("|", new[] { "Windows 11", "Windows Server 2012 R2", "Windows Server 2008", "macOS 10.15", "Red Hat 6", "Ubuntu 22.04", "Ubuntu 22.10", "SUSE 15.2", "AIX 7.1", "Windows Server", "Not known" }.Select(n => AgentSystems.Best(n, life) ?? "?")) == "26.2|7.5||7.3|7.4|26.2|7.4|7.4|8.3|?|?");

        Check("a system Flexera doesn't list isn't told to take the newest agent, and every one it does list is", new[] { "Red Hat 5", "Solaris 9", "AIX 6.1", "SUSE 11.4", "SUSE 15", "Ubuntu 12.04", "Amazon Linux 2018", "Windows Server 2028" }.All(n => AgentSystems.Best(n, life) == null)
            && new[] { "Windows 10", "Windows Server 2016", "macOS 13", "AIX 7.2", "Solaris 10", "Amazon Linux 2", "CentOS 9", "Debian 11", "Oracle Linux 7", "Red Hat 7", "SUSE 12.5", "SUSE 16.0", "Ubuntu 16.04" }.All(n => AgentSystems.Best(n, life) == "26.2"));

        // 60 on Windows 11 are fine, and 20 can go to 26.2. The old server can only have 7.5: 10 are there already, and 10 aren't
        var agents = With("26.2", 60, "7.5", 10, "7.2", 30); var systems = With("Windows 11", With("26.2", 60, "7.2", 20), "Windows Server 2012 R2", With("7.5", 10, "7.2", 10)); var now = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);
        var credit = TechHealth.Judge(new[] { With("26.2", 60, "26.1", 40) }); var snap = With("total", 100, "reporting", 100, "agents", agents, "agentSystems", systems);
        var h = TechHealth.Score(snap, 70, credit, new string[0], life, now); var old = Json.List(h, "fixes").First(f => Json.Str(f, "key") == "agents|older"); var lines = Json.List(h, "agentSystems");
        Check("devices already on the newest agent they can run aren't a job, and each of the others goes to one it can run", Json.Str(old, "text") == "30 devices are on an older (still supported) Snow agent: roll out the newest each can run: 26.2 on 20, 7.5 on 10." && Json.Str(old, "title") == "Upgrade 30 devices to a newer Snow agent");
        Check("each system says where its devices are and where they can get to", string.Join(";", lines.Select(l => Json.Str(l, "name") + " " + Json.Str(l, "best") + " " + l["move"] + " " + string.Join(",", Json.List(l, "versions").Select(v => Json.Str(v, "version") + "=" + Json.Str(v, "at"))))) == "Windows 11 26.2 20 26.2=newest,7.2=behind;Windows Server 2012 R2 7.5 10 7.5=limit,7.2=behind");
        snap.Remove("agentSystems"); Check("the operating systems never change the score", Json.Int(h, "score") == Json.Int(TechHealth.Score(snap, 70, credit, new string[0], life, now), "score"));

        // Flexera's own list of releases: 2.7 is three behind 26.2, whatever anybody else is on
        var ext = TechHealth.Score(With("total", 10, "reporting", 10, "latestExtender", "26.2.0", "extenders", new object[] { With("name", "A", "status", "Running", "release", "2.7.0", "lastHeartbeat", now.AddHours(-1).ToString("O")) }), 70, credit, new string[0], life, now);
        Check("an Extender's gap counts every release Flexera made, not only the ones customers are on", Json.Str(Json.List(ext, "fixes").First(f => Json.Str(f, "key") == "extender-release|A"), "text").Contains("3 releases behind 26.2.0"));
        Check("and the Extender carries that gap, so every page counts it the same way", Json.Int(Json.List(ext, "extenders").First(e => Json.Str(e, "name") == "A"), "behind") == 3);
    }

    static System.Collections.Generic.Dictionary<string, object> ReadLife()
    {
        return (System.Collections.Generic.Dictionary<string, object>)Json.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "engine", "agent-lifecycle.json"), Encoding.UTF8));
    }

    static void Reply(HttpListenerContext c)
    {
        string path = c.Request.Url.AbsolutePath, mode = path.Split('/')[1], rest = path.Substring(mode.Length + 1), body = "{\"items\":[]}"; int code = 200;
        bool computers = rest.EndsWith("/computers");
        if (mode == "thief") stolen++;
        else if (rest.StartsWith("/extender/")) body = "{\"version\":\"5.20.1\"}";
        else if (rest == "/idp/api/connect/token")
        {
            body = mode == "html" ? "<html>Welcome to the office wifi</html>" : "{\"access_token\":\"t\",\"expires_in\":3600}";
            if (mode == "down") code = 503;
            if (mode == "redirect") { code = 307; c.Response.RedirectLocation = "http://localhost:" + Port + "/thief/"; }
        }
        else if (mode == "busy" && computers && slow++ < 2) { code = 429; c.Response.Headers["Retry-After"] = "1"; }
        else if (mode == "page" && computers) body = "<html>Maintenance</html>";
        else if (computers) body = "{\"items\":[{\"lastScanDate\":\"2026-12-12T08:00:00Z\",\"clientVersion\":\"26.1.0\",\"operatingSystem\":\"Windows\"}],\"pagination\":{\"total_items\":10}}";
        else if (mode == "odd") body = "[null,{\"applicationType\":\"extender\"},{\"name\":null,\"status\":null},7]";
        byte[] b = Encoding.UTF8.GetBytes(body); c.Response.StatusCode = code; c.Response.ContentType = "application/json"; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close();
    }
}
