// Checks the security and saving rules in OrbitStore.cs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static Program;

static class StoreTests
{
    static OrbitStore store;
    static readonly string engineFolder = Path.Combine(AppContext.BaseDirectory, "engine"), samples = Path.Combine(engineFolder, "customers.demo.json"), fleet = Path.Combine(AppContext.BaseDirectory, "tech-health.json");
    static readonly string pw = NewPass(), pw2 = NewPass(), pw3 = NewPass();

    static string NewPass() { return "T-" + Guid.NewGuid().ToString("N").Substring(0, 16); }
    static string raw;
    static Answer Ask(params object[] pairs) { return Ask(With(pairs)); }
    static Answer Ask(Dictionary<string, object> q) { raw = store.Handle(Json.Write(q)); return new Answer(raw); }
    static string[] List(params string[] l) { return l; }
    static string FiveWrong(string user) { return string.Join(",", Enumerable.Range(0, 5).Select(i => Ask("op", "login", "user", user, "pass", "wrong wrong").Code)); }

    public static void Run() { People(); Console(); Connections(); Morning(); Stored(); OneScore(); Past(); Looks(); Packs(); Cases(); }

    // Stands in for the shared database: keeps the work in memory, and the log lines that came with it
    class Shared : ISavedWork
    {
        public string Kept; public bool Fail; public readonly List<Done> Lines = new List<Done>();
        public bool KeepsLog { get { return true; } }
        public List<string> Read() { return Kept == null ? new List<string>() : new List<string> { Kept }; }
        public void Write(string json, IList<Done> done = null) { if (Fail) throw new IOException(); Kept = json; Lines.AddRange(done); }
    }

    // Cases raised in ServiceNow and followed to the end (RaiseCase and FollowCases in OrbitStore.cs), against the practice one
    static void Cases()
    {
        Section("Raising cases, and following them until the problem has gone");
        string file = Path.Combine(engineFolder, "fake-servicenow", "cases.json"); DateTime at = DateTime.UtcNow;
        var work = new Shared(); MadeUpServiceNow sn = null; OrbitStore s = null; string eves = "", olis = "", anns = "";
        Func<string, string, string, Visitor> who = (n, role, team) => new Visitor { Id = "samsync:" + n, Email = n + "@x.example", Name = n, Role = role, Team = team };
        Visitor eve = who("eve", "Consultant", "SAM Technical"), oli = who("oli", "Admin", "Delivery"), ann = who("ann", "ReadOnly", "SAM Technical");
        Func<Visitor, object[], Answer> ask = (v, q) => { raw = s.Handle(Json.Write(With(q)), v); return new Answer(raw); };
        // Opens ORBIT again on the same saved work, with a ServiceNow that remembers nothing, as after a restart
        Action open = () => { var desk = ServiceNow.Practice(engineFolder); sn = desk.IsPractice; sn.Clock = () => at; s = new OrbitStore(work, null, null, null, "samsync") { Cases = desk };
            eves = ask(eve, new object[] { "op", "enter" }).Text("token"); olis = ask(oli, new object[] { "op", "enter" }).Text("token"); anns = ask(ann, new object[] { "op", "enter" }).Text("token"); };
        open();
        Func<string, string, Dictionary<string, object>> form = (name, issue) => With("op", "case.raise", "token", eves, "key", name, "issue", issue, "title", "It broke", "kind", "Snow Atlas", "priority", "2 - High", "group", "SAM Technical", "assign", "eve", "contact", "Sarah Jones", "msg", "Hi Sarah,\n\nIt broke.", "notes", "Details");
        Func<Dictionary<string, object>, Visitor, Answer> send = (q, v) => { raw = s.Handle(Json.Write(q), v); return new Answer(raw); };
        Func<string, string, Answer> raise = (name, issue) => send(form(name, issue), eve);
        Func<string, string, Dictionary<string, object>> kept = (name, issue) => Json.Dict(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "raised"), name), issue);
        // Puts a reading in the saved work, as the 7am one would. connectors: null when that part couldn't be read
        Action<string, DateTime, object, int, string[]> reading = (name, when, connectors, reporting, keys) => { var db = (Dictionary<string, object>)Json.Read(work.Kept); var data = Json.Dict(db, "data"); if (!data.ContainsKey("health")) data["health"] = With();
            Json.Dict(data, "health")[name] = With("checkedAt", when.ToString("o"), "devices", 100, "reporting", reporting, "days", 7, "target", 70, "seen", With("7", reporting, "14", 90), "parts", new[] { With("key", "connectors", "got", connectors), With("key", "coverage", "got", 30) }, "fixes", keys.Select(k => With("key", k)).ToArray());
            work.Kept = Json.Write(db); open(); };
        const string crm = "connector|CRM";

        var bad = form("Contoso Ltd", crm); bad["token"] = olis; var look = form("Contoso Ltd", crm); look["token"] = anns;
        Check("only SAM Technical can raise one, not even another team's admin or somebody who can only look", send(bad, oli).Code == "denied" && send(look, ann).Code == "denied" && send(form("Contoso Ltd", crm), oli).Code == "signin" && sn.Made == 0);
        Func<string, object, bool> refused = (k, v) => { var q = form("Contoso Ltd", crm); q[k] = v; return send(q, eve).Code == "bad"; };
        Check("a form that isn't right is refused before anything is sent", refused("priority", "9 - Whatever") && refused("group", "Everyone") && refused("title", "  ") && refused("msg", "") && refused("issue", "<script>") && refused("issue", "connector|") && refused("key", "") && sn.Made == 0);
        Check("a customer ORBIT has no ServiceNow account for is refused", raise("Nobody Ltd", crm).Code == "account" && sn.Made == 0);
        var a = raise("Contoso Ltd", crm); string first = a.Text("case", "number");
        Check("a case is raised and kept with ServiceNow's own number", a.Ok && Regex.IsMatch(first, "^CS[0-9]{7}$") && a.Text("case", "state") == "New" && a.Yes("practice") && !a.Yes("linked") && Json.Str(kept("Contoso Ltd", crm), "by") == "eve" && sn.Made == 1);
        Check("and logged, with the customer", work.Lines.Any(l => l.Action == "CaseRaised" && l.Customer == "Contoso Ltd" && l.Who == "samsync:eve" && l.What.Contains(first)));
        Check("the same problem can't be raised twice", raise("Contoso Ltd", crm).Code == "taken" && sn.Made == 1);
        Check("another of their problems can", raise("Contoso Ltd", "agents|6.x").Ok && Json.Str(kept("Contoso Ltd", crm), "number") == first);
        sn.LoseAnswer = true; a = raise("Litware Inc", "connector|A^active=false^^B"); sn.LoseAnswer = false; int made = sn.Made;
        Check("if ServiceNow's answer is lost, nothing is kept", a.Code == "servicenow" && kept("Litware Inc", "connector|A^active=false^^B") == null && made == 3);
        a = raise("Litware Inc", "connector|A^active=false^^B"); Check("and trying again finds that case instead of making a second", a.Ok && a.Yes("linked") && sn.Made == made);
        a = raise("Contoso Ltd", "connector|Azure (Production)"); Check("one somebody raised by hand is linked too", a.Yes("linked") && a.Text("case", "number") == "CS0019252" && sn.Made == made);
        foreach (int code in new[] { 401, 403, 429, 500 }) { sn.Broken = code; a = raise("Fabrikam Inc", crm); Check("ServiceNow saying " + code + " is explained, and nothing is kept", a.Code == "servicenow" && a.Text("error").StartsWith("ServiceNow") && kept("Fabrikam Inc", crm) == null); }
        Check("when ServiceNow can't be asked, the cases stay as they were", s.FollowCases(at) == 0 && Json.Str(kept("Contoso Ltd", crm), "state") == "New"); sn.Broken = 0;

        at = at.AddHours(2); int n = s.FollowCases(at);
        Check("ORBIT follows how each one is getting on", n == 3 && Json.Str(kept("Contoso Ltd", crm), "state") == "Work in Progress" && s.FollowCases(at) == 0);
        open(); at = at.AddDays(3); n = s.FollowCases(at);
        Check("still followed after ORBIT restarts, until it closes", n == 3 && Json.Str(kept("Contoso Ltd", crm), "state") == "Closed" && Json.Str(kept("Contoso Ltd", crm), "check") == "waiting" && work.Lines.Any(l => l.Action == "CaseClosed" && l.Customer == "Contoso Ltd"));
        Check("a closed case waits for a reading before it can be raised again", raise("Contoso Ltd", crm).Code == "taken");
        reading("Contoso Ltd", at.AddDays(-2.5), 5, 80, new[] { crm }); s.FollowCases(at);
        Check("a reading from before it closed says nothing", Json.Str(kept("Contoso Ltd", crm), "check") == "waiting");
        reading("Contoso Ltd", at.AddHours(1), null, 80, new string[0]); s.FollowCases(at);
        Check("nor does one that couldn't read that part", Json.Str(kept("Contoso Ltd", crm), "check") == "waiting");
        reading("Contoso Ltd", at.AddHours(2), 5, 80, new[] { crm }); s.FollowCases(at);
        Check("closed with the problem still there is called out", Json.Str(kept("Contoso Ltd", crm), "check") == "still" && work.Lines.Any(l => l.Action == "CaseChecked" && l.What.Contains("still there")));
        at = DateTime.UtcNow.AddMinutes(1); a = raise("Contoso Ltd", crm);
        Check("and can be raised again, keeping the first one's number", a.Ok && a.Text("case", "number") != first && a.Joined("case", "before") == first && Json.Str(kept("Contoso Ltd", crm), "closedAt") == "");
        reading("Contoso Ltd", at.AddHours(1), 15, 80, new string[0]); s.FollowCases(at.AddHours(1));
        Check("a problem that goes while its case is open is pointed out", Json.Bool(kept("Contoso Ltd", crm), "gone"));
        Check("and nobody can raise a problem that isn't there", raise("Contoso Ltd", "connector|Gone").Code == "gone");
        at = at.AddDays(3); reading("Contoso Ltd", at.AddHours(1), 15, 80, new string[0]); s.FollowCases(at); s.FollowCases(at);
        Check("closed and the problem gone means it's fixed", Json.Str(kept("Contoso Ltd", crm), "check") == "fixed" && !kept("Contoso Ltd", crm).ContainsKey("gone"));
        reading("Contoso Ltd", at.AddDays(1), 5, 80, new[] { crm }); n = s.FollowCases(at);
        Check("if it comes back later that's a new problem, with a new case", n == 0 && Json.Str(kept("Contoso Ltd", crm), "check") == "fixed" && raise("Contoso Ltd", crm).Ok);

        // Their own target decides whether too few devices are reporting, whatever the reading thought
        reading("Contoso Ltd", at.AddDays(1), 5, 80, new string[0]); Check("80% reporting is fine against 70%", raise("Contoso Ltd", "coverage|inventory").Code == "gone");
        ask(eve, new object[] { "op", "save", "token", eves, "store", "rules", "key", "Contoso Ltd", "value", With("target", 85, "days", 7) }); Check("but not for a customer whose own target is 85%", raise("Contoso Ltd", "coverage|inventory").Ok);

        var missing = (Dictionary<string, object>)Json.Read(work.Kept); Json.Dict(Json.Dict(Json.Dict(Json.Dict(missing, "data"), "raised"), "Contoso Ltd"), "coverage|inventory")["id"] = new string('1', 32); work.Kept = Json.Write(missing); open();
        s.FollowCases(at); s.FollowCases(at); bool patient = Json.Str(kept("Contoso Ltd", "coverage|inventory"), "closedAt") == ""; s.FollowCases(at);
        Check("a case that disappears from ServiceNow is let go after three looks, not one", patient && Json.Str(kept("Contoso Ltd", "coverage|inventory"), "state") == "Not in ServiceNow");

        var duj = form("site:SPE site 2", "duj"); duj["msg"] = ""; a = send(duj, eve);
        Check("a shared server's case is ours, with no message to a customer", a.Ok && sn.OurAccount != "" && send(form("site:SPE site 2", crm), eve).Code == "bad");
        work.Fail = true; a = raise("Adventure Works", crm); work.Fail = false; made = sn.Made; Check("a case that couldn't be saved here is found again next time", a.Code == "disk" && raise("Adventure Works", crm).Yes("linked") && sn.Made == made);
        s.Cases = null; Check("with nowhere to raise them, the pages are told and the service says no", !ask(eve, new object[] { "op", "sync", "token", eves }).Yes("me", "raise") && raise("Tailspin Toys", crm).Code == "denied" && s.FollowCases(at) == 0);
        Func<string, MadeUpServiceNow, bool> no = (where, practice) => { try { new ServiceNow(where, () => "x", practice); return false; } catch (InvalidOperationException) { return true; } catch (ArgumentException) { return true; } };
        Check("ORBIT can't be pointed at a real ServiceNow yet, nor the practice one at anywhere else", no("https://softcat.service-now.com", null) && no("https://evil.example", null) && no("https://softcat.service-now.com", new MadeUpServiceNow(file)));
    }

    // Review packs (ReviewPack.cs)
    static void Packs()
    {
        Section("Review packs");
        var work = new Shared(); var s = new OrbitStore(work, null, null, null, "samsync");
        Func<string, string, Visitor> who = (n, role) => new Visitor { Id = "samsync:" + n, Email = n + "@x.example", Name = n, Role = role, Team = "Delivery" };
        Visitor ann = who("ann", "Consultant"), eve = who("eve", "ReadOnly");
        Func<Visitor, object[], Answer> ask = (v, q) => { raw = s.Handle(Json.Write(With(q)), v); return new Answer(raw); };
        string anns = ask(ann, new object[] { "op", "enter" }).Text("token"), eves = ask(eve, new object[] { "op", "enter" }).Text("token");
        Func<Dictionary<string, object>> good = () => With("score", 72, "to", 90, "target", 70, "parts", new[] { With("name", "Connectors", "note", "2 of 3 not working fully", "now", 33, "then", 100) },
            "plan", new[] { With("key", "connector|A", "part", "connectors", "what", "Fix the <b>A</b> connector", "why", "Brings its data back", "at", 83) }, "facts", new[] { With("label", "Connectors to fix", "now", "2", "then", "0") }, "by", "Somebody Else", "at", "2001-01-01");
        Func<Visitor, string, object, Answer> save = (v, t, p) => ask(v, new object[] { "op", "pack.save", "token", t, "key", "X <i>Ltd", "pack", p });
        Func<List<Dictionary<string, object>>> kept = () => Json.List(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "packs"), "X <i>Ltd");

        Check("somebody who can only look can't make one", save(eve, eves, good()).Code == "denied" && save(ann, "x", good()).Code == "signin");
        var a = save(ann, anns, good()); string html = a.Text("html");
        Check("a pack is kept, and says who really made it and when", a.Ok && kept().Count == 1 && Json.Str(kept()[0], "by") == "ann" && !Json.Str(kept()[0], "at").StartsWith("2001"));
        Check("nothing typed can run in the document", html.Contains("X &lt;i&gt;Ltd") && html.Contains("Fix the &lt;b&gt;A&lt;/b&gt; connector") && !html.Contains("<b>A</b>") && !html.Contains("<script"));
        Check("it has where they are, the plan, and where they could be", html.Contains("are now</h2>") && html.Contains("With Softcat's help") && html.Contains("could be</h2>") && !html.Contains("Since the last review"));
        var paper = work.Lines.Last(x => x.Action == "PackSaved").Paper;
        Check("a copy goes with it for SAMSync's documents", paper != null && paper.Version == 1 && paper.Html.StartsWith("<!DOCTYPE html>") && paper.Id.ToString() == Json.Str(kept()[0], "id") && !a.Yes("filed"));
        string first = Json.Str(kept()[0], "id"); save(ann, anns, good());
        Check("another the same day is a new version, not a second pack", kept().Count == 1 && Json.Str(kept()[0], "id") == first && work.Lines.Last(x => x.Paper != null).Paper.Version == 2);
        Check("anyone signed in can open it, as it was", ask(eve, new object[] { "op", "pack.open", "token", eves, "key", "X <i>Ltd", "id", first }).Text("html").Contains("With Softcat's help") && ask(eve, new object[] { "op", "pack.open", "token", eves, "key", "X <i>Ltd", "id", "nope" }).Code == "gone");
        Check("the pages get the short version", ask(eve, new object[] { "op", "sync", "token", eves, "rev", 0 }).Ok && raw.Contains("\"packs\"") && !raw.Contains("2 of 3 not working fully"));

        var since = good(); since["since"] = With("at", "2026-09-01T09:00:00Z", "was", 61, "items", new[] { With("what", "Job one", "state", "done"), With("what", "Job two", "state", "open"), With("what", "Job three", "state", "unknown") });
        html = save(ann, anns, since).Text("html");
        Check("the next review says what got done, and never claims what it couldn't check", html.Contains("On 1 September 2026 the score was <b>61</b>") && html.Contains("1 of 3</b> agreed jobs done") && html.Contains("Still to do") && html.Contains("Couldn't check this time"));

        Func<string, object, bool> refused = (k, v) => { var p = good(); p[k] = v; return save(ann, anns, p).Code == "bad"; };
        Check("anything that isn't a pack is refused", refused("score", 101) && refused("score", "72<x>") && refused("to", 10) && refused("parts", new object[0]) && refused("plan", Enumerable.Repeat(With("what", "x", "at", 80), 41).ToArray())
            && refused("plan", new[] { With("what", "", "at", 80) }) && refused("since", With("at", "never", "was", 60)) && refused("since", With("at", "2026-09-01", "was", 60, "items", new[] { With("what", "x", "state", "\"><script>") })) && save(ann, anns, "x").Code == "bad");
        Check("it can't be saved round the side", ask(ann, new object[] { "op", "save", "token", anns, "store", "packs", "key", "X Ltd", "value", With() }).Code == "bad");
        int had = kept().Count; work.Fail = true; bool no = save(ann, anns, good()).Code == "disk"; work.Fail = false; Check("a pack that couldn't be saved says so, and changes nothing", no && kept().Count == had);
        // Reviews on other days: only the latest few are kept
        var db = (Dictionary<string, object>)Json.Read(work.Kept); Json.Dict(db, "packs")["X <i>Ltd"] = Enumerable.Range(1, 4).Select(i => { var p = new Dictionary<string, object>(kept()[0]); p["id"] = Guid.NewGuid().ToString(); p["at"] = "2026-0" + (9 - i) + "-01T09:00:00Z"; return p; }).ToList();
        work.Kept = Json.Write(db); s = new OrbitStore(work, null, null, null, "samsync"); anns = ask(ann, new object[] { "op", "enter" }).Text("token"); save(ann, anns, good());
        Check("only the latest four are kept, newest first", kept().Count == 4 && !Json.Str(kept()[0], "at").StartsWith("2026-08") && Json.Str(kept()[1], "at").StartsWith("2026-08") && Json.Str(kept()[3], "at").StartsWith("2026-06"));
    }

    // Issue #91: the connector platform stores each customer's Snow Atlas reading, and ORBIT scores it
    static void Stored()
    {
        Section("Scoring the readings the connector platform stored");
        var work = new Shared(); var s = new OrbitStore(work, null, null, null, "samsync");
        var engine = new OrbitEngine(engineFolder, fleet);
        Func<int, int, Dictionary<string, object>> reading = (total, reporting) => With("total", total, "reporting", reporting, "reportingDays", 7, "errors", With(),
            "agents", With("26.1", reporting), "checkedAt", "2026-12-16T07:00:00Z");
        DateTime monday = new DateTime(2026, 12, 14, 7, 0, 0, DateTimeKind.Utc), tuesday = monday.AddDays(1);
        Func<string, string, DateTime, Dictionary<string, object>, StoredReading> one = (id, name, at, r) => new StoredReading { CheckId = id, Name = name, CheckedAt = at, Reading = r };
        Func<Dictionary<string, object>> health = () => Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "health");

        int n = s.TakeStored(new List<StoredReading> { one("c1", "Northwind Ltd", monday, reading(400, 380)), one("c2", "Fabrikam Ltd", monday, reading(200, 60)) }, engine.ScoreStored, tuesday);
        var h = health();
        Check("each customer's stored reading gets ORBIT's score", n == 2 && Json.Int(Json.Dict(h, "Northwind Ltd"), "score") > Json.Int(Json.Dict(h, "Fabrikam Ltd"), "score"));
        Check("with ORBIT's standard target, and the time it was read", Json.Int(Json.Dict(h, "Northwind Ltd"), "target") == 70 && Json.Str(Json.Dict(h, "Northwind Ltd"), "checkedAt").StartsWith("2026-12-14T07:00:00") && Json.Str(Json.Dict(h, "Northwind Ltd"), "from") == "stored");
        Check("the same reading isn't scored twice", s.TakeStored(new List<StoredReading> { one("c1", "Northwind Ltd", monday, reading(400, 380)) }, engine.ScoreStored, tuesday) == 0);

        n = s.TakeStored(new List<StoredReading> { one("c3", "Northwind Ltd", tuesday, reading(400, 200)) }, engine.ScoreStored, tuesday);
        h = health();
        Check("a newer reading replaces it, and keeps its history", n == 1 && Json.Str(Json.Dict(h, "Northwind Ltd"), "checkedAt").StartsWith("2026-12-15T07:00:00")
            && Json.List(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "history"), "Northwind Ltd").Count == 2);
        Check("an older one doesn't", s.TakeStored(new List<StoredReading> { one("c0", "Northwind Ltd", monday.AddDays(-3), reading(400, 400)) }, engine.ScoreStored, tuesday) == 0
            && Json.Str(Json.Dict(health(), "Northwind Ltd"), "checkedAt").StartsWith("2026-12-15T07:00:00"));

        var broken = reading(0, 0); broken["errors"] = With("inventory", "HTTP 500"); broken.Remove("total");
        Check("a reading whose inventory part failed leaves the last good score", s.TakeStored(new List<StoredReading> { one("c4", "Fabrikam Ltd", tuesday, broken) }, engine.ScoreStored, tuesday) == 0
            && Json.Int(Json.Dict(health(), "Fabrikam Ltd"), "score") != null);
        Check("odd entries are skipped, not a failure", s.TakeStored(new List<StoredReading> { null, one("c5", " ", tuesday, reading(1, 1)), one("c6", "X Ltd", tuesday, null) }, engine.ScoreStored, tuesday) == 0
            && s.TakeStored(null, engine.ScoreStored, tuesday) == 0);
        Check("two accounts with one name give one score, from the newer reading", s.TakeStored(new List<StoredReading> { one("d1", "Twin Ltd", monday, reading(100, 100)), one("d2", "Twin Ltd", tuesday, reading(100, 10)) }, engine.ScoreStored, tuesday) == 1
            && Json.Str(Json.Dict(health(), "Twin Ltd"), "checkedAt").StartsWith("2026-12-15"));
        work.Fail = true;
        bool refused = false; try { s.TakeStored(new List<StoredReading> { one("e1", "Late Ltd", tuesday, reading(10, 10)) }, engine.ScoreStored, tuesday); } catch (Exception) { refused = true; }
        work.Fail = false;
        Check("if it can't be saved, nothing is kept, so it's tried again", refused && s.TakeStored(new List<StoredReading> { one("e1", "Late Ltd", tuesday, reading(10, 10)) }, engine.ScoreStored, tuesday) == 1);
        Check("a stored reading isn't trusted as JSON unless it is an object", StoredReadings.Parse("[1,2]") == null && StoredReadings.Parse("not json") == null && StoredReadings.Parse("") == null && StoredReadings.Parse("{\"total\":1}") != null);
    }

    // There's only one score (Rob, 22 Dec 2026): what ORBIT saves, which SAMSync shows, is what ORBIT's own pages show, even for a customer with their own target
    static void OneScore()
    {
        Section("One health score, the same in ORBIT and SAMSync");
        Func<int, double, Dictionary<string, object>> health = (reporting, connectors) => With("devices", 400, "reporting", reporting, "days", 7, "target", 70, "trend", 3, "past", With("week", 60), "seen", With("7", reporting, "14", 300, "30", 392),
            "parts", new[] { With("key", "coverage", "max", 40, "got", 0, "note", ""), With("key", "arriving", "max", 10, "got", 8), With("key", "extenders", "max", 20, "got", 20), With("key", "connectors", "max", 15, "got", connectors), With("key", "agents", "max", 15, "got", null) },
            "fixes", new[] { With("text", "old", "key", "coverage|inventory", "points", 1), With("text", "c", "key", "connector|CRM", "points", 9) });
        Func<Dictionary<string, object>, string> show = h => string.Join(" ", new[] { Json.Str(h, "score"), Json.Str(h, "band"), Json.Bool(h, "capped") ? "held" : "free", Json.Str(h, "reportingPct"), Json.Str(Json.List(h, "parts")[0], "got"),
            string.Join(",", Json.List(h, "fixes").Select(f => Json.Str(f, "key") + ":" + Json.Str(f, "points"))), Json.Str(h, "trend") == "" ? "none" : Json.Str(h, "trend") });
        // What rescore() in technical-health.js answers for: devices reporting, connector points, target, days. KEEP IN STEP: if the sums change there, these change too
        var page = new Dictionary<string, string> {
            { "240 7.5 85 7", "56 amber free 60 12.4 coverage|inventory:21,connector|CRM:9 none" },
            { "240 7.5 50 7", "79 green free 60 32 coverage|unscanned:9,connector|CRM:9 none" },
            { "240 7.5 60 14", "82 green free 75 33.8 connector|CRM:9,coverage|unscanned:7 none" },
            { "240 15 80 14", "74 amber held 75 26.2 connector|CRM:9,coverage|inventory:4 none" },
            { "240 15 90 30", "95 green free 98 38 connector|CRM:9,coverage|unscanned:2 none" },
            { "240 15 100 30", "74 amber held 98 28.8 connector|CRM:9,coverage|inventory:1 none" },
            { "133 0 65 7", "34 red free 33.2 0.7 coverage|inventory:34,connector|CRM:9 none" },
            { "397 15 95 7", "96 green free 99.2 38.5 connector|CRM:9,coverage|unscanned:2 none" } };
        var wrong = page.Where(x => { var a = x.Key.Split(' '); return show(TechHealth.Rescore(health(int.Parse(a[0]), double.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture)), With("target", int.Parse(a[2]), "days", int.Parse(a[3])))) != x.Value; }).Select(x => x.Key).ToList();
        Check("a customer's own target gives the same score as the page does" + (wrong.Count > 0 ? ": not for " + string.Join("; ", wrong) : ""), wrong.Count == 0);
        var plain = health(240, 7.5); string before = Json.Write(plain); TechHealth.Rescore(plain, With("target", 85, "days", 7));
        Check("the standard rules, silly ones and a reading with no devices change nothing", TechHealth.Rescore(plain, null) == plain && TechHealth.Rescore(plain, With("target", 0, "days", 7)) == plain && TechHealth.Rescore(plain, With("target", 900)) == plain
            && TechHealth.Rescore(plain, With("target", 85, "days", 3)) == plain && TechHealth.Rescore(null, With("target", 85)) == null && Json.Write(plain) == before);

        // From the slider to the shared database, and back
        var work = new Shared(); var s = new OrbitStore(work, null, null, null, "samsync"); var engine = new OrbitEngine(engineFolder, fleet);
        var eve = new Visitor { Id = "samsync:eve", Email = "eve@x.example", Name = "eve", Role = "Consultant", Team = "SAM Technical" };
        Func<object[], Answer> ask = q => { raw = s.Handle(Json.Write(With(q)), eve); return new Answer(raw); };
        string token = ask(new object[] { "op", "enter" }).Text("token");
        Func<object, Answer> rule = v => ask(new object[] { "op", "save", "token", token, "store", "rules", "key", "Northwind Ltd", "value", v });
        Func<string, string> kept = k => Json.Str(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "health"), "Northwind Ltd"), k);
        Func<string, DateTime, int, StoredReading> read = (id, at, reporting) => new StoredReading { CheckId = id, Name = "Northwind Ltd", CheckedAt = at, Reading = With("total", 400, "reporting", reporting, "reportingDays", 7, "seen", With("7", reporting, "14", 390, "30", 395), "errors", With(), "agents", With("26.1", reporting)) };
        DateTime monday = new DateTime(2026, 12, 14, 7, 0, 0, DateTimeKind.Utc);
        s.TakeStored(new List<StoredReading> { read("r1", monday, 300) }, engine.ScoreStored, monday); string standard = kept("score");
        bool saved = rule(With("target", 95, "days", 7)).Ok; string own = kept("score");
        Check("changing a customer's target changes the score that's saved", saved && int.Parse(own) < int.Parse(standard) && kept("target") == "95");
        s.TakeStored(new List<StoredReading> { read("r2", monday.AddDays(1), 300) }, engine.ScoreStored, monday.AddDays(1));
        var history = Json.List(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "history"), "Northwind Ltd");
        Check("the next reading is scored with it too, but the history isn't, so it never looks like the customer changed", kept("score") == own && kept("target") == "95" && history.Count == 2 && history.All(d => Json.Str(d, "s") == standard));
        Check("taking it off puts the standard score back", rule(null).Ok && kept("score") == standard && kept("target") == "70" && kept("base") == "");
    }

    // One person next to SAMSync, as the admin console has set them up
    static Visitor Someone(string n, string role, string team) { return new Visitor { Id = "samsync:" + n, Email = n + "@x.example", Name = n, Role = role, Team = team }; }

    // How it got here, on a customer's page: the score saved each day
    static void Past()
    {
        Section("A customer's score over time");
        var work = new Shared(); var s = new OrbitStore(work, null, null, null, "samsync"); var engine = new OrbitEngine(engineFolder, fleet); Visitor ann = Someone("ann", "ReadOnly", "SAM Technical");
        Func<object[], Answer> ask = q => { raw = s.Handle(Json.Write(With(q)), ann); return new Answer(raw); };
        Func<DateTime, int, StoredReading> read = (at, reporting) => new StoredReading { CheckId = at.ToString("dd"), Name = "Northwind Ltd", CheckedAt = at, Reading = With("total", 400, "reporting", reporting, "reportingDays", 7, "seen", With("7", reporting, "14", 390, "30", 395), "errors", With(), "agents", With("26.1", reporting)) };
        DateTime monday = new DateTime(2026, 12, 14, 7, 0, 0, DateTimeKind.Utc);
        s.TakeStored(new List<StoredReading> { read(monday, 120) }, engine.ScoreStored, monday); s.TakeStored(new List<StoredReading> { read(monday.AddDays(1), 380) }, engine.ScoreStored, monday.AddDays(1));
        string token = ask(new object[] { "op", "enter" }).Text("token"); var a = ask(new object[] { "op", "history", "token", token, "key", "Northwind Ltd" }); var days = Json.List((Dictionary<string, object>)Json.Read(raw), "days");
        Check("somebody who can only look can see every day's score, oldest first", a.Ok && days.Count == 2 && Json.Str(days[0], "d") == "2026-12-14" && Json.Str(days[1], "d") == "2026-12-15" && Json.Int(days[0], "s") < Json.Int(days[1], "s"));
        Check("and only the day and the score, nothing else", days.All(d => d.Count == 2));
        Check("a customer with no scores yet, or that isn't there, has an empty list", ask(new object[] { "op", "history", "token", token, "key", "Nobody Ltd" }).Ok && raw.Contains("\"days\":[]") && ask(new object[] { "op", "history", "token", token }).Ok && raw.Contains("\"days\":[]"));
        Check("nobody sees them without signing in", ask(new object[] { "op", "history", "token", "made-up", "key", "Northwind Ltd" }).Code == "signin" && !raw.Contains("days"));
        ask(new object[] { "op", "sync", "token", token, "rev", 0 }); Check("they aren't sent with everything else", raw.Contains("Northwind Ltd") && !raw.Contains("2026-12-14\""));
    }

    // Team colours (Rob, 22 Dec 2026: only an admin can see or change them)
    static void Looks()
    {
        Section("Team colours, changed by an admin for everyone");
        var work = new Shared(); var s = new OrbitStore(work, null, null, null, "samsync"); Visitor oli = Someone("oli", "Admin", "Delivery"), eve = Someone("eve", "Consultant", "SAM Technical");
        Func<Visitor, object[], Answer> ask = (v, q) => { raw = s.Handle(Json.Write(With(q)), v); return new Answer(raw); };
        string olis = ask(oli, new object[] { "op", "enter" }).Text("token"), eves = ask(eve, new object[] { "op", "enter" }).Text("token");
        Func<string, string, object, Answer> look = (store, key, value) => ask(oli, new object[] { "op", "save", "token", olis, "store", store, "key", key, "value", value });
        Func<Dictionary<string, object>> good = () => With("c", "#20c4b5", "c2", "#2B7bff", "fl", 2, "sp", 1);
        Func<string> saved = () => Json.Write(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "looks"), "deliv"));
        Check("an admin can change a team's colours", look("looks", "deliv", good()).Ok && saved().Contains("#20c4b5"));
        ask(eve, new object[] { "op", "sync", "token", eves, "rev", 0 }); Check("and everybody gets them", raw.Contains("\"looks\":{\"deliv\":{") && raw.Contains("#20c4b5"));
        Check("nobody else can change them, not even for their own team, or put them back", new object[] { good(), null }.All(v => ask(eve, new object[] { "op", "save", "token", eves, "store", "looks", "key", "tech", "value", v }).Code == "denied") && saved().Contains("#20c4b5"));
        Func<string, object, bool> refused = (k, v) => { var l = good(); l[k] = v; return look("looks", "deliv", l).Code == "bad"; };
        Check("only real colours, shapes and movements are kept, because pages put them straight into their styles", refused("c", "red") && refused("c", "#20c4b5;x") && refused("c2", "#20c4b5\n") && refused("c2", null) && refused("c", 5) && refused("fl", 4) && refused("fl", -1) && refused("fl", "1") && refused("sp", 3) && refused("sp", null)
            && refused("extra", "x") && look("looks", "deliv", "x").Code == "bad" && look("looks", "deliv", With()).Code == "bad" && saved().Contains("#20c4b5"));
        Check("only for teams ORBIT has", look("looks", "nobody", good()).Code == "bad" && look("looks", "Deliv", good()).Code == "bad");
        look("cust", "deliv", With("n", "deliv")); look("cust", "deliv", null); Check("removing a customer who happens to be called the same leaves them alone", saved().Contains("#20c4b5"));
        Check("putting them back clears them", look("looks", "deliv", null).Ok && saved() == "null");
        var lines = work.Lines.Where(l => l.Action.StartsWith("TeamColours")).ToList(); Check("each change is in the log in words, and not against a customer", lines.Select(l => l.What).SequenceEqual(List("Changed the colours for Delivery", "Put back the colours for Delivery")) && lines.All(l => l.Customer == null));
        var other = good(); other["c"] = "#111111";
        look("looks", "deliv", good());
        Func<object, object, Answer> over = (was, v) => ask(oli, new object[] { "op", "save", "token", olis, "store", "looks", "key", "deliv", "value", v, "was", was });
        var stale = over(null, other); Check("a save that would undo somebody else's change is refused", stale.Code == "again" && over(other, null).Code == "again" && saved().Contains("#20c4b5"));
        var turned = good().Reverse().ToDictionary(x => x.Key, x => x.Value);
        Check("and allowed when it replaces what's there, in whatever order", over(turned, other).Ok && saved().Contains("#111111") && over(other, good()).Ok);
    }

    static void Console()
    {
        var work = new Shared(); store = new OrbitStore(work, null, null, null, "samsync") { AdminSite = "https://admin.example/" };
        Func<string, string, string, Visitor> who = (n, role, team) => new Visitor { Id = "samsync:" + n, Email = n + "@softcat.example", Name = n + " Test", Role = role, Team = team };
        Func<Visitor, object[], Answer> ask = (v, pairs) => { raw = store.Handle(Json.Write(With(pairs)), v); return new Answer(raw); };
        Func<Visitor, Answer> enter = v => ask(v, new object[] { "op", "enter" });
        Func<Visitor, string, string, string, object, Answer> save = (v, t, s, k, value) => ask(v, new[] { "op", "save", "token", t, "store", s, "key", k, "value", value });
        Section("People from the admin console");
        var rob = who("rob", "Admin", "SAM Technical"); var a = enter(rob); string robs = a.Text("token");
        Check("an Admin there is an admin here, with nobody adding them", a.Ok && a.Yes("me", "admin") && a.Text("me", "home") == "tech" && a.Size("me", "areas") == 6);
        Check("only admins are told where the console is", a.Text("me", "console") == "https://admin.example/" && enter(who("sam", "Lead", "Delivery")).Text("me", "console") == "");
        Check("the team there is their home team here", new[] { "SAM Intelligence|intel", "delivery team|deliv", "  Customer  Journey |cjt", "CJT|cjt", "FinOps|finops", "Aternity DEX|dex", "technical|tech" }.All(x => enter(who("t", "Support", x.Split('|')[0])).Text("me", "home") == x.Split('|')[1]));
        Check("a team ORBIT doesn't know gives nobody SAM Technical's rights", new[] { "", null, "SAM Technicall", "Not SAM Technical", "SAM Technical, Delivery" }.All(x => enter(who("t", "Support", x)).Text("me", "home") == ""));
        var eve = who("eve", "Consultant", "Delivery"); string eves = enter(eve).Text("token");
        Check("everyday roles can do everyday work, and no more", !enter(eve).Yes("me", "view") && save(eve, eves, "am", "X Ltd", "Zoe").Ok && save(eve, eves, "cust", "X Ltd", With()).Code == "denied" && save(eve, eves, "rules", "X Ltd", With()).Code == "denied" && save(eve, eves, "raised", "X Ltd", With("k", "1")).Code == "denied");
        eve = who("eve", "Consultant", "SAM Technical"); Check("a new team there works here straight away, without signing in again", save(eve, eves, "align", "X Ltd", "Eve").Ok);
        eve = who("eve", "Admin", "SAM Technical"); Check("so does becoming an admin", ask(eve, new object[] { "op", "sync", "token", eves }).Yes("me", "admin") && save(eve, eves, "cust", "Y Ltd", With("plats", new string[0])).Ok);
        eve = who("eve", "ReadOnly", "SAM Technical"); Check("and losing it", save(eve, eves, "cust", "Y Ltd", null).Code == "denied" && !ask(eve, new object[] { "op", "sync", "token", eves }).Yes("me", "admin"));
        Check("ReadOnly can look at everything and change nothing", ask(eve, new object[] { "op", "sync", "token", eves }).Yes("me", "view") && new[] { "cust", "plats", "am", "svc", "align", "rules", "logos", "raised", "looks" }.All(s => save(eve, eves, s, "X Ltd", "x").Code == "denied") && save(eve, eves, "am", "X Ltd", null).Code == "denied");
        Check("a role ORBIT doesn't know is treated the same", enter(who("odd", "Owner", "SAM Technical")).Yes("me", "view") && enter(who("odd", null, null)).Yes("me", "view") && enter(who("odd", "admin ", "")).Yes("me", "view") && !enter(who("odd", "admin", "")).Yes("me", "admin"));
        Section("What's New on the Briefing");
        Func<Visitor, string, string, Answer> news = (v, t, s) => ask(v, new object[] { "op", "news.seen", "token", t, "seen", s });
        Check("somebody new has seen nothing, and the switcher knows where SAMSync is only when told", enter(rob).Text("me", "newsSeen") == "" && enter(rob).Text("me", "samsync") == "");
        Check("marking an update seen is remembered for next time", news(rob, robs, "2026-12-15-04-switcher").Ok && enter(rob).Text("me", "newsSeen") == "2026-12-15-04-switcher");
        Check("an older tab can't make old updates New again", news(rob, robs, "2026-12-15-01-temporary-password").Ok && enter(rob).Text("me", "newsSeen") == "2026-12-15-04-switcher");
        Check("it's only about yourself, so look-only accounts can do it too", news(eve, eves, "2026-12-15-04-switcher").Ok && ask(eve, new object[] { "op", "sync", "token", eves }).Text("me", "newsSeen") == "2026-12-15-04-switcher");
        Check("only an update's id is accepted", new[] { "", "latest", "2026-12-15 x", "2026-12-15-<b>", "2026-12-15-" + new string('a', 60) }.All(s => news(rob, robs, s).Code == "bad"));
        Check("and nobody else's is changed", enter(who("sam", "Lead", "Delivery")).Text("me", "newsSeen") == "");
        Check("ORBIT's own people list is closed, even to admins", new[] { "people", "person", "active", "reset" }.All(op => ask(rob, new object[] { "op", op, "token", robs, "name", "Mal", "user", "mal@softcat.example", "home", "tech", "admin", true }).Code == "denied"));
        Check("nobody gets in without being signed in to SAMSync", enter(null).Code == "signin" && enter(new Visitor { Email = "rob@softcat.example", Role = "Admin" }).Code == "signin" && ask(eve, new object[] { "op", "sync", "token", robs }).Code == "signin");
        var moved = who("new", "Support", "Delivery"); moved.Email = "rob@softcat.example"; Check("somebody given an old email gets their own account, not the last person's", enter(moved).Ok && enter(moved).Text("me", "id") != enter(rob).Text("me", "id") && !enter(moved).Yes("me", "admin"));

        Section("The shared log");
        Check("what people do is logged under their name, with the customer", work.Lines.Any(l => l.Who == "samsync:eve" && l.Action == "AccountManagerSaved" && l.Customer == "X Ltd") && work.Lines.Any(l => l.Action == "ConsultantSaved") && work.Lines.Any(l => l.Action == "CustomerSaved") && work.Lines.Count(l => l.Who == "samsync:rob" && l.Action == "OrbitFirstOpened") == 1);
        Check("and isn't kept twice", !work.Kept.Contains("AccountManagerSaved") && !work.Kept.Contains("account manager for"));
        int before = work.Lines.Count; Check("a refusal logs nothing as done", save(eve, eves, "am", "X Ltd", "No").Code == "denied" && work.Lines.Count == before);
        robs = enter(rob).Text("token"); work.Fail = true; Check("a save that fails is never logged later", save(rob, robs, "am", "X Ltd", "Lost").Code == "disk"); work.Fail = false;
        Check("and the next one is", save(rob, robs, "am", "Z Ltd", "Kept").Ok && work.Lines.Count == before + 1 && work.Lines.Last().Customer == "Z Ltd");
    }

    static void People()
    {
        string dir = TempFolder(), file = Path.Combine(dir, "orbit-store.json"); store = new OrbitStore(dir);
        Section("First run");
        Check("asks to be set up", Ask("op", "status").Yes("setup"));
        Check("nothing works before signing in", Ask("op", "people").Code == "signin");
        Check("short password refused", Ask("op", "setup", "name", "Rob", "user", "rob", "pass", "short").Code == "pass");
        Check("easy password refused", Ask("op", "setup", "name", "Rob", "user", "rob", "pass", "Password2026").Code == "pass");
        Check("refusals leave it un-set-up", Ask("op", "status").Yes("setup"));
        var a = Ask("op", "setup", "name", "Rob", "user", "Rob", "pass", pw); string rob = a.Text("token"), robId = a.Text("me", "id");
        Check("hash and salt never sent to a page", !Regex.IsMatch(raw, "hash|salt"));
        Check("first admin made", a.Ok && a.Yes("me", "admin") && a.Text("me", "user") == "rob");
        Check("set-up only works once", Ask("op", "setup", "name", "Eve", "user", "eve", "pass", pw2).Code == "denied");
        Check("password is not in the file", !File.ReadAllText(file).Contains(pw));

        Section("People");
        var p = Ask("op", "person", "token", rob, "name", "Priya Shah", "user", "pshah", "home", "cjt", "areas", List("intel", "bogus"), "admin", false);
        string id = p.Text("person", "id"), temp = p.Text("temp");
        Check("person added with a one-time password", p.Ok && Regex.IsMatch(temp, "^[a-z2-9]{4}-[a-z2-9]{4}-[a-z2-9]{4}$"));
        Check("home team always ticked, unknown teams dropped", p.Joined("person", "areas") == "cjt,intel");
        Check("same username refused", Ask("op", "person", "token", rob, "name", "Other", "user", "PSHAH", "home", "cjt", "areas", List()).Code == "user");
        Check("bad username refused", Ask("op", "person", "token", rob, "name", "Other", "user", "a b", "home", "cjt", "areas", List()).Code == "user");
        Ask("op", "people", "token", rob); Check("list hides hash and salt", !Regex.IsMatch(raw, "\"hash\"|\"salt\"|rounds"));
        var l = Ask("op", "login", "user", "pshah", "pass", temp); string pri = l.Text("token");
        Check("one-time password must be changed", l.Yes("mustChange") && l["data"] == null);
        Check("nothing else works until it is", Ask("op", "sync", "token", pri, "rev", 0).Code == "change" && Save(pri, "am", "X", "Y").Code == "change");
        Check("one-time password cannot be kept", Ask("op", "password", "token", pri, "pass", temp).Code == "pass");
        Check("own password chosen", Ask("op", "password", "token", pri, "pass", pw2).Ok);
        Check("one-time password no longer works", Ask("op", "login", "user", "pshah", "pass", temp).Code == "wrong");
        Check("changing it again needs the old one", Ask("op", "password", "token", pri, "old", "nope", "pass", pw3).Code == "wrong");

        Section("What each person may do");
        foreach (string op in List("people", "person", "reset", "active")) Check("non-admin refused: " + op, Ask("op", op, "token", pri, "id", id, "name", "Priya Shah", "user", "pshah", "home", "cjt", "admin", true, "on", true).Code == "denied");
        Check("non-admin cannot add customers", Save(pri, "cust", "X Ltd", With("am", "")).Code == "denied");
        Check("non-admin cannot change platforms", Save(pri, "plats", "X Ltd", List("a")).Code == "denied");
        Check("other teams cannot change health rules", Save(pri, "rules", "X Ltd", With("target", 10, "days", 30)).Code == "denied");
        Check("other teams cannot change the consultant", Save(pri, "align", "X Ltd", "Me").Code == "denied");
        Check("other teams cannot raise cases", Save(pri, "raised", "X Ltd", With("a", With())).Code == "denied");
        Check("anybody can change the account manager", Save(pri, "am", "X Ltd", "Jo Bell").Ok);
        Check("made-up store refused", Save(rob, "people", "x", "y").Code == "bad");
        Check("a logo must be a picture", Save(rob, "logos", "x", "javascript:alert(1)").Code == "bad");
        Check("huge values refused", Save(rob, "logos", "x", "data:image/png;base64," + new string('A', 700000)).Code == "big");
        Check("admin cannot drop own admin access", Ask("op", "person", "token", rob, "id", robId, "name", "Rob", "user", "rob", "home", "tech", "areas", List(), "admin", false).Code == "self");
        Check("admin cannot turn themselves off", Ask("op", "active", "token", rob, "id", robId, "on", false).Code == "self");

        Section("Sharing and saving");
        var r = Sync(rob);
        Check("one person sees the other's change", r.Text("data", "am", "X Ltd") == "Jo Bell");
        Check("nothing re-sent when nothing changed", Ask("op", "sync", "token", rob, "rev", r["rev"])["data"] == null);
        Save(rob, "cust", "X Ltd", With("am", "", "plats", List("Snow Atlas"))); Save(rob, "am", "Y Ltd", "Sam"); Save(rob, "cust", "X Ltd", null);
        r = Sync(rob);
        Check("removing a customer removes what was saved about them", r["data", "am", "X Ltd"] == null && r["data", "cust", "X Ltd"] == null);
        Check("and nobody else's", r.Text("data", "am", "Y Ltd") == "Sam");
        Ask("op", "person", "token", rob, "id", id, "name", "Priya Shah", "user", "pshah", "home", "tech", "areas", List("tech"), "admin", false);
        Check("new access works without signing in again", Save(pri, "rules", "Y Ltd", With("target", 80, "days", 14)).Ok);
        Check("a page can't say a case exists, not even SAM Technical's admin", Save(rob, "raised", "Y Ltd", With("p1", With("number", "CS1"))).Code == "denied" && Save(rob, "raised", "Y Ltd", null).Code == "denied");
        store = new OrbitStore(dir);
        Check("closing ORBIT signs everybody out", Sync(rob).Code == "signin");
        var b = Ask("op", "login", "user", "ROB", "pass", pw); rob = b.Text("token");
        Check("everything is still there after reopening", b.Ok && b.Text("data", "am", "Y Ltd") == "Sam" && b.Number("data", "rules", "Y Ltd", "target") == 80);

        Section("Turning off and resetting");
        pri = Ask("op", "login", "user", "pshah", "pass", pw2).Text("token"); Ask("op", "active", "token", rob, "id", id, "on", false);
        Check("turned off means signed out at once", Sync(pri).Code == "signin");
        Check("and cannot sign in", Ask("op", "login", "user", "pshah", "pass", pw2).Code == "off");
        Ask("op", "active", "token", rob, "id", id, "on", true);
        pri = Ask("op", "login", "user", "pshah", "pass", pw2).Text("token"); temp = Ask("op", "reset", "token", rob, "id", id).Text("temp");
        Check("a reset signs them out and stops the old password", Sync(pri).Code == "signin" && Ask("op", "login", "user", "pshah", "pass", pw2).Code == "wrong");
        Check("the new one-time password works", Ask("op", "login", "user", "pshah", "pass", temp).Yes("mustChange"));
        var saved = (Dictionary<string, object>)Json.Read(File.ReadAllText(file));
        Json.List(saved, "people").Single(x => Json.Str(x, "user") == "pshah")["tempUntil"] = DateTime.UtcNow.AddMinutes(-1).ToString("o");
        File.WriteAllText(file, Json.Write(saved)); store = new OrbitStore(dir);
        Check("a one-time password runs out", Ask("op", "login", "user", "pshah", "pass", temp).Code == "expired");

        Section("Wrong passwords");
        Check("locks on the fifth try", FiveWrong("rob") == "wrong,wrong,wrong,wrong,locked");
        Check("even the right password waits", Ask("op", "login", "user", "rob", "pass", pw).Code == "locked");
        store = new OrbitStore(dir);
        Check("restarting does not get round it", Ask("op", "login", "user", "rob", "pass", pw).Code == "locked");
        Check("a username that doesn't exist behaves the same", FiveWrong("nobody") == "wrong,wrong,wrong,wrong,locked");

        Section("Damage");
        File.WriteAllText(file, "{\"half a fi"); store = new OrbitStore(dir);
        Check("a damaged file falls back to the copy before it", Ask("op", "status").Ok && !Ask("op", "status").Yes("setup"));
        File.WriteAllText(file + ".bak", "x"); store = new OrbitStore(dir);
        Check("both damaged: stops, never starts afresh", Ask("op", "status").Code == "broken" && Ask("op", "setup", "name", "Eve", "user", "eve", "pass", pw2).Code == "broken");
        Check("rubbish requests are refused politely", List("not json", "", "[]", "null", new string('[', 5000)).All(x => !new Answer(store.Handle(x)).Ok));
        Directory.Delete(dir, true);
    }

    static Answer Save(string token, string where, string key, object value) { return Ask("op", "save", "token", token, "store", where, "key", key, "value", value); }
    static Answer Sync(string token) { return Ask("op", "sync", "token", token, "rev", 0); }
    static Answer Conn(string op, string token, params object[] change)
    {
        var q = With("op", op, "token", token, "name", "Redwood Housing", "region", "demo", "tenant", "t-redwood", "client", "demo-redwood", "secret", "demo-secret-redwood");
        foreach (var c in With(change)) q[c.Key] = c.Value;
        return Ask(q);
    }

    static void Connections()
    {
        Section("Customer connections");
        string dir = TempFolder(); var locker = new WindowsKeyLocker(); var engine = new OrbitEngine(engineFolder, fleet);
        store = new OrbitStore(dir, engine.Run, samples, locker);
        string rob = Ask("op", "setup", "name", "Rob", "user", "rob", "pass", pw).Text("token");
        var p = Ask("op", "person", "token", rob, "name", "Alex Reed", "user", "areed", "home", "tech", "areas", List(), "admin", false);
        string alex = Ask("op", "login", "user", "areed", "pass", p.Text("temp")).Text("token"); Ask("op", "password", "token", alex, "pass", pw2);
        foreach (string op in List("conns", "conn.save", "conn.test", "conn.check")) Check("only admins: " + op, Conn(op, alex).Code == "denied");
        Check("and not without signing in", Conn("conn.test", "x").Code == "signin");
        var c = Ask("op", "conns", "token", rob);
        Check("a key is never sent to a page", !Regex.IsMatch(raw, "demo-secret|\"key\""));
        Check("the nine sample customers start connected", c.Size("conns") == 9 && c.Text("conns", "Contoso Ltd", "state") == "ok" && c.Yes("conns", "Contoso Ltd", "hasKey"));
        Check("or kept readable in the file", !File.ReadAllText(Path.Combine(dir, "orbit-store.json")).Contains("demo-secret"));
        Check("a real Snow Atlas is refused here", Conn("conn.test", rob, "region", "uksouth").Code == "region" && Conn("conn.save", rob, "region", "uksouth").Code == "region");
        Check("a made-up region is refused", Conn("conn.save", rob, "region", "evil.example/?").Code == "region");
        Check("missing details are named", Conn("conn.save", rob, "tenant", "").Code == "tenant" && Conn("conn.save", rob, "secret", "").Code == "secret");
        var x = Conn("conn.test", rob);
        Check("a good connection passes", x.Ok && x.Text("state") == "ok" && x.Size("steps") == 6);
        Check("testing saves nothing", Ask("op", "conns", "token", rob)["conns", "Redwood Housing"] == null);
        x = Conn("conn.test", rob, "secret", "wrong"); Check("a wrong key says so", x.Text("state") == "bad" && x.Text("msg").Contains("not accepted"));
        x = Conn("conn.test", rob, "tenant", "t-nope"); Check("a wrong tenant says so", x.Text("state") == "part" && x.Text("msg").Contains("tenant ID"));
        Func<string, Answer> check = n => Ask("op", "conn.check", "token", rob, "name", n);
        Check("nothing to check before saving", check("Redwood Housing").Code == "bad");
        Check("saved", Conn("conn.save", rob).Text("conn", "state") == "new");
        x = check("Redwood Housing");
        Check("checking brings the health in for everybody", x.Text("state") == "ok" && Sync(alex).Number("data", "health", "Redwood Housing", "score") > 90);
        Check("the saved key is used when none is typed", Conn("conn.test", rob, "secret", "").Text("state") == "ok");
        Check("nobody can write a health score themselves", Save(rob, "health", "Redwood Housing", With("score", 1)).Code == "bad");
        Conn("conn.save", rob, "secret", "wrong"); x = check("Redwood Housing");
        Check("a failed check keeps the last good health", x.Text("state") == "bad" && Sync(rob).Number("data", "health", "Redwood Housing", "score") > 90);
        Save(rob, "plats", "Redwood Housing", List("Xensam"));
        Check("taking Snow Atlas off deletes the key and health", Ask("op", "conns", "token", rob)["conns", "Redwood Housing"] == null && Sync(rob)["data", "health", "Redwood Housing"] == null);
        Conn("conn.save", rob); Save(rob, "cust", "Redwood Housing", null);
        Check("removing the customer deletes the key", Ask("op", "conns", "token", rob)["conns", "Redwood Housing"] == null);
        store = new OrbitStore(dir, engine.Run, samples, locker); rob = Ask("op", "login", "user", "rob", "pass", pw).Text("token");
        Check("saved keys still work after reopening", check("Contoso Ltd").Text("state") == "ok");
        var off = new List<string>();
        foreach (var f in Json.List((Dictionary<string, object>)Json.Read(File.ReadAllText(fleet)), "customers"))
        {
            string n = Json.Str(f, "name"); check(n); var s = Sync(rob);
            if (s.Number("data", "health", n, "score") != Json.Int(f, "score") || s.Number("data", "health", n, "target") != Json.Int(f, "target")) off.Add(n + " " + s["data", "health", n, "score"] + " not " + Json.Str(f, "score"));
        }
        Check("a fresh reading scores all nine the same, own targets included " + string.Join(", ", off), off.Count == 0);
        store = new OrbitStore(dir, d => null, null, locker); rob = Ask("op", "login", "user", "rob", "pass", pw).Text("token"); x = check("Contoso Ltd");
        Check("an engine that fails is reported, not hidden", x.Text("state") == "bad" && x.Text("msg").Contains("couldn't finish"));
        store = new OrbitStore(dir, engine.Run, samples); rob = Ask("op", "login", "user", "rob", "pass", pw).Text("token");
        Check("with nowhere safe to keep a key, none is kept", Conn("conn.save", rob).Code == "engine" && check("Contoso Ltd").Code == "secret");
        Directory.Delete(dir, true);
    }

    static void Morning()
    {
        Section("The morning reading");
        string dir = TempFolder(); var asked = new List<string>(); var mood = new Dictionary<string, string>(); int score = 60;
        Func<Dictionary<string, object>, string> pretend = d =>
        {
            string n = (string)d["name"], m; asked.Add(n); mood.TryGetValue(n, out m);
            if (m == "garbled") return "{oops";
            if (m != null) return "{\"ok\":false,\"steps\":[{\"name\":\"Sign in\",\"state\":\"bad\",\"text\":\"" + m + "\"}]}";
            return "{\"ok\":true,\"steps\":[{\"name\":\"Sign in\",\"state\":\"ok\",\"text\":\"ok\"}],\"health\":{\"score\":" + score + ",\"parts\":[]}}";
        };
        store = new OrbitStore(dir, pretend, samples, new WindowsKeyLocker());
        Func<string, int> readAt = t => { asked.Clear(); store.MorningRead(DateTime.SpecifyKind(DateTime.ParseExact(t, "yyyy-MM-dd HH:mm", null), DateTimeKind.Utc)); return asked.Count; };
        Check("nothing happens before ORBIT is set up", readAt("2027-01-11 09:00") == 0);
        string rob = Ask("op", "setup", "name", "Rob", "user", "rob", "pass", pw).Text("token");
        Check("opened late: catches up on everyone", readAt("2027-01-11 09:00") == 9);
        Check("only once a day", readAt("2027-01-11 23:00") == 0);
        Check("not before 7 the next day", readAt("2027-01-12 06:59") == 0);
        Check("at 7 it reads them all, with nobody needing to sign in", readAt("2027-01-12 07:00") == 9);
        Check("a weekend off is one catch-up, not three", readAt("2027-01-15 10:00") == 9 && readAt("2027-01-15 10:05") == 0);
        Check("no trend until there is a week to compare", Sync(rob)["data", "health", "Contoso Ltd", "trend"] == null);
        score = 72; readAt("2027-01-18 08:00"); var s = Sync(rob);
        Check("then the change since a week ago", s.Number("data", "health", "Contoso Ltd", "score") == 72 && s.Number("data", "health", "Contoso Ltd", "trend") == 12);
        Check("and the score before this week began (Monday 18th: the Friday before)", s.Number("data", "health", "Contoso Ltd", "past", "week") == 60);
        Check("no start-of-month score when history doesn't go back that far", s["data", "health", "Contoso Ltd", "past", "month"] == null);
        readAt("2027-03-29 05:00"); Check("7am UK in summer time", readAt("2027-03-29 05:59") == 0 && readAt("2027-03-29 06:00") == 9);
        s = Sync(rob); Check("later, the score from before the 1st of the month", s.Number("data", "health", "Contoso Ltd", "past", "month") == 72);
        mood["Contoso Ltd"] = "Couldn't reach Snow Atlas."; mood["Litware Inc"] = "Client ID or secret not accepted."; mood["Proseware"] = "garbled";
        Check("one failing customer does not stop the rest", readAt("2027-06-02 06:00") == 9);
        Func<Answer, bool> totals = m => m.Number("morning", "read") == 6 && m.Number("morning", "failed") == 3;
        var c = Ask("op", "conns", "token", rob); Check("the result is kept for Sources", totals(c) && c.Text("conns", "Contoso Ltd", "state") == "bad");
        Check("no second try within the hour", readAt("2027-06-02 06:30") == 0);
        Check("unreachable ones are tried again, a wrong key is not", readAt("2027-06-02 07:10") == 2 && !asked.Contains("Litware Inc"));
        Check("three tries a day at most", readAt("2027-06-02 08:20") == 2 && readAt("2027-06-02 12:00") == 0);
        Check("a retry does not hide the morning's totals", totals(Ask("op", "conns", "token", rob)));
        Check("and a fresh start the next morning", readAt("2027-06-03 06:00") == 9);
        Directory.Delete(dir, true);
    }
}
