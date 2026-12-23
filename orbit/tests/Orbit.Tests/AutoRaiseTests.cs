// Checks ORBIT raising cases by itself (RaiseNew in OrbitStore.cs, issue #21): the words, every rule that holds one back, and that nothing happens while it's off
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static Program;

static class AutoRaiseTests
{
    public static void Run() { WordsMatch(); Off(); Rules(); Limits(); Faults(); }

    // KEEP IN STEP: raise-case.test.js checks the page's words against the same file
    static void WordsMatch()
    {
        Section("The words in a case ORBIT raises by itself");
        var file = (Dictionary<string, object>)Json.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "case-words.json"))); var utc = new DateTime(2026, 9, 3, 23, 5, 0, DateTimeKind.Utc); var kinds = new HashSet<string>(); var odd = new List<string>(); var all = Json.List(file, "examples");
        Func<Dictionary<string, object>, string, string> lines = (w, k) => string.Join("\n", ((object[])w[k]).Cast<string>());
        const string by = "Raised automatically by ORBIT for SAM Technical";
        foreach (var e in all)
        {
            var x = new Dictionary<string, object>(Json.Dict(file, "reading")); foreach (var m in Json.Dict(e, "reading")) x[m.Key] = m.Value;
            var w = Json.Dict(e, "words"); string who = e.ContainsKey("contact") ? Json.Str(e, "contact") : Json.Str(file, "contact"); var d = CaseWords.Draft(Json.Str(x, "name"), x, Json.Dict(e, "problem"), who, utc); kinds.Add(Json.Str(Json.Dict(e, "problem"), "key").Split('|')[0]);
            var want = With("title", Json.Str(w, "subject"), "kind", Json.Str(w, "category"), "priority", Json.Str(w, "priority"), "contact", Json.Str(w, "contact"), "msg", lines(w, "message") + "\n\n" + by + ", Softcat.", "notes", lines(w, "notes") + "\n" + by + " on 4 Sept 2026, 00:05.");
            foreach (var part in want) if (Json.Str(d, part.Key) != (string)part.Value) odd.Add(Json.Str(e, "say") + ", " + part.Key + ": " + Json.Str(d, part.Key));
            if (Regex.IsMatch(Json.Str(d, "title") + Json.Str(d, "msg"), @"health|score|\bband\b|\bpoints?\b|\btarget\b|\b(red|amber|green)\b|/ ?100", RegexOptions.IgnoreCase)) odd.Add(Json.Str(e, "say") + " tells the customer how they score");
        }
        foreach (var o in odd) Console.WriteLine("        " + o);
        Check("are exactly the page's words, for all " + all.Count + " made-up problems, and never say how the customer scores", odd.Count == 0 && all.Count > 20);
        Check("with every kind of problem tried", string.Join(",", kinds.OrderBy(k => k, StringComparer.Ordinal)) == "agents,arriving,connector,coverage,extender,extender-release,housekeeping");
    }

    // ------------------------------------------------------------ the rules
    class Feed : ISamSyncFeed { public Dictionary<string, object> Latest { get; set; } public Dictionary<string, object> Year { get { return null; } } public int Reads; public void Read() { Reads++; } }
    class Kept : ISavedWork
    {
        public string Text; public bool Fail; public readonly List<Done> Lines = new List<Done>(); public bool KeepsLog { get { return true; } }
        public List<string> Read() { return Text == null ? new List<string>() : new List<string> { Text }; }
        public void Write(string json, IList<Done> done = null) { if (Fail) throw new IOException(); Text = json; Lines.AddRange(done); }
    }

    // ORBIT next to SAMSync, with made-up customers, readings and settings, and what it put on the "not sent" list
    class World
    {
        public readonly Kept Work = new Kept(); public readonly Feed Feed = new Feed(); public readonly List<string> Sent = new List<string>(); public readonly List<NewCase> Cases = new List<NewCase>(); public readonly List<Dictionary<string, object>> Customers = new List<Dictionary<string, object>>();
        public OrbitStore Store; public AutoRules Rules = new AutoRules { Connection = "sn1", Since = Start.AddDays(-1), Kinds = new[] { "extender", "extender-release", "connector", "agents", "coverage", "arriving" }, Readings = 1, PerCustomer = 10, PerDay = 50 };
        public bool On = true, Refuse; public string Stuck = ""; public int Tries; public Func<string, bool> Covers = _ => true; public DateTime Now = Start; int id;
        public static readonly DateTime Start = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        static readonly Visitor eve = new Visitor { Id = "samsync:eve", Email = "eve@x.example", Name = "Eve", Role = "Consultant", Team = "SAM Technical" };

        public World() { Feed.Latest = With("v", 1, "ok", true, "access", With("cases", true, "asked", true), "customers", Customers); Open(); }
        // Also as after a restart
        public void Open()
        {
            Store = new OrbitStore(Work, "samsync") { SamSync = Feed, NotSent = (name, c) => { Tries++; if (Refuse || name == Stuck) throw new ServiceNowException("No."); Sent.Add(name + " " + c.Issue); Cases.Add(c); },
                Automatic = () => On ? Customers.Where(c => Covers(Json.Str(c, "n"))).Select(c => new AutoRules { Account = Json.Str(c, "id"), Connection = Rules.Connection, Since = Rules.Since, Amber = Rules.Amber, Kinds = Rules.Kinds, Readings = Rules.Readings, PerCustomer = Rules.PerCustomer, PerDay = Rules.PerDay }).ToList() : new List<AutoRules>() };
        }
        public Dictionary<string, object> Add(string name)
        {
            var c = With("id", "id of " + name, "n", name, "sn", "ACC1", "active", true, "contacts", new List<object[]> { new object[] { "Priya Shah", "IT Manager", true, true, false } }, "cases", new List<Dictionary<string, object>>(), "asked", new List<Dictionary<string, object>>());
            Customers.Add(c); return c;
        }
        // A day later, their next reading. Problems are red unless they end in ~. connectors: could that part be read?
        public void Reading(string name, string[] keys, bool connectors = true, int hours = 24, int target = 70)
        {
            Now = Now.AddHours(hours);
            var r = With("score", 60, "devices", 100, "reporting", 60, "days", 7, "target", target, "platform", "Snow Atlas", "seen", With("7", 60), "parts", new[] { With("key", "coverage", "max", 40, "got", 20), With("key", "connectors", "max", 15, "got", connectors ? (object)5 : null), With("key", "agents", "max", 15, "got", 10) },
                "fixes", keys.Select((k, i) => With("key", k.TrimEnd('~'), "level", k.EndsWith('~') ? "amber" : "red", "text", "It broke.", "points", 9 - i)).ToArray());
            Store.TakeStored(new List<StoredReading> { new StoredReading { CheckId = "c" + ++id, AccountId = "id of " + name, Name = name, CheckedAt = Now, Reading = r } }, (all, at) => all.ToDictionary(x => x.Key, x => new Dictionary<string, object>(x.Value)), Now);
        }
        // What ORBIT raises now: "customer problem, customer problem"
        public string Raise() { int was = Sent.Count; Store.RaiseNew(Now); return string.Join(", ", Sent.Skip(was)); }
        // A person raising one on the page
        public Answer Person(string name, string issue)
        {
            Func<object[], Answer> ask = q => new Answer(Store.Handle(Json.Write(With(q)), eve)); string token = ask(new object[] { "op", "enter" }).Text("token");
            return ask(new object[] { "op", "case.raise", "token", token, "key", name, "issue", issue, "title", "It broke", "kind", "Snow Atlas", "priority", "2 - High", "group", "", "assign", "Eve", "contact", "", "msg", "Hello", "notes", "", "first", "us" });
        }
    }
    const string crm = "connector|CRM", erp = "connector|ERP", old = "agents|6.x";
    static readonly string[] none = new string[0];
    static string[] These(params string[] keys) { return keys; }
    // One customer whose first reading was fine and whose second has a new problem, so it would be raised
    static World Ready(string problem = crm) { var w = new World(); w.Add("Northwind Ltd"); w.Reading("Northwind Ltd", none); w.Reading("Northwind Ltd", These(problem)); return w; }

    static void Off()
    {
        Section("Automatic raising while it's off");
        var w = Ready(); w.On = false; string text = w.Work.Text;
        Check("nothing is raised or saved with nobody covered, which is how it starts", w.Raise() == "" && w.Store.RaiseNew(w.Now) == 0 && w.Work.Text == text && w.Feed.Reads == 0);
        w.On = true; w.Store.Automatic = null; Check("nor with no settings to read at all", w.Raise() == "");
        w.Store.Automatic = () => null; Check("nor when they couldn't be read", w.Raise() == "");
        w.Open(); var send = w.Store.NotSent; w.Store.NotSent = null; Check("nor where a case can't be saved for review", w.Raise() == ""); w.Store.NotSent = send;
        w.Store.Cases = MadeUpServiceNow.Practice(Path.Combine(AppContext.BaseDirectory, "engine")); Check("nor in the practice ServiceNow", w.Raise() == "" && w.Store.Cases.Made == 0); w.Store.Cases = null;
        Check("then it is, once it's on", w.Raise() == "Northwind Ltd connector|CRM");
    }

    static void Rules()
    {
        Section("Which problems ORBIT raises by itself");
        var w = Ready(); w.Work.Lines.Clear(); string raised = w.Raise(); var c = w.Cases[0]; var line = w.Work.Lines.Single();
        Check("a new red problem is raised, for SAM Technical and in nobody's name, with ORBIT first and the day it was found", raised == "Northwind Ltd connector|CRM" && c.Automatic && c.Team == "tech" && c.First == "us" && c.AssignedTo == "" && c.Group == "" && c.FoundAt == World.Start.AddDays(2).ToString("o") && c.Contact == "Priya Shah" && c.Priority == "2 - High");
        Check("in the words the page would use, and saying it was automatic", c.Title == "Snow Atlas connector CRM isn't collecting new data – Northwind Ltd" && c.Message.StartsWith("Hi Priya,\n\n") && c.Message.EndsWith("\n\nRaised automatically by ORBIT for SAM Technical, Softcat.") && c.Notes.Contains("Raised automatically by ORBIT for SAM Technical on 3 Dec 2026, 09:00."));
        Check("the log says so too, with nobody signed in", line.Action == "CaseRequested" && line.Name == "ORBIT" && line.Who == "" && line.What.StartsWith("Automatically saved") && line.Customer == "Northwind Ltd");
        Check("the pages are told straight away", w.Feed.Reads == 1);
        w.Open(); w.Reading("Northwind Ltd", These(crm)); Check("and it's raised once, not at every reading, even after a restart", w.Raise() == "");
        w.Reading("Northwind Ltd", none); w.Reading("Northwind Ltd", These(crm)); Check("one that goes and comes back is new again", w.Raise() == "Northwind Ltd connector|CRM");
        w.Customers[0]["asked"] = new List<Dictionary<string, object>> { With("issue", crm, "auto", true) }; w.Reading("Northwind Ltd", none); w.Reading("Northwind Ltd", These(crm)); Check("unless its last request is still waiting, or its case still open", w.Raise() == "");

        w = new World(); w.Add("Northwind Ltd"); w.Reading("Northwind Ltd", These(crm, old)); w.Reading("Northwind Ltd", These(crm, old));
        Check("nothing in a customer's first reading is new, so adding one never raises anything", w.Raise() == "");
        w.Reading("Northwind Ltd", These(crm, old, erp)); Check("but what turns up later is", w.Raise() == "Northwind Ltd connector|ERP");
        w = new World(); w.Add("Northwind Ltd"); w.Reading("Northwind Ltd", none, false); w.Reading("Northwind Ltd", These(crm, old)); Check("nor is the first look at one part of it", w.Raise() == "Northwind Ltd agents|6.x");
        var db = (Dictionary<string, object>)Json.Read(w.Work.Text); foreach (var x in Json.Dict(db, "problems").Values.OfType<Dictionary<string, object>>()) x.Remove("read"); w.Work.Text = Json.Write(db); w.Open(); w.Reading("Northwind Ltd", These(crm, old, erp)); Check("nor the first reading after this was added to ORBIT", w.Raise() == "");
        w = Ready("coverage|inventory"); Check("not enough devices reporting counts", w.Raise() == "Northwind Ltd coverage|inventory");
        w = new World(); w.Add("Northwind Ltd"); w.Reading("Northwind Ltd", none, target: 55); w.Reading("Northwind Ltd", These("coverage|inventory")); Check("but not when it's only our target that changed", w.Raise() == "");

        w = Ready(); w.Rules.Since = w.Now; Check("a problem found before it was switched on isn't raised", w.Raise() == ""); w.Rules.Since = w.Now.AddSeconds(-1); Check("one found after is", w.Raise() != "");
        w = Ready(); w.Covers = n => n != "Northwind Ltd"; Check("nor is one at a customer nobody chose", w.Raise() == "");
        w = Ready(); w.Rules.Kinds = new[] { "agents" }; Check("nor a kind nobody chose", w.Raise() == "");
        w = Ready(crm + "~"); Check("nor an amber one", w.Raise() == ""); w.Rules.Amber = true; Check("unless amber was chosen too", w.Raise() == "Northwind Ltd connector|CRM");

        w = Ready(); w.Rules.Readings = 3; w.Reading("Northwind Ltd", These(crm)); w.Reading("Northwind Ltd", none, false); Check("it waits for enough readings in a row, and one that couldn't look doesn't count", w.Raise() == ""); w.Reading("Northwind Ltd", These(crm)); Check("then raises it", w.Raise() == "Northwind Ltd connector|CRM");
        w = Ready(); w.Rules.Readings = 2; w.Reading("Northwind Ltd", none); w.Reading("Northwind Ltd", These(crm)); Check("one that clears in between starts again", w.Raise() == "");

        w = Ready(); w.Customers[0]["cases"] = new List<Dictionary<string, object>> { With("number", "CS1", "issue", "") }; Check("a customer with a case of their own open is left for a person", w.Raise() == "");
        w.Customers[0]["cases"] = new List<Dictionary<string, object>> { With("number", "CS1", "issue", crm) }; Check("so is a problem with a case already", w.Raise() == "");
        w.Customers[0]["cases"] = new List<Dictionary<string, object>> { With("number", "CS1", "issue", erp) }; Check("but ORBIT's case for something else doesn't stop it", w.Raise() == "Northwind Ltd connector|CRM");
        w = Ready(); bool ok = w.Person("Northwind Ltd", crm).Yes("notSent"); w.Sent.Clear(); w.Reading("Northwind Ltd", These(crm)); Check("one a person has raised isn't raised over the top", ok && !w.Cases[0].Automatic && w.Raise() == "");
        w = Ready(); w.Raise(); Check("a person can still put their own words in place of ORBIT's", w.Person("Northwind Ltd", crm).Yes("notSent") && !w.Cases[1].Automatic);

        Func<Action<World>, bool> held = change => { var x = Ready(); change(x); return x.Raise() == ""; };
        Check("nothing is raised for a lapsed customer, one with no ServiceNow ID, or one of two with the same name", held(x => x.Customers[0]["active"] = false) && held(x => x.Customers[0]["sn"] = "") && held(x => x.Add("northwind ltd")));
        Check("nor from a reading more than two days old", held(x => x.Now = x.Now.AddHours(49)));
        Check("nor when ORBIT can't see their cases, what's been asked for, or SAMSync at all", held(x => x.Feed.Latest["access"] = With("cases", false, "asked", true)) && held(x => x.Feed.Latest["access"] = With("cases", true, "asked", false)) && held(x => x.Feed.Latest["ok"] = false) && held(x => x.Feed.Latest = null));
        Check("nor one whose words mention a score: the check on a person's case stops it", held(x => { x.Work.Text = x.Work.Text.Replace("It broke.", "Technical health 60/100"); x.Open(); }) && Ready().Raise() != "");
    }

    static void Limits()
    {
        Section("How many it raises in a day");
        var w = new World(); foreach (var n in new[] { "A Ltd", "B Ltd", "C Ltd" }) { w.Add(n); w.Reading(n, none, hours: 0); } foreach (var n in new[] { "A Ltd", "B Ltd", "C Ltd" }) w.Reading(n, These(old + "~", crm, erp), hours: 1);
        w.Rules.Amber = true; w.Rules.PerCustomer = 2; w.Rules.PerDay = 5; string first = w.Raise();
        Check("the worst first, no more than the limit for one customer, or for all of them", first == "A Ltd connector|CRM, B Ltd connector|CRM, C Ltd connector|CRM, A Ltd connector|ERP, B Ltd connector|ERP");
        w.Open(); w.Now = w.Now.AddHours(5); Check("the rest wait, even after a restart", w.Raise() == "");
        w.Now = World.Start.Date.AddDays(1).AddMinutes(1); Check("until the next day, by UK time", w.Raise() == "C Ltd connector|ERP, A Ltd agents|6.x, B Ltd agents|6.x, C Ltd agents|6.x");
        w = Ready(); w.Rules.PerDay = 1; w.Person("Northwind Ltd", old); w.Sent.Clear(); Check("what people raise doesn't use the limit up", w.Raise() == "Northwind Ltd connector|CRM");
    }

    static void Faults()
    {
        Section("When something goes wrong while raising");
        var w = new World(); w.Add("Northwind Ltd"); w.Reading("Northwind Ltd", none); w.Reading("Northwind Ltd", These(crm, erp));
        w.Refuse = true; Check("a request that couldn't be saved is tried again, and doesn't count", w.Raise() == ""); w.Refuse = false; w.Rules.PerDay = 1; Check("the next time", w.Raise() == "Northwind Ltd connector|CRM");
        w.Rules.PerDay = 50; w.Work.Fail = true; Check("if ORBIT can't write down that it's raising one, it doesn't", w.Raise() == "" && w.Raise() == ""); w.Work.Fail = false; Check("and does once it can", w.Raise() == "Northwind Ltd connector|ERP");
        w = new World(); foreach (var n in new[] { "A Ltd", "B Ltd", "C Ltd", "D Ltd", "E Ltd" }) { w.Add(n); w.Reading(n, none, hours: 0); } foreach (var n in new[] { "A Ltd", "B Ltd", "C Ltd", "D Ltd", "E Ltd" }) w.Reading(n, These(crm), hours: 1);
        w.Refuse = true; Check("when none can be saved, it stops after three instead of trying everybody", w.Raise() == "" && w.Tries == 3); w.Refuse = false;
        w.Stuck = "A Ltd"; Check("one customer whose request can't be saved doesn't hold up the others", w.Raise() == "B Ltd connector|CRM, C Ltd connector|CRM, D Ltd connector|CRM, E Ltd connector|CRM"); w.Stuck = ""; Check("and theirs is raised once it can be", w.Raise() == "A Ltd connector|CRM");
    }
}
