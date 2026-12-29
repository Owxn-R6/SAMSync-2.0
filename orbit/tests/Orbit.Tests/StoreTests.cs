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
    static readonly string engineFolder = Path.Combine(AppContext.BaseDirectory, "engine");
    static readonly string pw = NewPass(), pw2 = NewPass(), pw3 = NewPass();

    static string NewPass() { return "T-" + Guid.NewGuid().ToString("N").Substring(0, 16); }
    static string raw;
    static Answer Ask(params object[] pairs) { return Ask(With(pairs)); }
    static Answer Ask(Dictionary<string, object> q) { raw = store.Handle(Json.Write(q)); return new Answer(raw); }
    static string[] List(params string[] l) { return l; }
    static string FiveWrong(string user) { return string.Join(",", Enumerable.Range(0, 5).Select(i => Ask("op", "login", "user", user, "pass", "wrong wrong").Code)); }

    public static void Run() { People(); Console(); Connections(); Stored(); Found(); Owned(); OneScore(); Past(); Looks(); Takes(); Monday(); Service(); Packs(); Cases(); }

    // Stands in for the shared database: keeps the work in memory, and the log lines that came with it
    class Shared : ISavedWork
    {
        public string Kept; public bool Fail; public readonly List<Done> Lines = new List<Done>();
        public bool KeepsLog { get { return true; } }
        public List<string> Read() { return Kept == null ? new List<string>() : new List<string> { Kept }; }
        public void Write(string json, IList<Done> done = null) { if (Fail) throw new IOException(); Kept = json; Lines.AddRange(done); }
    }

    // Next to SAMSync with db/060: ORBIT's own tables, by account
    class Tables : Shared, IOwnedTables { public Dictionary<string, object> Have; public Dictionary<string, object> ReadOwned() { return Have; } }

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
        Action open = () => { sn = MadeUpServiceNow.Practice(engineFolder); sn.Clock = () => at; s = new OrbitStore(work, "samsync") { Cases = sn };
            eves = ask(eve, new object[] { "op", "enter" }).Text("token"); olis = ask(oli, new object[] { "op", "enter" }).Text("token"); anns = ask(ann, new object[] { "op", "enter" }).Text("token"); };
        open();
        Func<string, string, Dictionary<string, object>> form = (name, issue) => With("op", "case.raise", "token", eves, "key", name, "issue", issue, "title", "It broke", "kind", "Snow Atlas", "priority", "2 - High", "group", "SAM Technical", "assign", "eve", "contact", "Sarah Jones", "msg", "Hi Sarah,\n\nIt broke.", "notes", "Details");
        Func<Dictionary<string, object>, Visitor, Answer> send = (q, v) => { raw = s.Handle(Json.Write(q), v); return new Answer(raw); };
        Func<string, string, Answer> raise = (name, issue) => send(form(name, issue), eve);
        Func<string, string, Dictionary<string, object>> kept = (name, issue) => Json.Dict(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "raised"), name), issue);
        // Puts a reading in the saved work, as the 7am one would. connectors: null when that part couldn't be read
        Action<string, DateTime, object, int, string[]> reading = (name, when, connectors, reporting, keys) => { var db = (Dictionary<string, object>)Json.Read(work.Kept); var data = Json.Dict(db, "data"); if (!data.ContainsKey("health")) data["health"] = With();
            Json.Dict(data, "health")[name] = With("checkedAt", when.ToString("o"), "devices", 100, "reporting", reporting, "days", 7, "target", 70, "seen", With("7", reporting, "14", 90), "parts", new[] { With("key", "connectors", "got", connectors), With("key", "coverage", "got", 30) }, "fixes", keys.Select(k => With("key", k, "since", when.AddDays(-9).ToString("o"))).ToArray());
            work.Kept = Json.Write(db); open(); };
        const string crm = "connector|CRM";

        var bad = form("Contoso Ltd", crm); bad["token"] = olis; var look = form("Contoso Ltd", crm); look["token"] = anns;
        Check("only SAM Technical can raise one, not even another team's admin or somebody who can only look", send(bad, oli).Code == "denied" && send(look, ann).Code == "denied" && send(form("Contoso Ltd", crm), oli).Code == "signin" && sn.Made == 0);
        Func<string, object, bool> refused = (k, v) => { var q = form("Contoso Ltd", crm); q[k] = v; return send(q, eve).Code == "bad"; };
        Check("a form that isn't right is refused before anything is sent", refused("priority", "9 - Whatever") && refused("group", "Everyone") && refused("title", "  ") && refused("msg", "") && refused("issue", "<script>") && refused("issue", "connector|") && refused("key", "") && sn.Made == 0);
        var cy = who("cy", "CJT", "Customer Journey"); var cq = form("Contoso Ltd", crm); cq["token"] = ask(cy, new object[] { "op", "enter" }).Text("token"); cq["priority"] = "9 - Whatever";
        Check("CJT may raise one too: only the form stops this one", send(cq, cy).Code == "bad" && sn.Made == 0);
        Check("a customer ORBIT has no ServiceNow account for is refused", raise("Nobody Ltd", crm).Code == "account" && sn.Made == 0);
        // A customer never learns their technical health score (23 Dec 2026)
        var scored = new[] { "Technical health 66/100 (amber)", "Their TECHNICAL\u00a0 health is red.", "The health score has dropped.", "Your health rating is amber", "Score: 66", "You scored 66", "Now 66 / 100",
            "Your healthscore is 66", "Their health_score is 66", "Tech health is amber", "Scoring 66 this week", "66 out of 100", "Techn\u00adical health is amber", "Health\u200b score 66" };
        Check("nor can one that says anything about their technical health score, wherever it's written", scored.All(x => new[] { "title", "msg", "notes", "kind", "contact", "assign" }.All(k => refused(k, x))) && refused("notes", "Status: Offline\n\nTechnical health 66/100") && sn.Made == 0);
        var site = form("site:SPE site 1", "duj"); site["notes"] = "Technical health 66/100"; var a0 = send(site, eve);
        Check("not even on a shared server's case, and it says what to do", a0.Code == "bad" && a0.Text("error").StartsWith("Take out their technical health score first") && sn.Made == 0);
        var a = raise("Contoso Ltd", crm); string first = a.Text("case", "number");
        Check("a case is raised and kept with ServiceNow's own number", a.Ok && Regex.IsMatch(first, "^CS[0-9]{7}$") && a.Text("case", "state") == "New" && a.Yes("practice") && !a.Yes("linked") && Json.Str(kept("Contoso Ltd", crm), "by") == "eve" && sn.Made == 1);
        Check("and logged, with the customer", work.Lines.Any(l => l.Action == "CaseRaised" && l.Customer == "Contoso Ltd" && l.Who == "samsync:eve" && l.What.Contains(first)));
        Check("the same problem can't be raised twice", raise("Contoso Ltd", crm).Code == "taken" && sn.Made == 1);
        Check("another of their problems can", raise("Contoso Ltd", "agents|6.x").Ok && Json.Str(kept("Contoso Ltd", crm), "number") == first);
        sn.LoseAnswer = true; a = raise("Litware Inc", "connector|A^active=false^^B"); sn.LoseAnswer = false; int made = sn.Made;
        Check("if ServiceNow's answer is lost, nothing is kept", a.Code == "servicenow" && kept("Litware Inc", "connector|A^active=false^^B") == null && made == 3);
        a = raise("Litware Inc", "connector|A^active=false^^B"); Check("and trying again finds that case instead of making a second", a.Ok && a.Yes("linked") && sn.Made == made);
        a = raise("Contoso Ltd", "connector|Azure (Production)"); Check("one somebody raised by hand is linked too", a.Yes("linked") && a.Text("case", "number") == "CS0019252" && sn.Made == made);
        sn.Broken = true; a = raise("Fabrikam Inc", crm); Check("ServiceNow not answering is explained, and nothing is kept", a.Code == "servicenow" && a.Text("error").StartsWith("ServiceNow") && kept("Fabrikam Inc", crm) == null);
        Check("when ServiceNow can't be asked, the cases stay as they were", s.FollowCases(at) == 0 && Json.Str(kept("Contoso Ltd", crm), "state") == "New"); sn.Broken = false;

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
        at = DateTime.UtcNow.AddMinutes(1); var told = form("Contoso Ltd", crm); told["first"] = "customer"; told["foundAt"] = "2020-01-01T00:00:00Z"; a = send(told, eve);
        string found = Json.Str(Json.List(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "health"), "Contoso Ltd"), "fixes")[0], "since");
        Check("a case keeps when ORBIT found the problem, from the reading and never the page, and who knew first", found != "" && Json.Str(kept("Contoso Ltd", crm), "foundAt") == found && Json.Str(kept("Contoso Ltd", crm), "first") == "customer");
        Check("one raised with no reading, or by a page that doesn't say who knew, leaves both empty", Json.Str(kept("Litware Inc", "connector|A^active=false^^B"), "foundAt") == "" && kept("Litware Inc", "connector|A^active=false^^B").ContainsKey("first") && Json.Str(kept("Litware Inc", "connector|A^active=false^^B"), "first") == "");
        Check("and can be raised again, keeping the first one's number", a.Ok && a.Text("case", "number") != first && a.Joined("case", "before") == first && Json.Str(kept("Contoso Ltd", crm), "closedAt") == "");
        reading("Contoso Ltd", at.AddHours(1), 15, 80, new string[0]); s.FollowCases(at.AddHours(1));
        Check("a problem that goes while its case is open is pointed out", Json.Bool(kept("Contoso Ltd", crm), "gone"));
        Check("and nobody can raise a problem that isn't there", raise("Contoso Ltd", "connector|Gone").Code == "gone");
        at = at.AddDays(3); reading("Contoso Ltd", at.AddHours(1), 15, 80, new string[0]); s.FollowCases(at); s.FollowCases(at);
        Check("closed and the problem gone means it's fixed", Json.Str(kept("Contoso Ltd", crm), "check") == "fixed" && !kept("Contoso Ltd", crm).ContainsKey("gone"));
        reading("Contoso Ltd", at.AddDays(1), 5, 80, new[] { crm }); n = s.FollowCases(at);
        Check("if it comes back later that's a new problem, with a new case", n == 0 && Json.Str(kept("Contoso Ltd", crm), "check") == "fixed" && raise("Contoso Ltd", crm).Ok);
        var older = Json.List(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "raisedPast"), "Contoso Ltd");
        Check("a case a newer one has replaced still knows both", older.Count == 2 && older.Any(c => Json.Str(c, "foundAt") == found && Json.Str(c, "first") == "customer"));
        // Team Day (22 Dec 2026): the page only keeps the newest case for each problem, but all of them were raised
        ask(ann, new object[] { "op", "teamday", "token", anns }); var counted = ((System.Collections.IEnumerable)((Dictionary<string, object>)Json.Read(raw))["raised"]).Cast<System.Collections.IEnumerable>().Select(c => c.Cast<object>().Select(x => x as string).ToArray()).ToList();
        int newest = Json.Dict((Dictionary<string, object>)Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "raised").Values.OfType<Dictionary<string, object>>().Sum(c => c.Count);
        Check("Team Day counts every case ORBIT raised, even ones a newer case has replaced", counted.Count == newest + 2 && counted.Count(c => c[2] == "fixed") == 1 && counted.Count(c => c[2] == "still") == 1);
        Check("with the days they were raised and closed, and nothing else about them", counted.All(c => c.Length == 5 && Regex.IsMatch(c[0], "^\\d{4}-\\d\\d-\\d\\d$") && (c[1] == "" || Regex.IsMatch(c[1], "^\\d{4}-\\d\\d-\\d\\d$"))) && counted.Any(c => c[1] == "") && !raw.Contains("CS0"));
        Check("and the day ORBIT found the problem and who knew first, last, so a page that only knows the first three still works", counted.Count(c => c[4] == "customer" && Regex.IsMatch(c[3], "^\\d{4}-\\d\\d-\\d\\d$") && string.CompareOrdinal(c[3], c[0]) < 0) == 1 && counted.Any(c => c[3] == "" && c[4] == ""));

        cq = form("Fabrikam Inc", crm); cq["token"] = ask(cy, new object[] { "op", "enter" }).Text("token"); bool theirs = send(cq, cy).Ok && Json.Str(kept("Fabrikam Inc", crm), "team") == "cjt" && Json.Str(kept("Contoso Ltd", crm), "team") == "tech"; ask(ann, new object[] { "op", "teamday", "token", anns });
        Check("one Customer Journey raised is kept, but Team Day is only about SAM Technical", theirs && ((System.Collections.IEnumerable)((Dictionary<string, object>)Json.Read(raw))["raised"]).Cast<object>().Count() == counted.Count);

        // Their own target decides whether too few devices are reporting, whatever the reading thought
        reading("Contoso Ltd", at.AddDays(1), 5, 80, new string[0]); Check("80% reporting is fine against 70%", raise("Contoso Ltd", "coverage|inventory").Code == "gone");
        ask(eve, new object[] { "op", "save", "token", eves, "store", "rules", "key", "Contoso Ltd", "value", With("target", 85, "days", 7) }); Check("but not for a customer whose own target is 85%", raise("Contoso Ltd", "coverage|inventory").Ok);

        var missing = (Dictionary<string, object>)Json.Read(work.Kept); Json.Dict(Json.Dict(Json.Dict(Json.Dict(missing, "data"), "raised"), "Contoso Ltd"), "coverage|inventory")["id"] = new string('1', 32); work.Kept = Json.Write(missing); open();
        s.FollowCases(at); s.FollowCases(at); bool patient = Json.Str(kept("Contoso Ltd", "coverage|inventory"), "closedAt") == ""; s.FollowCases(at);
        Check("a case that disappears from ServiceNow is let go after three looks, not one", patient && Json.Str(kept("Contoso Ltd", "coverage|inventory"), "state") == "Not in ServiceNow");

        var duj = form("site:SPE site 2", "duj"); duj["msg"] = ""; a = send(duj, eve);
        Check("a shared server's case is ours, with no message to a customer", a.Ok && sn.OurAccount != "" && send(form("site:SPE site 2", crm), eve).Code == "bad");
        work.Fail = true; a = raise("Adventure Works", crm); work.Fail = false; made = sn.Made; Check("a case that couldn't be saved here is found again next time", a.Code == "disk" && raise("Adventure Works", crm).Yes("linked") && sn.Made == made);
        reading("Tailspin Toys", at, 5, 80, new[] { crm });
        s.Cases = null; Check("with nowhere to raise them, the pages are told and the service says no", !ask(eve, new object[] { "op", "sync", "token", eves }).Yes("me", "raise") && raise("Tailspin Toys", crm).Code == "denied" && s.FollowCases(at) == 0);
        // Next to SAMSync: the request goes on the "not sent" list, and no case is made up
        var listed = new List<(string Customer, NewCase Case)>(); s.NotSent = (customer, asked) => listed.Add((customer, asked)); made = sn.Made;
        var usual = form("Tailspin Toys", crm); usual["first"] = "us"; usual["msg"] = "Hi Sarah,\n\nDuring our routine health check, our SAM Technical team found that only 60% of your devices have sent inventory in the last 7 days, against a target of 70%.\n\nThis case was raised from ORBIT on your behalf by Eve, SAM Technical, Softcat."; usual["notes"] = "Release: 7.12.1 (latest 7.14.0)\nLast heartbeat: 3 days ago\nAgent 6.5: 85 of 100 devices";
        a = send(usual, eve);
        Check("with no practice ServiceNow, a case is only saved for review", a.Ok && a.Yes("notSent") && listed.Count == 1 && listed[0].Customer == "Tailspin Toys" && listed[0].Case.Title == "It broke" && listed[0].Case.Team == "tech" && sn.Made == made && kept("Tailspin Toys", crm) == null);
        Check("the facts a customer needs are let through, and the request says when ORBIT found it and who knew first", listed[0].Case.Message.Contains("routine health check") && listed[0].Case.FoundAt == at.AddDays(-9).ToString("o") && listed[0].Case.First == "us");
        usual["first"] = "nobody"; Check("anything else about who knew first is left out", send(usual, eve).Ok && listed.Count == 2 && listed[1].Case.First == "");
        s.NotSent = (customer, asked) => throw new ServiceNowException("Add a ServiceNow connection in the Admin console first.");
        Check("and says why when it can't be saved", raise("Tailspin Toys", crm).Code == "servicenow");
    }

    // Review packs (ReviewPack.cs)
    static void Packs()
    {
        Section("Review packs");
        Check("today is the London day: 23:30 UTC in summer is already tomorrow, in winter it isn't (issue #673)",
            OrbitStore.UkDay(new DateTime(2026, 6, 15, 23, 30, 0, DateTimeKind.Utc)) == "2026-06-16" && OrbitStore.UkDay(new DateTime(2026, 12, 15, 23, 30, 0, DateTimeKind.Utc)) == "2026-12-15");
        var work = new Shared(); var s = new OrbitStore(work, "samsync");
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
        Check("it has where they are, the plan, and where they could be", html.Contains("are now, and where they could be</h2>") && html.Contains("<s>2</s> &rarr; 0") && html.Contains("With Softcat's help") && !html.Contains("Since the last review"));
        Func<string, bool> scored = t => Regex.IsMatch(Regex.Replace(t, "<style>.*?</style>|<[^>]+>", " ", RegexOptions.Singleline), @"\b(scor(e|es|ed|ing)|target|points?|72|90|83|61|technical health|healthy|critical)\b", RegexOptions.IgnoreCase);
        Check("customers read it, so it never has their score, or a hint that there is one", !scored(html));
        var older = good(); ((Dictionary<string, object>[])older["plan"])[0]["why"] = "Reaches the 70% reporting target"; Check("nor do the reasons in one saved before that was the rule", !scored(ReviewPack.Inside("X", older)) && !scored(ReviewPack.Page("X", older)));
        var paper = work.Lines.Last(x => x.Action == "PackSaved").Paper;
        Check("a copy goes with it for SAMSync's documents", paper != null && paper.Version == 1 && paper.Html.StartsWith("<!DOCTYPE html>") && paper.Id.ToString() == Json.Str(kept()[0], "id") && !a.Yes("filed"));
        string first = Json.Str(kept()[0], "id"); save(ann, anns, good());
        Check("another the same day is a new version, not a second pack", kept().Count == 1 && Json.Str(kept()[0], "id") == first && work.Lines.Last(x => x.Paper != null).Paper.Version == 2);
        Check("anyone signed in can open it, as it was", ask(eve, new object[] { "op", "pack.open", "token", eves, "key", "X <i>Ltd", "id", first }).Text("html").Contains("With Softcat's help") && ask(eve, new object[] { "op", "pack.open", "token", eves, "key", "X <i>Ltd", "id", "nope" }).Code == "gone");
        Check("the pages get the short version", ask(eve, new object[] { "op", "sync", "token", eves, "rev", 0 }).Ok && raw.Contains("\"packs\"") && !raw.Contains("2 of 3 not working fully"));

        var since = good(); since["since"] = With("at", "2026-09-01T09:00:00Z", "was", 61, "items", new[] { With("what", "Job one", "state", "done"), With("what", "Job two", "state", "open"), With("what", "Job three", "state", "unknown") });
        html = save(ann, anns, since).Text("html");
        paper = work.Lines.Last(x => x.Paper != null).Paper;
        Check("issue #533: it leaves a review pack summary for Sync's activities, with only the pack's own headline points", paper.Kind == "Review pack" && paper.Summary.Contains("version " + paper.Version)
            && !scored(paper.Points) && paper.Points.StartsWith("Connectors to fix: 2, 0 with the plan done.") && paper.Points.Contains("Top actions: Fix the <b>A</b> connector.") && paper.Points.Contains("1 of 3 agreed jobs done"));
        Check("the next review says what got done, and never claims what it couldn't check", !scored(html) && html.Contains("1 of 3</b> agreed jobs done since 1 September 2026") && html.Contains("Still to do") && html.Contains("Couldn't check this time"));

        Func<string, object, bool> refused = (k, v) => { var p = good(); p[k] = v; return save(ann, anns, p).Code == "bad"; };
        Check("anything that isn't a pack is refused", refused("score", 101) && refused("score", "72<x>") && refused("to", 10) && refused("parts", new object[0]) && refused("plan", Enumerable.Repeat(With("what", "x", "at", 80), 41).ToArray())
            && refused("plan", new[] { With("what", "", "at", 80) }) && refused("since", With("at", "never", "was", 60)) && refused("since", With("at", "2026-09-01", "was", 60, "items", new[] { With("what", "x", "state", "\"><script>") })) && save(ann, anns, "x").Code == "bad");
        Check("it can't be saved round the side", ask(ann, new object[] { "op", "save", "token", anns, "store", "packs", "key", "X Ltd", "value", With() }).Code == "bad");
        int had = kept().Count; work.Fail = true; bool no = save(ann, anns, good()).Code == "disk"; work.Fail = false; Check("a pack that couldn't be saved says so, and changes nothing", no && kept().Count == had);
        // Reviews on other days: only the latest few are kept
        var db = (Dictionary<string, object>)Json.Read(work.Kept); Json.Dict(db, "packs")["X <i>Ltd"] = Enumerable.Range(1, 4).Select(i => { var p = new Dictionary<string, object>(kept()[0]); p["id"] = Guid.NewGuid().ToString(); p["at"] = "2026-0" + (9 - i) + "-01T09:00:00Z"; return p; }).ToList();
        work.Kept = Json.Write(db); s = new OrbitStore(work, "samsync"); anns = ask(ann, new object[] { "op", "enter" }).Text("token"); save(ann, anns, good());
        Check("only the latest four are kept, newest first", kept().Count == 4 && !Json.Str(kept()[0], "at").StartsWith("2026-08") && Json.Str(kept()[1], "at").StartsWith("2026-08") && Json.Str(kept()[3], "at").StartsWith("2026-06"));
    }

    // Issue #91: the connector platform stores each customer's Snow Atlas reading, and ORBIT scores it
    static void Stored()
    {
        Section("Scoring the readings the connector platform stored");
        var work = new Shared(); var s = new OrbitStore(work, "samsync");
        var engine = new OrbitEngine(engineFolder);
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
        // Issue #548: licence drift rides along next to the score and never moves it
        var drift = new List<Dictionary<string, object>> { With("publisher", "Contoso Software", "shortfall", 30, "was", 5, "since", "2026-11-17") };
        s.TakeStored(new List<StoredReading> { one("f1", "Drift Ltd", tuesday, reading(400, 300)), one("f2", "Steady Ltd", tuesday, reading(400, 300)) }, engine.ScoreStored, tuesday);
        s.TakeStored(new List<StoredReading> { new StoredReading { CheckId = "f3", Name = "Drift Ltd", CheckedAt = tuesday.AddHours(1), Reading = reading(400, 300), LicenceDrift = drift }, one("f2", "Steady Ltd", tuesday, reading(400, 300)) }, engine.ScoreStored, tuesday);
        var drifted = Json.Dict(health(), "Drift Ltd"); var steady = Json.Dict(health(), "Steady Ltd");
        Check("licence drift is kept next to the score, which it doesn't change", Json.List(drifted, "licenceDrift").Count == 1 && Json.Int(Json.List(drifted, "licenceDrift")[0], "shortfall") == 30
            && Json.Int(drifted, "score") == Json.Int(steady, "score") && Json.List(steady, "licenceDrift").Count == 0);
        // Issue #553: so does the customer's feedback
        var said = With("npsAnswers", 4, "nps", -50, "csatAnswers", 0, "csat", null, "last", "2026-12-01");
        s.TakeStored(new List<StoredReading> { new StoredReading { CheckId = "f4", Name = "Drift Ltd", CheckedAt = tuesday.AddHours(2), Reading = reading(400, 300), Surveys = said }, one("f2", "Steady Ltd", tuesday, reading(400, 300)) }, engine.ScoreStored, tuesday);
        var felt = Json.Dict(health(), "Drift Ltd");
        Check("customer feedback is kept next to the score, which it doesn't change", Json.Int(Json.Dict(felt, "surveys"), "nps") == -50
            && Json.Int(felt, "score") == Json.Int(Json.Dict(health(), "Steady Ltd"), "score") && Json.Dict(Json.Dict(health(), "Steady Ltd"), "surveys") == null);
        Check("a stored reading isn't trusted as JSON unless it is an object", StoredReadings.Parse("[1,2]") == null && StoredReadings.Parse("not json") == null && StoredReadings.Parse("") == null && StoredReadings.Parse("{\"total\":1}") != null);
    }

    // When ORBIT found each problem and when it went (Found in OrbitStore.cs), for Team Day (23 Dec 2026)
    static void Found()
    {
        Section("When ORBIT found each problem, and when it went");
        var work = new Shared(); var s = new OrbitStore(work, "samsync"); Visitor eve = Someone("eve", "Admin", "SAM Technical"); int id = 0; DateTime start = DateTime.UtcNow.Date.AddDays(-60).AddHours(9);
        Func<object[], Answer> ask = q => { raw = s.Handle(Json.Write(With(q)), eve); return new Answer(raw); }; string token = ask(new object[] { "op", "enter" }).Text("token");
        Func<int, string> on = d => start.AddDays(d).ToString("o"), day = d => start.AddDays(d).ToString("yyyy-MM-dd");
        // One reading, already scored: how many of 100 devices are reporting, the problems in it, and whether the connectors could be read. Coverage's own problem is added, as the engine does
        Action<string, string, int, int, bool, string[]> take = (account, name, d, reporting, connectors, keys) => s.TakeStored(new List<StoredReading> { new StoredReading { CheckId = "f" + ++id, AccountId = account, Name = name, CheckedAt = start.AddDays(d), Reading = With("score", 60, "devices", 100, "reporting", reporting, "days", 7, "target", 70, "seen", With("7", reporting),
            "parts", new[] { With("key", "coverage", "max", 40, "got", 20), With("key", "connectors", "max", 15, "got", connectors ? (object)5 : null), With("key", "agents", "max", 15, "got", 10) },
            "fixes", keys.Concat(reporting < 70 ? new[] { "coverage|inventory" } : reporting < 100 ? new[] { "coverage|unscanned" } : new string[0]).Select(k => With("key", k, "text", "t", "points", 5)).ToArray()) } },
            (all, at) => all.ToDictionary(x => x.Key, x => new Dictionary<string, object>(x.Value)), start);
        Func<Dictionary<string, object>> saved = () => (Dictionary<string, object>)Json.Read(work.Kept);
        Func<string, string, string> since = (name, k) => Json.List(Json.Dict(Json.Dict(Json.Dict(saved(), "data"), "health"), name), "fixes").Where(f => Json.Str(f, "key") == k).Select(f => Json.Str(f, "since")).FirstOrDefault();
        // Everything kept for one problem, as "found gone": the days since the first reading
        Func<string, string, string> log = (key, k) => string.Join(", ", Json.List(Json.Dict(Json.Dict(saved(), "problems"), key), "list").Where(p => Json.Str(p, "k") == k).Select(p => string.Join(" ", new[] { "from", "to" }.Select(x => Json.Str(p, x) == "" ? "open" : (DateTime.Parse(Json.Str(p, x), null, System.Globalization.DateTimeStyles.RoundtripKind) - start).TotalDays.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        const string crm = "connector|CRM", low = "coverage|inventory";

        take("", "Northwind Ltd", 0, 60, true, new[] { crm });
        Check("a problem is found when a reading first shows it", since("Northwind Ltd", crm) == on(0) && since("Northwind Ltd", low) == on(0) && log("Northwind Ltd", crm) == "0 open");
        take("", "Northwind Ltd", 1, 60, true, new[] { crm, "agents|6.x" });
        Check("and keeps that day while it's still there, even when others turn up", since("Northwind Ltd", crm) == on(0) && since("Northwind Ltd", low) == on(0) && since("Northwind Ltd", "agents|6.x") == on(1));
        take("", "Northwind Ltd", 2, 60, false, new[] { "agents|6.x" }); string unread = log("Northwind Ltd", crm); s = new OrbitStore(work, "samsync"); token = ask(new object[] { "op", "enter" }).Text("token"); take("", "Northwind Ltd", 3, 60, true, new[] { crm, "agents|6.x" });
        Check("a reading that couldn't read that part neither ends it nor starts it again, not even with ORBIT opened again in between", unread == "0 open" && since("Northwind Ltd", crm) == on(0) && log("Northwind Ltd", crm) == "0 open");
        take("", "Northwind Ltd", 4, 60, true, new[] { "agents|6.x" });
        Check("it's gone when a reading that could look no longer shows it", log("Northwind Ltd", crm) == "0 4" && log("Northwind Ltd", "agents|6.x") == "1 open");
        take("", "Northwind Ltd", 6, 95, true, new[] { crm });
        Check("if it comes back that's a new one, found that day", since("Northwind Ltd", crm) == on(6) && log("Northwind Ltd", crm) == "0 4, 6 open");
        Check("enough devices reporting ends that one too", log("Northwind Ltd", low) == "0 6");
        ask(new object[] { "op", "sync", "token", token, "rev", 0 }); Check("the pages get since with each problem, but not the record", raw.Contains("\"since\"") && !raw.Contains("\"problems\""));

        // SAMSync's account decides who it is, so a new name doesn't start everything again
        string a1 = Guid.NewGuid().ToString(); take(a1, "Contoso Ltd", 0, 100, true, new[] { crm }); take(a1, "Contoso Group", 2, 100, true, new[] { crm });
        Check("a customer renamed in SAMSync keeps theirs", since("Contoso Group", crm) == on(0) && log(a1, crm) == "0 open" && Json.Str(Json.Dict(Json.Dict(saved(), "problems"), a1), "name") == "Contoso Group");

        // Their own target
        Func<string, int, bool> target = (name, t) => ask(new object[] { "op", "save", "token", token, "store", "rules", "key", name, "value", With("target", t, "days", 7) }).Ok;
        target("Fabrikam Ltd", 85); take("", "Fabrikam Ltd", 0, 80, true, new string[0]); target("Fabrikam Ltd", 75); bool passed = since("Fabrikam Ltd", low) == null; target("Fabrikam Ltd", 90);
        Check("moving a customer's target past it and back keeps when it was found", passed && since("Fabrikam Ltd", low) == on(0));
        target("Fabrikam Ltd", 75); take("", "Fabrikam Ltd", 1, 80, true, new string[0]);
        Check("a lower target fixes nothing, so it's forgotten and not counted as gone", since("Fabrikam Ltd", low) == null && log("Fabrikam Ltd", low) == "");
        target("Litware Inc", 85); take("", "Litware Inc", 0, 80, true, new string[0]); target("Litware Inc", 80); take("", "Litware Inc", 1, 90, true, new string[0]);
        Check("but reaching the target it was found with counts, whatever the target is now", log("Litware Inc", low) == "0 1");
        target("Litware Inc", 95); Check("one that's only there because of a new target is found at the next reading, not before", since("Litware Inc", low) == ""); take("", "Litware Inc", 2, 90, true, new string[0]); Check("and then it is", since("Litware Inc", low) == on(2));

        // What Team Day gets
        take("", "Proseware", -330, 100, true, new[] { crm }); take("", "Proseware", -320, 100, true, new string[0]); take("", "Proseware", 0, 100, true, new[] { "extender|HQ", "housekeeping|old" });
        string kept = log("Proseware", crm); Func<List<string>> counted = () => { ask(new object[] { "op", "teamday", "token", token }); return ((IEnumerable)((Dictionary<string, object>)Json.Read(raw))["problems"]).Cast<IEnumerable>().Select(p => string.Join("/", p.Cast<object>())).OrderBy(x => x, StringComparer.Ordinal).ToList(); };
        var rows = counted();
        Check("Team Day gets the customer, the kind of problem, the day it was found and the day it went", rows.Contains("Northwind Ltd/connector/" + day(0) + "/" + day(4)) && rows.Contains("Northwind Ltd/connector/" + day(6) + "/") && rows.Contains("Contoso Group/connector/" + day(0) + "/"));
        Check("but not which connector or server, or anything that's only information", !raw.Contains("CRM") && !raw.Contains("HQ") && !rows.Any(r => r.Contains("housekeeping")) && rows.Count(r => r.Contains("/coverage/")) == 3 && !raw.Contains("unscanned"));
        Check("nor one that went more than a year ago, though it's still kept", kept == "-330 -320" && rows.Where(r => r.StartsWith("Proseware")).SequenceEqual(new[] { "Proseware/extender/" + day(0) + "/" }));
        take("", "Proseware", 81, 100, true, new[] { "extender|HQ" }); Check("a problem is dropped 400 days after it went, but never while it's still there", log("Proseware", crm) == "" && log("Proseware", "extender|HQ") == "0 open");
        ask(new object[] { "op", "save", "token", token, "store", "plats", "key", "Proseware", "value", new string[0] }); Check("one still open for a customer with no reading any more isn't counted, because nobody knows", !counted().Any(r => r.StartsWith("Proseware")));
        ask(new object[] { "op", "save", "token", token, "store", "cust", "key", "Contoso Group", "value", null }); Check("removing a customer removes theirs, by the name they have now", !Json.Dict(saved(), "problems").ContainsKey(a1) && !counted().Any(r => r.StartsWith("Contoso")));
        Check("nobody sees them without signing in", ask(new object[] { "op", "teamday", "token", "made-up" }).Code == "signin" && !raw.Contains("Northwind"));
    }

    // F2 (issue #24): scores go on each account's row in orbit.account_metrics_daily, and health and history come back from there under the account's name today
    static void Owned()
    {
        Section("Scores kept by account in ORBIT's own table");
        string a1 = Guid.NewGuid().ToString(), a2 = Guid.NewGuid().ToString();
        var work = new Tables { Have = With("health", With(), "rules", With(), "logos", With(), "service", With(), "history", With("Twin Ltd", new List<object> { With("d", "2026-12-07", "s", 50) })) };
        var s = new OrbitStore(work, "samsync"); var engine = new OrbitEngine(engineFolder);
        DateTime monday = new DateTime(2026, 12, 14, 7, 0, 0, DateTimeKind.Utc);
        Func<string, string, int, StoredReading> one = (id, account, reporting) => new StoredReading { CheckId = id, AccountId = account, Name = "Twin Ltd", CheckedAt = monday,
            Reading = With("total", 100, "reporting", reporting, "reportingDays", 7, "errors", With(), "agents", With("26.1", reporting)) };
        int n = s.TakeStored(new List<StoredReading> { one("k1", a1, 100), one("k2", a2, 10) }, engine.ScoreStored, monday);
        var scores = work.Lines.Where(d => d.Score != null).Select(d => d.Score).ToList();
        Check("two accounts with one name each get their own score, on their own row for the UK day", n == 2 && scores.Count == 2 && scores.Select(x => x.Account.ToString()).OrderBy(x => x).SequenceEqual(new[] { a1, a2 }.OrderBy(x => x))
            && scores.All(x => x.Day == new DateTime(2026, 12, 14) && x.Value != null) && scores[0].Value != scores[1].Value && work.Lines.All(d => d.Action == null));
        var shown = (Dictionary<string, object>)Json.Read(scores.First(x => x.Account.ToString() == a1).Health);
        Check("the trend counts from the table's history, and the page name is the customer's", Json.Int(shown, "trend") == scores.First(x => x.Account.ToString() == a1).Value - 50 && Json.Str(shown, "name") == "Twin Ltd");
        var saved = (Dictionary<string, object>)Json.Read(work.Kept);
        Check("the saved work's own health and history are left as they were", !Json.Dict(saved, "data").ContainsKey("health") && !saved.ContainsKey("history"));
        Func<string, Dictionary<string, object>> coverage = json => Json.List((Dictionary<string, object>)Json.Read(json), "fixes").First(f => Json.Str(f, "key").StartsWith("coverage|"));
        string low = scores.Select(x => x.Health).First(x => Json.Int((Dictionary<string, object>)Json.Read(x), "reporting") == 10);
        Check("when each problem was found goes to the table with the reading, and the record stays in the saved work, by account", Json.Str(coverage(low), "since") == monday.ToString("o") && Json.Dict(saved, "problems").ContainsKey(a2) && work.Lines.Count == 2);
        // F3: a target, logo or SAM Intelligence month goes to ORBIT's tables with its log line, and the saved work's copy is left alone
        Visitor eve = Someone("eve", "Admin", "SAM Technical"); Func<object[], Answer> ask = q => { raw = s.Handle(Json.Write(With(q)), eve); return new Answer(raw); };
        string token = ask(new object[] { "op", "enter" }).Text("token"); work.Lines.Clear();
        Check("a new target is saved for the tables, with the reading rescored for SAMSync", ask(new object[] { "op", "save", "token", token, "store", "rules", "key", "Twin Ltd", "value", With("target", 90) }).Ok
            && work.Lines.Count == 1 && work.Lines[0].Own != null && work.Lines[0].Own.Store == "rules" && work.Lines[0].Own.Value == "{\"target\":90}" && Json.Int((Dictionary<string, object>)Json.Read(work.Lines[0].Own.Health), "target") == 90);
        Check("still knowing when it was found", Json.Str(coverage(work.Lines[0].Own.Health), "since") == monday.ToString("o"));
        Check("clearing a logo says so", ask(new object[] { "op", "save", "token", token, "store", "logos", "key", "Twin Ltd", "value", null }).Ok && work.Lines.Last().Own.Store == "logos" && work.Lines.Last().Own.Value == null);
        saved = (Dictionary<string, object>)Json.Read(work.Kept);
        Check("and the saved work's own rules and logos are left as they were", !Json.Dict(saved, "data").ContainsKey("rules") && !Json.Dict(saved, "data").ContainsKey("logos"));
        ask(new object[] { "op", "sync", "token", token, "rev", 0 }); Check("the pages get them from the tables", raw.Contains("\"rules\":{\"Twin Ltd\":{\"target\":90}"));
        // F4: next to SAMSync, What's New goes to SAMSync's preferences and people aren't kept in the saved work
        work.Have["news"] = With(); var s4 = new OrbitStore(work, "samsync"); Func<object[], Answer> ask4 = q => new Answer(s4.Handle(Json.Write(With(q)), eve));
        string t4 = ask4(new object[] { "op", "enter" }).Text("token"); work.Lines.Clear();
        Check("news seen goes to the person's SAMSync preferences, and the saved work keeps no people", ask4(new object[] { "op", "news.seen", "token", t4, "seen", "2026-12-20-x" }).Ok
            && work.Lines.Any(d => d.NewsSeen == "2026-12-20-x" && d.Who == eve.Id && d.Action == null) && Json.List((Dictionary<string, object>)Json.Read(work.Kept), "people").Count == 0);
        var bare = new OrbitEngine(engineFolder).ScoreStored(new Dictionary<string, Dictionary<string, object>> { { "x", With("total", 400, "reporting", 390) } }, monday);
        Check("a reading with only its device counts still scores (PostgresTests relies on it)", Json.Int(bare["x"], "score") != null);
        Check("without the tables (a PC, or before db/060) nothing goes to them", new Shared().Lines.Count == 0 && Stores(new Shared()));
        string slmId = Guid.NewGuid().ToString(); var slmWork = new Tables { Have = With("health", With(), "rules", With(), "logos", With(), "service", With(), "history", With()) };
        var slmStore = new OrbitStore(slmWork, "samsync");
        int slmCount = slmStore.TakeStored(new List<StoredReading> { new StoredReading { CheckId = "slm1", AccountId = slmId, Name = "Contoso SLM", CheckedAt = monday, SourcePlatform = "SnowSLM",
            Reading = With("platform", "Snow License Manager", "total", 120, "reporting", 108, "reportingDays", 7, "newestScan", monday.AddHours(-80).ToString("o"), "errors", With(), "agents", With("7.0", 108)) } }, engine.ScoreStored, monday);
        var slmScore = slmWork.Lines.Where(d => d.Score != null).Select(d => d.Score).Single();
        var slmHealth = (Dictionary<string, object>)Json.Read(slmScore.Health);
        Check("a SnowSLM reading keeps sourcePlatform and platform, and uses Snow Inventory Server in scan fixes", slmCount == 1 && slmScore.SourcePlatform == "SnowSLM"
            && Json.Str(slmHealth, "sourcePlatform") == "SnowSLM" && Json.Str(slmHealth, "platform") == "Snow License Manager"
            && Json.List(slmHealth, "fixes").Any(f => Json.Str(f, "key") == "arriving|scans" && Json.Str(f, "text").Contains("Snow Inventory Server")));
    }
    static bool Stores(Shared work)
    {
        var s = new OrbitStore(work, "samsync");
        s.TakeStored(new List<StoredReading> { new StoredReading { CheckId = "x", AccountId = Guid.NewGuid().ToString(), Name = "Solo Ltd", CheckedAt = DateTime.UtcNow, Reading = With("total", 10, "reporting", 10, "reportingDays", 7, "errors", With(), "agents", With("26.1", 10)) } },
            new OrbitEngine(engineFolder).ScoreStored, DateTime.UtcNow);
        return !work.Lines.Any(d => d.Score != null) && Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "health").ContainsKey("Solo Ltd");
    }

    // There's only one score (22 Dec 2026): what ORBIT saves, which SAMSync shows, is what ORBIT's own pages show, even for a customer with their own target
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
        var work = new Shared(); var s = new OrbitStore(work, "samsync"); var engine = new OrbitEngine(engineFolder);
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
        Check("a target is only a share of devices and a window: anything else, or a value no page offers, is refused and changes nothing",
            new object[] { With("target", 95, "days", 7, "extra", "x"), With("target", 0), With("target", 101), With("target", "95"), With("days", 10), With("note", "x") }.All(v => rule(v).Code == "bad") && kept("target") == "95");
        Check("taking it off puts the standard score back", rule(null).Ok && kept("score") == standard && kept("target") == "70" && kept("base") == "");
    }

    // One person next to SAMSync, as the admin console has set them up
    static Visitor Someone(string n, string role, string team) { return new Visitor { Id = "samsync:" + n, Email = n + "@x.example", Name = n, Role = role, Team = team }; }

    // Over time, on a customer's page: the score saved each day
    static void Past()
    {
        Section("A customer's score over time");
        var work = new Shared(); var s = new OrbitStore(work, "samsync"); var engine = new OrbitEngine(engineFolder); Visitor ann = Someone("ann", "ReadOnly", "SAM Technical");
        Func<object[], Answer> ask = q => { raw = s.Handle(Json.Write(With(q)), ann); return new Answer(raw); };
        Func<DateTime, int, StoredReading> read = (at, reporting) => new StoredReading { CheckId = at.ToString("dd"), Name = "Northwind Ltd", CheckedAt = at, Reading = With("total", 400, "reporting", reporting, "reportingDays", 7, "seen", With("7", reporting, "14", 390, "30", 395), "errors", With(), "agents", With("26.1", reporting)) };
        DateTime monday = new DateTime(2026, 12, 14, 7, 0, 0, DateTimeKind.Utc);
        s.TakeStored(new List<StoredReading> { read(monday, 120) }, engine.ScoreStored, monday); s.TakeStored(new List<StoredReading> { read(monday.AddDays(1), 380) }, engine.ScoreStored, monday.AddDays(1));
        string token = ask(new object[] { "op", "enter" }).Text("token"); var a = ask(new object[] { "op", "history", "token", token, "key", "Northwind Ltd" }); var days = Json.List((Dictionary<string, object>)Json.Read(raw), "days");
        Check("somebody who can only look can see every day's score, oldest first", a.Ok && days.Count == 2 && Json.Str(days[0], "d") == "2026-12-14" && Json.Str(days[1], "d") == "2026-12-15" && Json.Int(days[0], "s") < Json.Int(days[1], "s"));
        Func<Dictionary<string, object>, string> cov = d => Json.Str(Json.Dict(d, "p"), "coverage");
        Check("each day keeps its parts' points, so the page can say what moved the score (#546)", days.All(d => cov(d) != "") && double.Parse(cov(days[0]), System.Globalization.CultureInfo.InvariantCulture) < double.Parse(cov(days[1]), System.Globalization.CultureInfo.InvariantCulture));
        Check("and the note of each part that changed: all of them on the first day, then only the ones that moved", Json.Dict(days[0], "n").Count == Json.Dict(days[0], "p").Count
            && Json.Str(Json.Dict(days[1], "n"), "coverage").Contains("95% of 400") && !Json.Dict(days[1], "n").ContainsKey("arriving"));
        Check("and which points it was scored with, and nothing else", days.All(d => Json.Int(d, "w") == TechHealth.PointsSet && d.Keys.All(k => k == "d" || k == "s" || k == "p" || k == "n" || k == "w")));
        Check("a customer with no scores yet, or that isn't there, has an empty list", ask(new object[] { "op", "history", "token", token, "key", "Nobody Ltd" }).Ok && raw.Contains("\"days\":[]") && ask(new object[] { "op", "history", "token", token }).Ok && raw.Contains("\"days\":[]"));
        Check("nobody sees them without signing in", ask(new object[] { "op", "history", "token", "made-up", "key", "Northwind Ltd" }).Code == "signin" && !raw.Contains("days"));
        ask(new object[] { "op", "sync", "token", token, "rev", 0 }); Check("they aren't sent with everything else", raw.Contains("Northwind Ltd") && !raw.Contains("2026-12-14\""));
        for (int i = 2; i < 5; i++) s.TakeStored(new List<StoredReading> { read(monday.AddDays(i), i == 4 ? 120 : 380) }, engine.ScoreStored, monday.AddDays(i));
        ask(new object[] { "op", "teamday", "token", token }); var moved = Json.List(Json.Dict((Dictionary<string, object>)Json.Read(raw), "scores"), "Northwind Ltd");
        Check("Team Day gets only the days a score changed", string.Join(" ", moved.Select(d => Json.Str(d, "d"))) == "2026-12-14 2026-12-15 2026-12-18");
        // What the search bar says changed since yesterday: the last working day's own score, so Friday's on a Monday, and nothing when none was saved that day
        Func<string> dayBefore = () => Json.Str(Json.Dict(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "health"), "Northwind Ltd"), "past"), "day");
        Func<int, string> scoreOf = n => Json.Str(Json.List(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "history"), "Northwind Ltd").FirstOrDefault(d => Json.Str(d, "d") == monday.AddDays(n).ToString("yyyy-MM-dd")), "s");
        string friday = scoreOf(4), thursday = scoreOf(3); bool sinceThursday = dayBefore() == thursday && friday != thursday;
        s.TakeStored(new List<StoredReading> { read(monday.AddDays(6), 380) }, engine.ScoreStored, monday.AddDays(6)); bool sunday = dayBefore() == friday;
        s.TakeStored(new List<StoredReading> { read(monday.AddDays(7), 200) }, engine.ScoreStored, monday.AddDays(7)); bool next = dayBefore() == friday && scoreOf(6) != friday;
        s.TakeStored(new List<StoredReading> { read(monday.AddDays(9), 200) }, engine.ScoreStored, monday.AddDays(9));
        Check("a reading comes with the score from the last working day: Friday's on a Sunday and a Monday", sinceThursday && sunday && next);
        Check("and with none when that day has no score, so an older one is never called yesterday's", dayBefore() == "");
        // What the Monday meeting compares with: on a Monday, week is only since yesterday, so last goes back to before the Monday before
        Func<string, string> pastOf = k => Json.Str(Json.Dict(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "health"), "Northwind Ltd"), "past"), k); bool tooSoon = pastOf("last") == "" && pastOf("week") == scoreOf(6);
        s.TakeStored(new List<StoredReading> { read(monday.AddDays(14), 380) }, engine.ScoreStored, monday.AddDays(14));
        Check("and with the score from before last Monday, for the Monday meeting, or none when it wasn't scored yet", tooSoon && pastOf("last") == scoreOf(6) && pastOf("week") == scoreOf(9) && scoreOf(6) != scoreOf(9));
    }

    // "I'll take it" on SAM Technical's Team actions (25 Dec 2026)
    static void Takes()
    {
        Section("Taking a ticket nobody has");
        var work = new Shared(); var s = new OrbitStore(work, "samsync"); Visitor ana = Someone("ana", "Consultant", "SAM Technical"), ben = Someone("ben", "Consultant", "SAM Technical"), oli = Someone("oli", "Admin", "Delivery"), dee = Someone("dee", "Consultant", "Delivery");
        Func<Visitor, object[], Answer> ask = (v, q) => { raw = s.Handle(Json.Write(With(q)), v); return new Answer(raw); };
        var tokens = new[] { ana, ben, oli, dee }.ToDictionary(v => v.Id, v => ask(v, new object[] { "op", "enter" }).Text("token"));
        Func<Visitor, string, object, Answer> take = (v, key, value) => ask(v, new object[] { "op", "save", "token", tokens[v.Id], "store", "takes", "key", key, "value", value });
        Func<string, string> has = key => Json.Str(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "takes"), key), "who");
        Check("somebody in SAM Technical can take one, in their own name", take(ana, "CS0010001", true).Ok && has("CS0010001") == ana.Name);
        ask(ben, new object[] { "op", "sync", "token", tokens[ben.Id], "rev", 0 }); Check("and the whole team sees it", raw.Contains("\"takes\":{\"CS0010001\":{"));
        var late = take(ben, "CS0010001", true); Check("the next person is told who has it", late.Code == "again" && raw.Contains(ana.Name) && has("CS0010001") == ana.Name);
        Check("nobody can put one in somebody else's name, or save anything else", new object[] { With("who", ben.Name), ben.Name, false, 1 }.All(v => take(ana, "CS0010002", v).Code == "bad") && has("CS0010002") == "");
        Check("only a real case number", new[] { "Contoso Ltd", "CS1", "CS0010001\n", "CS00<b>1", "0010001" }.All(k => take(ana, k, true).Code == "bad"));
        Check("another team can't take one", take(dee, "CS0010003", true).Code == "denied" && take(dee, "CS0010001", null).Code == "denied");
        Check("only whoever has it, or an admin, can put it back", take(ben, "CS0010001", null).Code == "again" && take(ana, "CS0010001", null).Ok && has("CS0010001") == "" && take(ben, "CS0010001", true).Ok && take(oli, "CS0010001", null).Ok && has("CS0010001") == "");
        var lines = work.Lines.Where(l => l.Action.StartsWith("Ticket")).Select(l => l.What).ToList(); Check("each one is in the log", lines.Count == 4 && lines[0] == "Is taking CS0010001" && lines[1] == "Put back CS0010001");
    }
    // The jobs agreed at SAM Technical's Monday meeting, and who's asking for help (28 Dec 2026)
    static void Monday()
    {
        Section("Jobs from the Monday meeting");
        var work = new Shared(); var s = new OrbitStore(work, "samsync"); Visitor ana = Someone("ana", "Consultant", "SAM Technical"), ben = Someone("ben", "Consultant", "SAM Technical"), cat = Someone("cat", "CJT", "Customer Journey"), oli = Someone("oli", "Admin", "Delivery"), dee = Someone("dee", "Consultant", "Delivery");
        Func<Visitor, object[], Answer> ask = (v, q) => { raw = s.Handle(Json.Write(With(q)), v); return new Answer(raw); };
        var tokens = new[] { ana, ben, cat, oli, dee }.ToDictionary(v => v.Id, v => ask(v, new object[] { "op", "enter" }).Text("token"));
        Func<Visitor, string, object, Answer> save = (v, key, value) => ask(v, new object[] { "op", "save", "token", tokens[v.Id], "store", "monday", "key", key, "value", value });
        Func<string, Dictionary<string, object>> has = key => Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "monday"), key);
        Func<string, bool, Dictionary<string, object>> job = (who, done) => With("t", "Chase the server list", "c", "Contoso Ltd", "on", "proj:1", "who", who, "help", false, "done", done);
        Check("SAM Technical can write one down, and who wrote it and when come from the service", save(ana, "mjob0000001", job("Ben", false)).Ok && Json.Str(has("mjob0000001"), "by") == ana.Name && Json.Str(has("mjob0000001"), "at").Length > 18 && !has("mjob0000001").ContainsKey("doneBy"));
        ask(ben, new object[] { "op", "sync", "token", tokens[ben.Id], "rev", 0 }); Check("and the whole team sees it", raw.Contains("\"monday\":{\"mjob0000001\":{") && raw.Contains("Chase the server list"));
        Check("somebody else can tick it off, in their own name, and it still says who wrote it", save(ben, "mjob0000001", job("Ben", true)).Ok && Json.Str(has("mjob0000001"), "doneBy") == ben.Name && Json.Str(has("mjob0000001"), "by") == ana.Name);
        string when = Json.Str(has("mjob0000001"), "doneAt"); Check("changing it later doesn't change who finished it, or when", save(cat, "mjob0000001", job("Ana", true)).Ok && Json.Str(has("mjob0000001"), "doneBy") == ben.Name && Json.Str(has("mjob0000001"), "doneAt") == when);
        Check("and it can be put back", save(cat, "mjob0000001", job("Ben", false)).Ok && !has("mjob0000001").ContainsKey("doneBy"));
        var late = ask(ana, new object[] { "op", "save", "token", tokens[ana.Id], "store", "monday", "key", "mjob0000001", "value", job("Ana", false), "was", job("Ana", true) }); Check("an old page can't undo what somebody has just changed", late.Code == "again" && Json.Str(has("mjob0000001"), "who") == "Ben");
        Check("another team can't change them", save(dee, "mjob0000002", job("", false)).Code == "denied" && save(dee, "mjob0000001", null).Code == "denied" && has("mjob0000002") == null);
        Func<string, object, bool> refused = (k, v) => { var j = job("", false); if (v == null) j.Remove(k); else j[k] = v; return save(ana, "mjob0000003", j).Code == "bad"; };
        Check("only the six things a job has, each the right kind, are kept", refused("t", "") && refused("t", "  ") && refused("t", new string('x', 201)) && refused("t", "a <b>") && refused("t", "two\nlines") && refused("t", 5) && refused("c", new string('x', 201)) && refused("on", new string('x', 161)) && refused("who", new string('x', 81)) && refused("help", "yes") && refused("done", 1) && refused("done", null) && refused("by", "Ben") && refused("doneAt", "2026-01-01") && has("mjob0000003") == null);
        Check("only letters the page makes up", new[] { "Contoso Ltd", "short", "mjob0000001\n", "MJOB0000001", new string('m', 25) }.All(k => save(ana, k, job("", false)).Code == "bad"));
        Check("only whoever added it, or an admin, can take it off", save(ben, "mjob0000001", null).Code == "denied" && save(ana, "mjob0000001", null).Ok && has("mjob0000001") == null && save(ana, "mjob0000004", job("", false)).Ok && save(oli, "mjob0000004", null).Ok);
        var lines = work.Lines.Where(l => l.Action.StartsWith("Monday")).ToList(); Check("each one is in the log, but never what was typed", lines.Count >= 7 && lines[0].What == "Added a job from the Monday meeting" && lines[1].Action == "MondayDone" && lines.Any(l => l.Action == "MondayRemoved") && !lines.Any(l => l.What.Contains("server list")));
    }
    // Team colours (22 Dec 2026: only an admin can see or change them)
    static void Looks()
    {
        Section("Team colours, changed by an admin for everyone");
        var work = new Shared(); var s = new OrbitStore(work, "samsync"); Visitor oli = Someone("oli", "Admin", "Delivery"), eve = Someone("eve", "Consultant", "SAM Technical");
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

    // What SAM Intelligence ticks off, and what's decided in a workshop (22 Dec 2026). IsService in OrbitStore.cs says what may be kept
    static void Service()
    {
        Section("SAM Intelligence's work for a managed customer, saved for everyone");
        var work = new Shared(); var s = new OrbitStore(work, "samsync"); Visitor ivy = Someone("ivy", "Consultant", "SAM Intelligence"), eve = Someone("eve", "Consultant", "SAM Technical"), ann = Someone("ann", "ReadOnly", "SAM Intelligence"), oli = Someone("oli", "Admin", "Delivery");
        Func<Visitor, object[], Answer> ask = (v, q) => { raw = s.Handle(Json.Write(With(q)), v); return new Answer(raw); };
        var tokens = new[] { ivy, eve, ann, oli }.ToDictionary(v => v, v => ask(v, new object[] { "op", "enter" }).Text("token")); const string who = "Fabrikam Inc", job = "find|Adobe Acrobat Pro";
        Func<Visitor, object, Answer> save = (v, value) => ask(v, new object[] { "op", "save", "token", tokens[v], "store", "service", "key", who, "value", value });
        Func<string> saved = () => Json.Write(Json.Dict(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "service"), who));
        Func<Dictionary<string, object>> asked = () => With("k", job, "ask", "Renew Adobe with fewer licences?", "why", "Nobody uses them.", "doing", "Renew Adobe with fewer licences", "tag", new object[] { "£6,800 to save", "g" }, "save", 6800);
        Func<Dictionary<string, object>> shop = () => With("list", new object[] { asked() }, "picks", With(job, With("yes", true, "who", "Priya Shah", "when", "2027-01-15")), "next", "2027-01-19", "held", true, "i", 4, "step", 0, "was", 73, "now", 87);
        Func<Dictionary<string, object>> good = () => With("m", "2026-12", "did", With("call", "2026-12-22", "buy.wait", "2026-12-20", "elp|Adobe", "2026-12-21"), "own", With("Adobe Acrobat Pro", With("who", "Priya Shah", "by", "2027-01-15"), "Oracle Java SE", With("left", "2026-12-22"), "Visio Plan 2", With("done", "2026-12-22")), "next", "2027-01-19", "ws", shop());
        Check("SAM Intelligence can save it, and so can an admin", save(ivy, good()).Ok && saved().Contains("Priya Shah") && save(oli, good()).Ok);
        ask(eve, new object[] { "op", "sync", "token", tokens[eve], "rev", 0 }); Check("and everybody gets it", raw.Contains("\"service\":{\"" + who + "\":{") && raw.Contains("Oracle Java SE"));
        Check("no other team can change or clear it, or somebody who can only look", new object[] { good(), null }.All(v => save(eve, v).Code == "denied" && save(ann, v).Code == "denied") && saved().Contains("Priya Shah"));
        // Each one takes a good one and changes one thing about it. where: which part, what: its name, value: what it's changed to
        Func<string, string, object, bool> refused = (where, what, value) =>
        {
            var v = good(); var ws = Json.Dict(v, "ws"); var item = asked();
            var part = where == "" ? v : where == "ws" ? ws : where == "item" ? item : where == "pick" ? Json.Dict(Json.Dict(ws, "picks"), job) : Json.Dict(v, where);
            part[what] = value; if (where == "item") ws["list"] = new object[] { item };
            return save(ivy, v).Code == "bad";
        };
        Check("only real days are kept", refused("did", "call", "yesterday") && refused("did", "call", "2026-02-31") && refused("did", "call", "2026-12-22\n") && refused("did", "call", 5) && refused("", "next", "Tuesday") && refused("", "m", "2026-13") && refused("", "m", null) && refused("ws", "next", "soon") && refused("pick", "when", "later"));
        Check("only things ORBIT knows can be ticked off", refused("did", "score", "2026-12-22") && refused("did", "elp|", "2026-12-22") && refused("did", "elp|<b>", "2026-12-22") && refused("did", "find|x", "2026-12-22") && refused("", "did", null));
        Check("something found has an owner and a day, or was left, or is done, and nothing else", refused("own", "X", With("who", "Priya Shah")) && refused("own", "X", With("who", " ", "by", "2027-01-15")) && refused("own", "X", With("who", new string('a', 81), "by", "2027-01-15"))
            && refused("own", "X", With("left", "2026-12-22", "done", "2026-12-22")) && refused("own", "X", With()) && refused("own", "X", "Priya Shah") && refused("own", " ", With("left", "2026-12-22")));
        var many = Enumerable.Range(0, 41).Select(i => { var x = asked(); x["k"] = "find|" + i; return (object)x; }).ToArray();
        Check("a workshop is only what was asked and what they said", refused("ws", "score", 73) && refused("ws", "held", "yes") && refused("ws", "now", 101) && refused("ws", "was", -1) && refused("ws", "list", null) && refused("ws", "list", new object[] { asked(), asked() }) && refused("ws", "list", many)
            && refused("item", "tag", new object[] { "x", "g\" onclick=\"x" }) && refused("item", "tag", "g") && refused("item", "ask", new string('a', 301)) && refused("item", "save", -1) && refused("item", "extra", 1) && refused("pick", "yes", 1) && refused("pick", "score", 73) && refused("", "ws", "x"));
        var stranger = good(); Json.Dict(Json.Dict(stranger, "ws"), "picks")["find|Nothing"] = With("yes", false);
        Check("an answer to something that wasn't asked is refused, and so is anything else", save(ivy, stranger).Code == "bad" && save(ivy, "x").Code == "bad" && save(ivy, With()).Code == "bad" && refused("", "extra", 1));
        var quiet = good(); quiet["ws"] = null; quiet["next"] = ""; Check("a month with no workshop yet is fine", save(ivy, quiet).Ok && save(ivy, good()).Ok);
        var half = good(); var hw = Json.Dict(half, "ws"); hw["held"] = false; hw.Remove("was"); hw.Remove("now"); Json.Dict(hw, "picks")[job] = With("yes", true, "who", "", "when", ""); Check("and so is one that isn't finished", save(ivy, half).Ok);
        Func<object, object, Answer> over = (was, v) => ask(ivy, new object[] { "op", "save", "token", tokens[ivy], "store", "service", "key", who, "value", v, "was", was });
        Check("a save that would undo somebody else's is refused, and allowed once the page has theirs", over(good(), quiet).Code == "again" && over(half, good()).Ok);
        Check("the log says whose it was", work.Lines.Any(l => l.Action == "ServiceScoreSaved" && l.What == "Saved the managed service work for " + who && l.Customer == who));
        ask(oli, new object[] { "op", "save", "token", tokens[oli], "store", "cust", "key", who, "value", null }); Check("removing the customer removes it", saved() == "null");
    }

    static void Console()
    {
        var work = new Shared(); store = new OrbitStore(work, "samsync") { AdminSite = "https://admin.example/" };
        Func<string, string, string, Visitor> who = (n, role, team) => new Visitor { Id = "samsync:" + n, Email = n + "@softcat.example", Name = n + " Test", Role = role, Team = team };
        Func<Visitor, object[], Answer> ask = (v, pairs) => { raw = store.Handle(Json.Write(With(pairs)), v); return new Answer(raw); };
        Func<Visitor, Answer> enter = v => ask(v, new object[] { "op", "enter" });
        Func<Visitor, string, string, string, object, Answer> save = (v, t, s, k, value) => ask(v, new[] { "op", "save", "token", t, "store", s, "key", k, "value", value });
        Section("People from the admin console");
        var kim = who("kim", "Admin", "SAM Technical"); var a = enter(kim); string kims = a.Text("token");
        Check("an Admin there is an admin here, with nobody adding them", a.Ok && a.Yes("me", "admin") && a.Text("me", "home") == "tech" && a.Size("me", "areas") == 6);
        Check("only admins are told where the console is", a.Text("me", "console") == "https://admin.example/" && enter(who("sam", "Lead", "Delivery")).Text("me", "console") == "");
        Check("the team there is their home team here", new[] { "SAM Intelligence|intel", "delivery team|deliv", "  Customer  Journey |cjt", "CJT|cjt", "FinOps|finops", "Aternity DEX|dex", "technical|tech" }.All(x => enter(who("t", "Support", x.Split('|')[0])).Text("me", "home") == x.Split('|')[1]));
        Check("a team ORBIT doesn't know gives nobody SAM Technical's rights", new[] { "", null, "SAM Technicall", "Not SAM Technical", "SAM Technical, Delivery" }.All(x => enter(who("t", "Support", x)).Text("me", "home") == ""));
        var eve = who("eve", "Consultant", "Delivery"); string eves = enter(eve).Text("token");
        Check("everyday roles can do everyday work, and no more", !enter(eve).Yes("me", "view") && save(eve, eves, "am", "X Ltd", "Zoe").Ok && save(eve, eves, "cust", "X Ltd", With()).Code == "denied" && save(eve, eves, "rules", "X Ltd", With()).Code == "denied" && save(eve, eves, "raised", "X Ltd", With("k", "1")).Code == "denied");
        var cy = who("cy", "CJT", "Customer Journey"); string cys = enter(cy).Text("token");
        Check("CJT change every team's customer work, but not customers, connections, colours or people", !enter(cy).Yes("me", "view") && !enter(cy).Yes("me", "admin")
            && save(cy, cys, "rules", "X Ltd", With("target", 80, "days", 30)).Ok && save(cy, cys, "align", "X Ltd", "Cy").Ok && save(cy, cys, "am", "X Ltd", "Zoe").Ok
            && new[] { "cust", "plats", "looks" }.All(s => save(cy, cys, s, "X Ltd", With()).Code == "denied") && save(cy, cys, "cust", "X Ltd", null).Code == "denied"
            && ask(cy, new object[] { "op", "people", "token", cys }).Code == "denied");
        eve = who("eve", "Consultant", "SAM Technical"); Check("a new team there works here straight away, without signing in again", save(eve, eves, "align", "X Ltd", "Eve").Ok);
        // The aligned consultant goes into Sync's consultancy project, so it follows Sync's ConsultancyWrite too: Support is refused, even in SAM Technical (owner decision, 25 Dec)
        var sue = who("sue", "Support", "SAM Technical"); string sues = enter(sue).Text("token");
        Check("Support in SAM Technical can't change the aligned consultant, and the page is told", enter(sue).Yes("me", "support") && save(sue, sues, "align", "X Ltd", "Sue").Code == "denied" && save(sue, sues, "align", "X Ltd", null).Code == "denied");
        Check("but keeps the rest of SAM Technical's work", save(sue, sues, "rules", "X Ltd", With("target", 80, "days", 30)).Ok && save(sue, sues, "am", "X Ltd", "Zoe").Ok);
        Check("Consultant, Lead, CJT and Admin can change it as before", new[] { who("c1", "Consultant", "SAM Technical"), who("l1", "Lead", "SAM Technical"), who("j1", "CJT", "Customer Journey"), who("a1", "Admin", "Delivery") }
            .All(v => { string t = enter(v).Text("token"); return !enter(v).Yes("me", "support") && save(v, t, "align", "X Ltd", "Eve").Ok; }));
        eve = who("eve", "Admin", "SAM Technical"); Check("so does becoming an admin", ask(eve, new object[] { "op", "sync", "token", eves }).Yes("me", "admin") && save(eve, eves, "cust", "Y Ltd", With("plats", new string[0])).Ok);
        eve = who("eve", "ReadOnly", "SAM Technical"); Check("and losing it", save(eve, eves, "cust", "Y Ltd", null).Code == "denied" && !ask(eve, new object[] { "op", "sync", "token", eves }).Yes("me", "admin"));
        Check("ReadOnly can look at everything and change nothing", ask(eve, new object[] { "op", "sync", "token", eves }).Yes("me", "view") && new[] { "cust", "plats", "am", "svc", "align", "rules", "logos", "raised", "looks", "service", "takes", "monday" }.All(s => save(eve, eves, s, "X Ltd", "x").Code == "denied") && save(eve, eves, "am", "X Ltd", null).Code == "denied");
        // Issue #24: next to SAMSync the account manager and contacts go in its tables too. What SAMSync should get rides on the log line
        eve = who("eve", "Consultant", "Delivery");
        Check("next to SAMSync, an account manager goes to SAMSync with the save", save(eve, eves, "am", "X Ltd", "  Zoe   Ray ").Ok && work.Lines.Last().Shared != null && work.Lines.Last().Shared.Am == "Zoe Ray" && work.Lines.Last().Customer == "X Ltd");
        Check("and only there: ORBIT keeps no copy of its own", !work.Kept.Contains("Zoe Ray"));
        Check("the Intelligence service is SAMSync's managed service, with its analyst; unticking CJT clears that contact", save(eve, eves, "svc", "X Ltd", With("intel", true, "intelName", "Ian", "cjt", false, "cjtName", "Cy")).Ok
            && work.Lines.Last().Shared.Managed == true && work.Lines.Last().Shared.Intel == "Ian" && work.Lines.Last().Shared.Cjt == ""
            && save(eve, eves, "svc", "X Ltd", With("intel", false, "cjt", true, "cjtName", "")).Ok && work.Lines.Last().Shared.Managed == false && work.Lines.Last().Shared.Intel == null && work.Lines.Last().Shared.Cjt == null);
        eve = who("eve", "Admin", "Delivery");
        Check("platforms go to SAMSync as products (H(b)), and nothing is kept here", save(eve, eves, "plats", "X Ltd", List(" Snow Atlas", "Snow Atlas", "Xensam")).Ok
            && string.Join(",", work.Lines.Last().Shared.Plats) == "Snow Atlas,Xensam" && !(Json.Dict(Json.Dict((Dictionary<string, object>)Json.Read(work.Kept), "data"), "plats") ?? new Dictionary<string, object>()).ContainsKey("X Ltd"));
        eve = who("eve", "Consultant", "Delivery");
        Check("clearing the account manager clears SAMSync's; other saves send it nothing", save(eve, eves, "am", "X Ltd", null).Ok && work.Lines.Last().Shared.Am == "" && save(eve, eves, "logos", "X Ltd", "").Ok && work.Lines.Last().Shared == null);
        int lines = work.Lines.Count; eve = who("eve", "ReadOnly", "SAM Technical");
        Check("a viewer sends SAMSync nothing", save(eve, eves, "am", "X Ltd", "Zoe").Code == "denied" && save(eve, eves, "svc", "X Ltd", With("intel", true, "intelName", "Ian")).Code == "denied" && work.Lines.Count == lines);
        Check("a role ORBIT doesn't know is treated the same", enter(who("odd", "Owner", "SAM Technical")).Yes("me", "view") && enter(who("odd", null, null)).Yes("me", "view") && enter(who("odd", "admin ", "")).Yes("me", "view") && !enter(who("odd", "admin", "")).Yes("me", "admin"));
        Section("What's New on the Briefing");
        Func<Visitor, string, string, Answer> news = (v, t, s) => ask(v, new object[] { "op", "news.seen", "token", t, "seen", s });
        Check("somebody new has seen nothing, and the switcher knows where SAMSync is only when told", enter(kim).Text("me", "newsSeen") == "" && enter(kim).Text("me", "samsync") == "");
        Check("marking an update seen is remembered for next time", news(kim, kims, "2026-12-15-04-switcher").Ok && enter(kim).Text("me", "newsSeen") == "2026-12-15-04-switcher");
        Check("an older tab can't make old updates New again", news(kim, kims, "2026-12-15-01-temporary-password").Ok && enter(kim).Text("me", "newsSeen") == "2026-12-15-04-switcher");
        Check("it's only about yourself, so look-only accounts can do it too", news(eve, eves, "2026-12-15-04-switcher").Ok && ask(eve, new object[] { "op", "sync", "token", eves }).Text("me", "newsSeen") == "2026-12-15-04-switcher");
        Check("only an update's id is accepted", new[] { "", "latest", "2026-12-15 x", "2026-12-15-<b>", "2026-12-15-" + new string('a', 60) }.All(s => news(kim, kims, s).Code == "bad"));
        Check("and nobody else's is changed", enter(who("sam", "Lead", "Delivery")).Text("me", "newsSeen") == "");
        Check("ORBIT's own people list is closed, even to admins", new[] { "people", "person", "active", "reset" }.All(op => ask(kim, new object[] { "op", op, "token", kims, "name", "Mal", "user", "mal@softcat.example", "home", "tech", "admin", true }).Code == "denied"));
        Check("nobody gets in without being signed in to SAMSync", enter(null).Code == "signin" && enter(new Visitor { Email = "kim@softcat.example", Role = "Admin" }).Code == "signin" && ask(eve, new object[] { "op", "sync", "token", kims }).Code == "signin");
        var moved = who("new", "Support", "Delivery"); moved.Email = "kim@softcat.example"; Check("somebody given an old email gets their own account, not the last person's", enter(moved).Ok && enter(moved).Text("me", "id") != enter(kim).Text("me", "id") && !enter(moved).Yes("me", "admin"));

        Section("The shared log");
        Check("what people do is logged under their name, with the customer", work.Lines.Any(l => l.Who == "samsync:eve" && l.Action == "AccountManagerSaved" && l.Customer == "X Ltd") && work.Lines.Any(l => l.Action == "ConsultantSaved") && work.Lines.Any(l => l.Action == "CustomerSaved") && work.Lines.Count(l => l.Who == "samsync:kim" && l.Action == "OrbitFirstOpened") == 1);
        Check("and isn't kept twice", !work.Kept.Contains("AccountManagerSaved") && !work.Kept.Contains("account manager for"));
        int before = work.Lines.Count; Check("a refusal logs nothing as done", save(eve, eves, "am", "X Ltd", "No").Code == "denied" && work.Lines.Count == before);
        kims = enter(kim).Text("token"); work.Fail = true; Check("a save that fails is never logged later", save(kim, kims, "am", "X Ltd", "Lost").Code == "disk"); work.Fail = false;
        Check("and the next one is", save(kim, kims, "am", "Z Ltd", "Kept").Ok && work.Lines.Count == before + 1 && work.Lines.Last().Customer == "Z Ltd");
    }

    static void People()
    {
        string dir = TempFolder(), file = Path.Combine(dir, "orbit-store.json"); store = new OrbitStore(dir);
        Section("First run");
        Check("asks to be set up", Ask("op", "status").Yes("setup"));
        Check("nothing works before signing in", Ask("op", "people").Code == "signin");
        Check("short password refused", Ask("op", "setup", "name", "Kim", "user", "kim", "pass", "short").Code == "pass");
        Check("easy password refused", Ask("op", "setup", "name", "Kim", "user", "kim", "pass", "Password2026").Code == "pass");
        Check("refusals leave it un-set-up", Ask("op", "status").Yes("setup"));
        var a = Ask("op", "setup", "name", "Kim", "user", "Kim", "pass", pw); string kim = a.Text("token"), kimId = a.Text("me", "id");
        Check("hash and salt never sent to a page", !Regex.IsMatch(raw, "hash|salt"));
        Check("first admin made", a.Ok && a.Yes("me", "admin") && a.Text("me", "user") == "kim");
        Check("set-up only works once", Ask("op", "setup", "name", "Eve", "user", "eve", "pass", pw2).Code == "denied");
        Check("password is not in the file", !File.ReadAllText(file).Contains(pw));

        Section("People");
        var p = Ask("op", "person", "token", kim, "name", "Priya Shah", "user", "pshah", "home", "cjt", "areas", List("intel", "bogus"), "admin", false);
        string id = p.Text("person", "id"), temp = p.Text("temp");
        Check("person added with a one-time password", p.Ok && Regex.IsMatch(temp, "^[a-z2-9]{4}-[a-z2-9]{4}-[a-z2-9]{4}$"));
        Check("home team always ticked, unknown teams dropped", p.Joined("person", "areas") == "cjt,intel");
        Check("same username refused", Ask("op", "person", "token", kim, "name", "Other", "user", "PSHAH", "home", "cjt", "areas", List()).Code == "user");
        Check("bad username refused", Ask("op", "person", "token", kim, "name", "Other", "user", "a b", "home", "cjt", "areas", List()).Code == "user");
        Ask("op", "people", "token", kim); Check("list hides hash and salt", !Regex.IsMatch(raw, "\"hash\"|\"salt\"|rounds"));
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
        // Priya is CJT, who may change every team's customer work (owner decision, 23 Dec). Other teams can't: see Console
        Check("CJT can change health rules", Save(pri, "rules", "X Ltd", With("target", 10, "days", 30)).Ok);
        Check("CJT can change the consultant", Save(pri, "align", "X Ltd", "Me").Ok);
        Check("a page can't save a case, CJT included", Save(pri, "raised", "X Ltd", With("a", With())).Code == "denied");
        Check("anybody can change the account manager", Save(pri, "am", "X Ltd", "Jo Bell").Ok);
        Check("made-up store refused", Save(kim, "people", "x", "y").Code == "bad");
        Check("a logo must be a picture", Save(kim, "logos", "x", "javascript:alert(1)").Code == "bad");
        Check("huge values refused", Save(kim, "logos", "x", "data:image/png;base64," + new string('A', 700000)).Code == "big");
        Check("admin cannot drop own admin access", Ask("op", "person", "token", kim, "id", kimId, "name", "Kim", "user", "kim", "home", "tech", "areas", List(), "admin", false).Code == "self");
        Check("admin cannot turn themselves off", Ask("op", "active", "token", kim, "id", kimId, "on", false).Code == "self");

        Section("Sharing and saving");
        var r = Sync(kim);
        Check("one person sees the other's change", r.Text("data", "am", "X Ltd") == "Jo Bell");
        Check("nothing re-sent when nothing changed", Ask("op", "sync", "token", kim, "rev", r["rev"])["data"] == null);
        Save(kim, "cust", "X Ltd", With("am", "", "plats", List("Snow Atlas"))); Save(kim, "am", "Y Ltd", "Sam"); Save(kim, "cust", "X Ltd", null);
        r = Sync(kim);
        Check("removing a customer removes what was saved about them", r["data", "am", "X Ltd"] == null && r["data", "cust", "X Ltd"] == null);
        Check("and nobody else's", r.Text("data", "am", "Y Ltd") == "Sam");
        Ask("op", "person", "token", kim, "id", id, "name", "Priya Shah", "user", "pshah", "home", "tech", "areas", List("tech"), "admin", false);
        Check("new access works without signing in again", Save(pri, "rules", "Y Ltd", With("target", 80, "days", 14)).Ok);
        Check("a page can't say a case exists, not even SAM Technical's admin", Save(kim, "raised", "Y Ltd", With("p1", With("number", "CS1"))).Code == "denied" && Save(kim, "raised", "Y Ltd", null).Code == "denied");
        store = new OrbitStore(dir);
        Check("closing ORBIT signs everybody out", Sync(kim).Code == "signin");
        var b = Ask("op", "login", "user", "KIM", "pass", pw); kim = b.Text("token");
        Check("everything is still there after reopening", b.Ok && b.Text("data", "am", "Y Ltd") == "Sam" && b.Number("data", "rules", "Y Ltd", "target") == 80);

        Section("Turning off and resetting");
        pri = Ask("op", "login", "user", "pshah", "pass", pw2).Text("token"); Ask("op", "active", "token", kim, "id", id, "on", false);
        Check("turned off means signed out at once", Sync(pri).Code == "signin");
        Check("and cannot sign in", Ask("op", "login", "user", "pshah", "pass", pw2).Code == "off");
        Ask("op", "active", "token", kim, "id", id, "on", true);
        pri = Ask("op", "login", "user", "pshah", "pass", pw2).Text("token"); temp = Ask("op", "reset", "token", kim, "id", id).Text("temp");
        Check("a reset signs them out and stops the old password", Sync(pri).Code == "signin" && Ask("op", "login", "user", "pshah", "pass", pw2).Code == "wrong");
        Check("the new one-time password works", Ask("op", "login", "user", "pshah", "pass", temp).Yes("mustChange"));
        var saved = (Dictionary<string, object>)Json.Read(File.ReadAllText(file));
        Json.List(saved, "people").Single(x => Json.Str(x, "user") == "pshah")["tempUntil"] = DateTime.UtcNow.AddMinutes(-1).ToString("o");
        File.WriteAllText(file, Json.Write(saved)); store = new OrbitStore(dir);
        Check("a one-time password runs out", Ask("op", "login", "user", "pshah", "pass", temp).Code == "expired");

        Section("Wrong passwords");
        Check("locks on the fifth try", FiveWrong("kim") == "wrong,wrong,wrong,wrong,locked");
        Check("even the right password waits", Ask("op", "login", "user", "kim", "pass", pw).Code == "locked");
        store = new OrbitStore(dir);
        Check("restarting does not get round it", Ask("op", "login", "user", "kim", "pass", pw).Code == "locked");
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
    static void Connections()
    {
        Section("Connections are the admin console's, not ORBIT's");
        string dir = TempFolder(), file = Path.Combine(dir, "orbit-store.json"); store = new OrbitStore(dir);
        string kim = Ask("op", "setup", "name", "Kim", "user", "kim", "pass", pw).Text("token");
        Check("ORBIT has no way to save or test a connection", new[] { "conns", "conn.save", "conn.test", "conn.check" }.All(op => Ask("op", op, "token", kim, "name", "Redwood Housing", "secret", "s-x").Code == "bad"));
        var saved = (Dictionary<string, object>)Json.Read(File.ReadAllText(file));
        saved["conns"] = With("Redwood Housing", With("key", "an-old-locked-key")); File.WriteAllText(file, Json.Write(saved));
        store = new OrbitStore(dir); kim = Ask("op", "login", "user", "kim", "pass", pw).Text("token");
        Check("a key an older ORBIT saved goes at the next save", Save(kim, "am", "Redwood Housing", "Sam").Ok && !File.ReadAllText(file).Contains("an-old-locked-key"));
        Directory.Delete(dir, true);
    }
}
