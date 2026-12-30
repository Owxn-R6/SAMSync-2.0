// Checks how SAMSync's customers become ORBIT's (SamSyncCustomers.cs), and how the service hands them to the pages (OrbitStore.cs).
// No database: the rows are made up here, in the order the reader's queries give them
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static Program;

static class SamSyncTests
{
    class Feed : ISamSyncFeed { public Dictionary<string, object> Latest { get; set; } public Dictionary<string, object> Year { get; set; } public int Reads; public void Read() { Reads++; } }
    class Nowhere : ISavedWork
    {
        public bool KeepsLog { get { return true; } }
        public List<string> Read() { return new List<string>(); }
        public void Write(string json, IList<Done> done = null) { }
    }
    static List<object[]> Rows(params object[][] r) { return r.ToList(); }
    static List<Dictionary<string, object>> Customers(Dictionary<string, object> d) { return Json.List(d, "customers"); }

    // Team Day (22 Dec 2026): a year of cases and projects, and what the page is given to count
    static void Year()
    {
        Section("The year Team Day counts");
        var now = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);
        Func<string, string, string, string, string, object[]> project = (id, name, what, booked, status) => new object[] { id, name, what, "Implementation", "Carl Consultant", booked, status }; Func<string, string, string, string, object[]> other = (id, name, kind, booked) => new object[] { id, name, kind, kind, "Carl Consultant", booked, "Completed" };
        var projects = Rows(project("a1", "Fabrikam Ltd", "Second", "2026-11-02", "New"), project("a1", "Fabrikam Ltd", "First", "2026-08-03", "Completed"), project("a2", "Contoso Ltd", "Now", "2026-10-01", "InProgress"), project("a2", "Contoso Ltd", "Years ago", "2023-02-01", "Completed"),
            project("a3", "Alpine Ski House", "No date yet", null, "New"), project("a4", "Litware Inc", "Has a date", "2026-09-01", "New"), project("a4", "Litware Inc", "Has none", null, "Completed"), project("a5", "Proseware", "Called off", "2026-09-01", "Cancelled"), project("a6", "Tailspin Toys", "Snow", "2026-12-01", "AwaitingSignOff"),
            other("a6", "Tailspin Toys", "Scoping", "2026-10-05"), other("a7", "Wide World Importers", "Healthcheck", "2026-11-10"), other("a8", "Lucerne Publishing", "Upgrade", null), other("a9", "City Power", "Migration", "2026-11-12"));
        var cases = Rows(new object[] { "id1", "2026-12-01", "2026-12-04" }, new object[] { "id2", "2026-12-02", "" }, new object[] { "id3", null, "" });
        var y = SamSyncCustomers.BuildYear(cases, projects, now); var first = (List<object[]>)y["projects"];
        Check("a customer is new from their first implementation, so a later one never makes them new again, and a health check, scoping, upgrade or migration never counts as one", string.Join("|", first.Select(p => p[0] + " " + p[1] + " " + p[4])) == "Fabrikam Ltd First 2026-08-03|Tailspin Toys Snow 2026-12-01");
        Check("with whether it's finished, and who did it", (bool)first[0][5] && !(bool)first[1][5] && (string)first[0][3] == "Carl Consultant");
        Check("one with no booked date could have been their first, so those customers are counted apart", (int)y["undated"] == 2);
        Check("a case with no date can't be counted", ((List<object[]>)y["cases"]).Count == 2);
        var none = SamSyncCustomers.BuildYear(null, null, now); Check("what ORBIT can't read is missing, never empty", none["cases"] == null && none["projects"] == null && none["orbit"] == null);
        Check("and it says how many customers have a project at all: -1 when it can't read them, 0 when there are none", (int)none["withProjects"] == -1 && (int)SamSyncCustomers.BuildYear(null, new List<object[]>(), now)["withProjects"] == 0 && (int)y["withProjects"] > (int)y["undated"]);

        var feed = new Feed(); var store = new OrbitStore(new Nowhere(), "samsync") { SamSync = feed }; var ann = new Visitor { Id = "samsync:ann", Email = "ann@x.example", Name = "ann", Role = "ReadOnly", Team = "SAM Technical" }; string said = "";
        Func<object[], Answer> ask = q => { said = store.Handle(Json.Write(With(q)), ann); return new Answer(said); };
        string t = ask(new object[] { "op", "enter" }).Text("token"); var a = ask(new object[] { "op", "teamday", "token", t });
        Check("before SAMSync has been read, Team Day is told so", a.Ok && a["cases"] == null && a["projects"] == null);
        feed.Year = y; a = ask(new object[] { "op", "teamday", "token", t });
        Check("then it has the dates to count, and nothing that says which case is which", a.Size("cases") == 2 && a.Size("projects") == 2 && !said.Contains("id1"));
        Check("and until ORBIT can read which cases it sent, it says so", a["sent"] is bool && !(bool)a["sent"] && a.Size("raised") == 0);
        OrbitsCases();
        Check("nobody sees it without signing in", ask(new object[] { "op", "teamday", "token", "made-up" }).Code == "signin" && !said.Contains("Fabrikam"));
        feed.Latest = new Dictionary<string, object> { { "v", 1 }, { "customers", new List<object>() } }; ask(new object[] { "op", "sync", "token", t, "rev", 0 }); Check("and it isn't sent with everything else", !said.Contains("Fabrikam") && !said.Contains("undated"));
    }

    // Next to SAMSync, the cases ORBIT raised are only in the shared tables. They're counted as ORBIT's, never as the customer's, and fixed only when a later reading proves it
    static void OrbitsCases()
    {
        Func<string, string, string, string, string, object[]> by = (id, who, issue, team, ended) => new object[] { id, who, issue, team, "2026-12-01", ended, id == "gone" ? "2026-10-20T23:30:00.0000000Z" : "", id == "gone" ? "us" : "" }; Func<string, string, string, string, object[]> sent = (id, who, issue, ended) => by(id, who, issue, "tech", ended); var now = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);
        Func<string, string, object[]> kase = (id, ended) => new object[] { id, "2026-12-01", ended };
        var year = SamSyncCustomers.BuildYear(Rows(kase("theirs", "2026-12-03"), kase("gone", "2026-12-10"), kase("still", "2026-12-10"), kase("early", "2026-12-20"), kase("open", ""), kase("nobody", "2026-12-10"), kase("site", "2026-12-10"), kase("journey", "2026-12-10"), kase("before", "")), Rows(), now,
            Rows(sent("gone", "Fabrikam Ltd", "agents|old", "2026-12-10"), sent("still", "Fabrikam Ltd", "connector|CRM", "2026-12-10"), sent("still", "Fabrikam Ltd", "connector|CRM", "2026-12-10"), sent("early", "Fabrikam Ltd", "agents|old", "2026-12-20"), sent("open", "Fabrikam Ltd", "agents|old", ""),
                sent("nobody", "No Readings Ltd", "agents|old", "2026-12-10"), sent("site", "Fabrikam Ltd", "duj", "2026-12-10"), sent("", "Fabrikam Ltd", "agents|old", ""), by("journey", "Fabrikam Ltd", "agents|old", "cjt", "2026-12-10"), by("before", "Fabrikam Ltd", "agents|old", "", ""), sent("othergroup", "Fabrikam Ltd", "agents|old", "")));
        string saved = "{\"version\":1,\"rev\":1,\"people\":[],\"log\":[],\"data\":{\"health\":{\"Fabrikam Ltd\":{\"score\":70,\"checkedAt\":\"2026-12-20T09:00:00Z\",\"parts\":[{\"key\":\"agents\",\"got\":\"3 of 4\"},{\"key\":\"connectors\",\"got\":\"1 of 2\"}],\"fixes\":[{\"key\":\"connector|CRM\"}]}}}}";
        var store = new OrbitStore(new Kept { Text = saved }, "samsync") { SamSync = new Feed { Year = year } }; var ann = new Visitor { Id = "samsync:ann", Email = "ann@x.example", Name = "ann", Role = "ReadOnly", Team = "SAM Technical" }; string said = "";
        Func<object[], Answer> ask = q => { said = store.Handle(Json.Write(With(q)), ann); return new Answer(said); };
        var a = ask(new object[] { "op", "teamday", "token", ask(new object[] { "op", "enter" }).Text("token") });
        var raised = ((System.Collections.IEnumerable)a["raised"]).Cast<System.Collections.IEnumerable>().Select(c => string.Join(" ", c.Cast<object>().Take(3))).ToList(); var proof = ((System.Collections.IEnumerable)a["raised"]).Cast<System.Collections.IEnumerable>().Select(c => string.Join(" ", c.Cast<object>().Skip(3))).ToList();
        Check("a case ORBIT raised is ORBIT's, once, and the customer's own stay theirs", a.Ok && (bool)a["sent"] && a.Size("cases") == 1 && raised.Count == 8);
        Check("Customer Journey's are in neither count, one from before teams were written down is SAM Technical's, and so is one given to another group", raised.Count(c => c == "2026-12-01 2026-12-10 fixed") == 1 && raised.Skip(6).All(c => c.Trim() == "2026-12-01"));
        Check("fixed only when a reading since it closed no longer shows the problem", raised[0] == "2026-12-01 2026-12-10 fixed" && raised[1] == "2026-12-01 2026-12-10 still");
        Check("each says the day ORBIT found the problem, by UK time, and who knew first, when the request did", proof[0] == "2026-10-21 us" && proof.Skip(1).All(x => x == " "));
        Check("a reading from the day it closed, or none at all, can't say yet", raised[2] == "2026-12-01 2026-12-20 waiting" && raised[4] == "2026-12-01 2026-12-10 waiting");
        Check("an open one has no result, nor does one no reading can check", raised[3].Trim() == "2026-12-01" && raised[5].Trim() == "2026-12-01 2026-12-10");
        Check("and it still doesn't say which case or customer is which", !said.Contains("\"gone\"") && !said.Contains("agents|old"));
    }
    class Kept : ISavedWork
    {
        public string Text;
        public bool KeepsLog { get { return true; } }
        public List<string> Read() { return new List<string> { Text }; }
        public void Write(string json, IList<Done> done = null) { }
    }

    // Case drivers (issue #682): this month against the 90 days before it, by Sync's spike settings
    static void CaseDrivers()
    {
        Section("Case drivers");
        var now = new DateTime(2026, 6, 30, 9, 0, 0, DateTimeKind.Utc);
        Func<string, string, string, object[]> kase = (id, category, opened) => new object[] { "a1", id, "CS" + id, "Title " + id, category, opened, false, "" };
        var rows = new DriverRows { Cases = Rows(kase("1", "Licensing", "2026-06-01"), kase("2", "Licensing", "2026-06-02"), kase("3", "Licensing", "2026-06-30"), kase("4", "Licensing", "2026-04-01"), kase("5", null, "2026-05-01"), kase("6", "Licensing", "2026-03-01")),
            Products = Rows(new object[] { "1", "Snow Atlas" }) };
        var accounts = Rows(new object[] { "a1", "Contoso Ltd", "", "", true, false });
        Func<List<object[]>, Dictionary<string, object>> built = settings => { rows.Spikes = settings; return Json.Dict(Customers(SamSyncCustomers.Build(accounts, Rows(), Rows(), Rows(), Rows(), null, null, now, drivers: rows))[0], "drivers"); };
        var d = built(null); var list = Json.List(d, "rows");
        Check("this month's cases against the usual month, cases older than 90 days left out", (int)d["now"] == 3 && Math.Abs((double)d["avg"] - 2 / 3.0) < 0.001 && (bool)d["spike"] && (string)d["month"] == "2026-06");
        var licensing = list.First(r => Json.Str(r, "name") == "Licensing");
        Check("a spiking category lists its cases, and one that fell is listed too", Json.Bool(licensing, "spike") && Json.List(licensing, "cases").Count == 3 && list.Any(r => Json.Str(r, "name") == "Uncategorised"));
        Check("product only where a problem names one", list.Count(r => Json.Str(r, "kind") == "Product") == 1);
        var strict = built(Rows(new object[] { "{\"spikeMinCases\":4}" }));
        Check("the minimum count is the setting's", !(bool)strict["spike"] && (int)strict["min"] == 4 && (int)strict["percent"] == 150);
        Check("no cases to read, no card", !Customers(SamSyncCustomers.Build(accounts, Rows(), Rows(), Rows(), Rows(), null, null, now))[0].ContainsKey("drivers"));
    }

    public static void Run()
    {
        CaseDrivers();
        Year();
        Section("Customers from SAMSync");
        var now = new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
        var accounts = Rows(new object[] { "a1", "Fabrikam Ltd", "ACC0020001", "Sam Hill", true, false }, new object[] { "a2", "Alpine Ski House", "", "", true, false },
            new object[] { "a3", "Lapsed Co", "ACC0020003", "Jo Bloggs", true, true }, new object[] { "a4", "  ", "", "", true, false });
        var contacts = Rows(new object[] { "a1", "Lee Lead", "IT Manager", true, true }, new object[] { "a1", "Ann Other", "Buyer", false, false });
        var products = Rows(new object[] { "a1", "Microsoft 365 SIM Connector" }, new object[] { "a1", "Snow Atlas Core" }, new object[] { "a2", "Snow License Manager" });
        var ids = Rows(new object[] { "a1", "snow_atlas_tenant_id" }, new object[] { "a2", "flexera_customer_id" });
        var renewals = Rows(new object[] { "a1", new DateTime(2026, 1, 1) }, new object[] { "a1", new DateTime(2027, 3, 31) }, new object[] { "a1", new DateTime(2028, 3, 31) });
        var profiles = Rows(new object[] { "a2", "Intelligence", "Xensam", 1200, new DateTime(2027, 6, 1), true, "Ivy Analyst", "Sue Support", null, null });
        var projects = Rows(new object[] { "a2", "Snow onboarding", "InProgress", "Onboarding", "Carl Consultant" }, new object[] { "a2", "Old health check", "Completed", "HealthCheck", "Old Hand" });

        var only = SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, null, null, now);
        var list = Customers(only); var fab = list.FirstOrDefault(c => Json.Str(c, "n") == "Fabrikam Ltd");
        Check("every SAMSync customer with a name comes across, lapsed ones marked as such", list.Count == 3 && !list.Any(c => Json.Str(c, "n").Trim() == "") && Json.Bool(list.First(c => Json.Str(c, "n") == "Lapsed Co"), "lapsed") && !Json.Bool(list.First(c => Json.Str(c, "n") == "Lapsed Co"), "active"));
        Check("in name order", string.Join("|", list.Select(c => Json.Str(c, "n"))) == "Alpine Ski House|Fabrikam Ltd|Lapsed Co");
        Check("with their ServiceNow ID, account manager and contacts, lead contact first", fab != null && Json.Str(fab, "sn") == "ACC0020001" && Json.Str(fab, "am") == "Sam Hill" && ((List<object[]>)fab["contacts"]).Select(p => (string)p[0]).SequenceEqual(new[] { "Lee Lead", "Ann Other" }));
        var lead = ((List<object[]>)fab["contacts"])[0];
        Check("the main contact is marked, and so is a contact that came from ServiceNow", (bool)lead[2] && (bool)lead[3] && !(bool)((List<object[]>)fab["contacts"])[1][3]);
        var pickers = SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, null, null, now,
            Rows(new object[] { "Carl Consultant", "Consultant", "SAM Technical" }, new object[] { "", "Lead", "" }, new object[] { "Lena Lead", "Lead", null }, new object[] { "Cara Journey", "User", "Customer Journey" }),
            analysts: Rows(new object[] { "Ivy Analyst" }, new object[] { " " }));
        var cons = (List<object[]>)pickers["consultants"];
        // Open cases: Fabrikam's own ServiceNow case pointing at a Flexera case with no account, a vendor case on Alpine's account, and one with no number
        var t1 = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
        var cases = Rows(
            new object[] { "a1", "c1", "CS0010001", "Agents not reporting", "In Progress", "2 - High", t1, t1, "Sue Support", false, null, "02912345", "ServiceNow", false },
            new object[] { null, "v1", "02912345", "Inventory gap", "Open", null, t1, t1, null, true, "Flexera", null, "Flexera", false },
            new object[] { "a2", "v2", "02999999", "Licence question", "Open", null, t1, t1, null, true, "Flexera", null, "Flexera", false },
            new object[] { "a1", "c2", null, "No number", "Open", null, t1, t1, null, false, null, null, "ServiceNow", false });
        var withCases = Customers(new Dictionary<string, object> { { "customers", SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, null, null, now, null, cases)["customers"] } });
        var fc = withCases.First(c => Json.Str(c, "n") == "Fabrikam Ltd"); var ac = withCases.First(c => Json.Str(c, "n") == "Alpine Ski House");
        var fsn = (List<Dictionary<string, object>>)fc["cases"]; var fv = (List<Dictionary<string, object>>)fc["vcases"]; var av = (List<Dictionary<string, object>>)ac["vcases"];
        Check("a customer's open ServiceNow cases come across, with their assignee and when they were updated; one with no number doesn't",
            fsn.Count == 1 && (string)fsn[0]["number"] == "CS0010001" && (string)fsn[0]["who"] == "Sue Support" && (string)fsn[0]["updated"] == "2026-12-14T10:00:00Z");
        Check("a Flexera case with no account belongs to the customer whose ServiceNow case gives its number, and is linked from it",
            fv.Count == 1 && (string)fv[0]["id"] == "v1" && (string)fsn[0]["refId"] == "v1" && av.Count == 1 && (string)av[0]["id"] == "v2" && ((List<Dictionary<string, object>>)ac["cases"]).Count == 0);
        // Issue #484: a reference with two numbers and a note links both, a link made by hand in Sync counts too, and each Flexera case says which case it's for
        var linkedCases = Rows(
            new object[] { "a1", "c1", "CS0010001", "Agents not reporting", "In Progress", "2 - High", t1, t1, "Sue Support", false, null, "02912345 / NEW 02912346", "ServiceNow", false },
            new object[] { "a1", "c3", "CS0010003", "Second case", "Open", null, t1, t1, null, false, null, null, "ServiceNow", false },
            new object[] { null, "v1", "02912345", "Inventory gap", "Open", null, t1, t1, null, true, "Flexera", null, "Flexera", false },
            new object[] { null, "v3", "02912346", "Second gap", "Open", null, t1, t1, null, true, "Flexera", null, "Flexera", false },
            new object[] { null, "v4", "02912347", "Linked by hand", "Open", null, t1, t1, null, true, "Flexera", null, "Flexera", false });
        var byHand = Customers(new Dictionary<string, object> { { "customers", SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, null, null, now, null, linkedCases,
            vendorLinks: Rows(new object[] { "v4", "c3" }, new object[] { "gone", "c3" }))["customers"] } }).First(c => Json.Str(c, "n") == "Fabrikam Ltd");
        var hsn = ((List<Dictionary<string, object>>)byHand["cases"]).ToDictionary(k => (string)k["id"]); var hv = ((List<Dictionary<string, object>>)byHand["vcases"]).ToDictionary(k => (string)k["id"]);
        Func<object, string> nums = o => string.Join(",", ((List<Dictionary<string, object>>)o).Select(x => (string)x["number"]));
        Check("both numbers in a Vendor Reference link, and a vendor case linked by hand shows on its customer case and with the customer",
            nums(hsn["c1"]["vlinks"]) == "02912345,02912346" && nums(hsn["c3"]["vlinks"]) == "02912347" && hv.Count == 3 && nums(hv["v4"]["for"]) == "CS0010003" && nums(hv["v1"]["for"]) == "CS0010001");
        var raised = Customers(new Dictionary<string, object> { { "customers", SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, null, null, now, null, cases,
            caseIssues: Rows(new object[] { "c1", "agents|stale", true }, new object[] { "v2", null, false }), asked: Rows(new object[] { "a1", "connector|CRM", t1, true }, new object[] { "a1", "coverage|inventory", t1, false }, new object[] { "a1", null, t1, false }))["customers"] } });
        var rc = (List<Dictionary<string, object>>)raised.First(c => Json.Str(c, "n") == "Fabrikam Ltd")["cases"]; var rv = (List<Dictionary<string, object>>)raised.First(c => Json.Str(c, "n") == "Alpine Ski House")["vcases"];
        Check("a case ORBIT raised carries the problem it was raised for, and the rest an empty one", (string)rc[0]["issue"] == "agents|stale" && (string)rv[0]["issue"] == "" && (string)fsn[0]["issue"] == "");
        Check("and whether ORBIT raised it by itself", (bool)rc[0]["auto"] && !(bool)rv[0]["auto"] && !(bool)fsn[0]["auto"]);
        // Who raised it and whose it is, for Team actions, and what came in lately
        Func<object[], string, string, object[]> whose = (r, via, group) => r.Concat(new object[] { null, via, group }).ToArray();
        var came = SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, null, null, now, null, Rows(whose(cases[0], "ServiceNowCustomer", "Asset Intelligence: SAM Technical")),
            recent: Rows(new object[] { "Fabrikam Ltd", "CS0010001", "Agents not reporting", "2026-12-14", "", "ServiceNowCustomer", null, null }, new object[] { "Fabrikam Ltd", "CS0010007", "Done one", "2026-12-08", "2026-12-10", "ORBIT", "Sue Support", null }));
        var cameCase = ((List<Dictionary<string, object>>)Customers(came).First(c => Json.Str(c, "n") == "Fabrikam Ltd")["cases"])[0]; var lately = Json.List(came, "recent");
        Check("a case says who raised it and which team has it, and nothing when that isn't known", (string)cameCase["via"] == "ServiceNowCustomer" && (string)cameCase["group"] == "Asset Intelligence: SAM Technical" && (string)fsn[0]["via"] == "" && (string)fsn[0]["group"] == "");
        Check("what came in lately comes with who raised it, who has it and the day it was finished", lately.Count == 2 && Json.Str(lately[0], "c") == "Fabrikam Ltd" && Json.Str(lately[0], "who") == "" && Json.Str(lately[0], "done") == "" && Json.Str(lately[1], "via") == "ORBIT" && Json.Str(lately[1], "done") == "2026-12-10" && Json.Str(lately[1], "day") == "2026-12-08");
        Check("and it's empty-handed, not empty, when ORBIT can't read it", only["recent"] == null);
        // What they agreed to in a SOW (db/141)
        string contosoId = (string)accounts.First(a => (string)a[1] == "Fabrikam Ltd")[0], proj = "77777777-7777-4777-8777-777777777777";
        var agreed = SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, null, null, now, sow: Rows(new object[] { contosoId, proj, "Install", "SOW-1", "Signed", "", "", null, "", "2026-01-12", "Pat Lead" }, new object[] { contosoId, proj, "Install", "SOW-1", "Agreed", "Devices", "", 1200, "", "2026-01-12", "Pat Lead" }));
        Func<string, List<Dictionary<string, object>>> sowOf = n => Json.List(Customers(agreed).First(c => Json.Str(c, "n") == n), "sow"); var sows = sowOf("Fabrikam Ltd"); var sowLines = Json.List(sows[0], "lines");
        Check("a customer's SOW comes with every line, who agreed it and when", sows.Count == 1 && Json.Str(sows[0], "id") == proj && Json.Str(sows[0], "ref") == "SOW-1" && sowLines.Count == 2 && (int)sowLines[1]["n"] == 1200 && sowLines[0]["n"] == null && Json.Str(sowLines[0], "by") == "Pat Lead" && Json.Str(sowLines[0], "on") == "2026-01-12");
        Check("somebody with none has an empty list, and nobody has one when ORBIT can't read them", sowOf("Alpine Ski House").Count == 0 && Customers(agreed).First(c => Json.Str(c, "n") == "Alpine Ski House").ContainsKey("sow") && !fab.ContainsKey("sow"));
        Func<string, string> waits = n => string.Join("|", Json.List(raised.First(c => Json.Str(c, "n") == n), "asked").Select(a => Json.Str(a, "issue") + " " + Json.Str(a, "at") + " " + Json.Bool(a, "auto")));
        Check("each customer has the problems a case was asked for, and when", waits("Fabrikam Ltd") == "connector|CRM 2026-12-14T10:00:00Z True|coverage|inventory 2026-12-14T10:00:00Z False" && waits("Alpine Ski House") == "");
        Check("and access says when ORBIT can't read those", !(bool)((Dictionary<string, object>)only["access"])["asked"] && !fab.ContainsKey("asked"));
        Check("without the case table (not shared yet) customers still come, with no cases and access saying so",
            !Customers(only).Any(c => c.ContainsKey("cases")) && !(bool)((Dictionary<string, object>)only["access"])["cases"]);
        Check("SAMSync's consultants come too, with their team, and nameless ones don't", cons.Count == 2 && (string)cons[0][0] == "Carl Consultant" && (string)cons[0][1] == "SAM Technical" && (string)cons[1][1] == ""
            && ((List<object[]>)only["consultants"]).Count == 0);
        var ppl = (List<object[]>)pickers["people"];
        Check("the pickers come from SAMSync: every active person with their team, and its Intelligence analysts (F0)", ppl.Count == 3 && ppl.Any(p => (string)p[0] == "Cara Journey" && (string)p[1] == "Customer Journey")
            && ((List<string>)pickers["analysts"]).SequenceEqual(new[] { "Ivy Analyst" }) && ((List<object[]>)only["people"]).Count == 0 && ((List<string>)only["analysts"]).Count == 0);
        Check("products and IDs become ORBIT's platforms, and connectors don't", string.Join(",", (List<string>)fab["plats"]) == "Snow Atlas" && string.Join(",", (List<string>)list[0]["plats"]) == "SLM / SPE,Flexera One");
        Check("their next renewal is the soonest one still to come", Json.Str(fab, "renews") == "2027-03-31");
        Check("without the profile and project grant it says so, and sends no guesses", !Json.Bool(Json.Dict(only, "access"), "profiles") && !Json.Bool(Json.Dict(only, "access"), "projects") && !fab.ContainsKey("intel") && !fab.ContainsKey("projects") && Json.Bool(only, "ok"));

        // 18 Dec 2026: each ServiceNow case opens in ServiceNow. Never a guess: https only, a real ServiceNow id, and only when there's one ServiceNow
            string caseId = "0123456789abcdef0123456789abcdef", caseAt = "https://example.service-now.com/nav_to.do?uri=sn_customerservice_case.do%3Fsys_id%3D" + caseId;
            Func<string[], string, string> caseUrl = (at, id) => SamSyncCustomers.CaseUrl(at == null ? null : at.Select(x => new object[] { x }).ToList(), id);
            Check("a ServiceNow case has its own address in ServiceNow", caseUrl(new[] { "https://example.service-now.com" }, caseId) == caseAt && caseUrl(new[] { "https://example.service-now.com/", "https://example.service-now.com/api" }, caseId) == caseAt);
            Check("and none when ORBIT can't be sure: no connection, two of them, not https, or an odd id", caseUrl(null, caseId) == "" && caseUrl(new[] { "https://one.service-now.com", "https://two.service-now.com" }, caseId) == ""
                && caseUrl(new[] { "http://example.service-now.com" }, caseId) == "" && caseUrl(new[] { "javascript:alert(1)" }, caseId) == "" && caseUrl(new[] { "https://example.service-now.com" }, "x&sysparm=1") == "" && caseUrl(new[] { "https://example.service-now.com" }, null) == "");
            var linked = Customers(SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, null, null, now, null, Rows(
                new object[] { "a1", "c9", "CS9", "Open me", "Open", "", null, null, "", false, "", "", "ServiceNow", false, caseId }, new object[] { "a1", "v9", "F9", "Vendor", "Open", "", null, null, "", true, "Flexera", "", "Flexera", false, caseId }), null, null, null, Rows(new object[] { "https://example.service-now.com" })))
                .Single(c => ((List<Dictionary<string, object>>)c["cases"]).Count == 1);
            Check("the page gets it with the case, and a Flexera case never has one", (string)((List<Dictionary<string, object>>)linked["cases"])[0]["url"] == caseAt && (string)((List<Dictionary<string, object>>)linked["vcases"])[0]["url"] == "");
            var full = Customers(SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, profiles, projects, now)); var alp = full[0];
        Check("with it, their type, devices and people come too", Json.Str(alp, "type") == "Intelligence" && (int)alp["devices"] == 1200 && Json.Str(alp, "intel") == "Ivy Analyst" && Json.Str(alp, "support") == "Sue Support" && Json.Str(alp, "l3") == "");
        Check("their main platform from SAMSync joins the rest", string.Join(",", (List<string>)alp["plats"]) == "SLM / SPE,Flexera One,Xensam");
        Check("with no renewal row, the date on their profile is used", Json.Str(alp, "renews") == "2027-06-01");
        var pj = Json.List(alp, "projects");
        Check("projects come with their consultant, and finished ones are marked closed", pj.Count == 2 && Json.Str(pj[0], "who") == "Carl Consultant" && Json.Bool(pj[0], "open") && !Json.Bool(pj[1], "open"));
        // Main and backup contacts (18 Dec 2026): ServiceNow's primary contact is the main one, the most recently changed of the rest is the backup
        var older = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc); var newer = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        var snContacts = Rows(new object[] { "a1", "Lee Lead", "IT Manager", true, true, "sn-lee", older }, new object[] { "a1", "Pat Primary", "Head of IT", false, true, "sn-pat", older },
            new object[] { "a1", "Bea Recent", "SAM Lead", false, true, "sn-bea", older }, new object[] { "a1", "Al Old", "Buyer", false, false, "", older });
        Func<List<object[]>, List<object[]>, List<object[]>> people = (prim, times) => (List<object[]>)Customers(SamSyncCustomers.Build(accounts, snContacts, products, ids, renewals, null, null, now, null, null, prim, times))
            .First(c => Json.Str(c, "n") == "Fabrikam Ltd")["contacts"];
        var pp = people(Rows(new object[] { "a1", "sn-pat" }), Rows(new object[] { "sn-bea", newer }, new object[] { "sn-lee", older }));
        Check("ServiceNow's primary contact for the account is the main contact, ahead of SAMSync's lead",
            (string)pp[0][0] == "Pat Primary" && (bool)pp[0][2] && !(bool)pp[0][4] && pp.Count(p => (bool)p[2]) == 1);
        Check("the backup is the contact ServiceNow changed most recently after the main one, and there's only one",
            (string)pp[1][0] == "Bea Recent" && (bool)pp[1][4] && !(bool)pp[1][2] && pp.Count(p => (bool)p[4]) == 1 && pp.Count == 4);
        var noPrim = people(null, null);
        Check("with no primary from ServiceNow, SAMSync's lead is the main contact and someone else is the backup",
            (string)noPrim[0][0] == "Lee Lead" && (bool)noPrim[0][2] && (bool)noPrim[1][4] && (string)noPrim[1][0] != "Lee Lead");
        var gone = people(Rows(new object[] { "a1", "sn-somebody-not-here" }), null);
        Check("a primary contact SAMSync doesn't have falls back to the lead", (string)gone[0][0] == "Lee Lead" && (bool)gone[0][2]);
        var one = (List<object[]>)Customers(SamSyncCustomers.Build(accounts, Rows(new object[] { "a1", "Solo Person", "CIO", false, true, "sn-solo", older }), products, ids, renewals, null, null, now, null, null, Rows(new object[] { "a1", "sn-solo" }), null))
            .First(c => Json.Str(c, "n") == "Fabrikam Ltd")["contacts"];
        Check("with only one contact, they're the main one and there's no backup", one.Count == 1 && (bool)one[0][2] && !(bool)one[0][4]);
        var noLead = (List<object[]>)Customers(SamSyncCustomers.Build(accounts, Rows(new object[] { "a1", "Al Old", "Buyer", false, false, "", older }, new object[] { "a1", "Bo Other", "Buyer", false, false, "", newer }), products, ids, renewals, null, null, now))
            .First(c => Json.Str(c, "n") == "Fabrikam Ltd")["contacts"];
        Check("with no primary and no lead nobody is called main or backup", !noLead.Any(p => (bool)p[2] || (bool)p[4]));

        // HOT customers, as SAMSync has them (18 Dec 2026)
        var hotStart = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var hotProfiles = Rows(new object[] { "a2", "Intelligence", "Xensam", 1200, new DateTime(2027, 6, 1), true, "Ivy Analyst", "Sue Support", null, null, true, "Amber" },
            new object[] { "a1", "Platform", null, 0, null, false, null, null, null, null, true, null }, new object[] { "a3", "Platform", null, 0, null, false, null, null, null, null, false, "Red" });
        var hotList = Customers(SamSyncCustomers.Build(accounts, contacts, products, ids, renewals, hotProfiles, null, now, null, null, null, null, Rows(new object[] { "a2", hotStart, "Renewal at risk" })));
        Func<string, Dictionary<string, object>> hotOf = n => { var c = hotList.First(x => Json.Str(x, "n") == n); return c.ContainsKey("hot") ? (Dictionary<string, object>)c["hot"] : null; };
        Check("a customer SAMSync has made HOT comes across HOT, with its level, since when and why",
            hotOf("Alpine Ski House") != null && (string)hotOf("Alpine Ski House")["level"] == "Amber" && (string)hotOf("Alpine Ski House")["since"] == "2026-12-01T08:00:00Z" && (string)hotOf("Alpine Ski House")["why"] == "Renewal at risk");
        Check("HOT with no level counts as Red, as SAMSync shows it, and a level on a customer that isn't HOT doesn't make them HOT",
            (string)hotOf("Fabrikam Ltd")["level"] == "Red" && (string)hotOf("Fabrikam Ltd")["since"] == "" && hotOf("Lapsed Co") == null);
        Check("without SAMSync's HOT columns nobody is HOT", !full.Any(c => c.ContainsKey("hot")));
        Check("a table or column SAMSync hasn't added or shared yet only skips that part; anything else fails the read",
            SamSyncCustomers.NotYet("42501") && SamSyncCustomers.NotYet("42P01") && SamSyncCustomers.NotYet("42703") && !SamSyncCustomers.NotYet("08006") && !SamSyncCustomers.NotYet("42601") && !SamSyncCustomers.NotYet(null));
        var second = SamSyncCustomers.Build(Rows(new object[] { "a9", "Contoso", "", "", true, false }), Rows(), Rows(), Rows(), Rows(),
            Rows(new object[] { "a9", "Platform", "Snow Atlas", 0, null, false, null, null, null, null, false, null }), null, DateTime.UtcNow,
            otherPlatforms: Rows(new object[] { "a9", "Xensam" }, new object[] { "a9", "Dex" }, new object[] { "a9", "Zluri" }, new object[] { "a9", "Unheard Of" }));
        Check("a customer is on their other platforms too", ((List<string>)Customers(second)[0]["plats"]).SequenceEqual(new[] { "Snow Atlas", "Xensam", "Aternity", "Zluri" }));
        Check("SAMSync's platform words map to ORBIT's, and others to none", SamSyncCustomers.Platform("snow_slm") == "SLM / SPE" && SamSyncCustomers.Platform("Snow Atlas") == "Snow Atlas" && SamSyncCustomers.Platform("Flexera One Cloud Cost Optimization") == "Flexera CCO"
            && SamSyncCustomers.Platform("Flexera One IT Visibility") == "IT Visibility" && SamSyncCustomers.Platform("Xensam") == "Xensam" && SamSyncCustomers.Platform("Aternity") == "Aternity" && SamSyncCustomers.Platform("Riverbed Aternity DEX") == "Aternity" && SamSyncCustomers.Platform("Microsoft 365 SIM Connector") == null && SamSyncCustomers.Platform(null) == null);
        Check("and so do the admin console's connection types, but not the ones that aren't a customer's platform", new[] { "SnowAtlas", "SnowSLM", "FlexeraOne", "FlexeraCCO", "Xensam", "Aternity" }.Select(SamSyncCustomers.Platform).SequenceEqual(new[] { "Snow Atlas", "SLM / SPE", "Flexera One", "Flexera CCO", "Xensam", "Aternity" })
            && new[] { "ServiceNow", "FlexeraDocs", "FlexeraCommunity", "MicrosoftGraph", "CustomRest", "Smtp", "NotificationWebhook", "AzureOpenAI", "OutgoingWebhook" }.All(x => SamSyncCustomers.Platform(x) == null));
        Func<string, List<object[]>, string> platsOf = (n, live) => string.Join("|", (List<string>)Customers(SamSyncCustomers.Build(accounts, contacts, Rows(new object[] { "a1", "Snow Atlas Core" }), Rows(), renewals, null, null, now, connected: live)).First(c => Json.Str(c, "n") == n)["plats"]);
        var live_ = Rows(new object[] { "a1", "SnowAtlas" }, new object[] { "a1", "FlexeraCCO" }, new object[] { "a2", "FlexeraOne" }, new object[] { "a2", "ServiceNow" });
        Check("connecting a customer in the admin console puts them on that platform, with no product in SAMSync, and never twice", platsOf("Fabrikam Ltd", live_) == "Snow Atlas|Flexera CCO" && platsOf("Alpine Ski House", live_) == "Flexera One");
        Check("without leave to read the connections, their products still count", platsOf("Fabrikam Ltd", null) == "Snow Atlas" && platsOf("Alpine Ski House", null) == "");

        Section("Handing them to the pages");
        var feed = new Feed(); var store = new OrbitStore(new Nowhere(), "samsync") { SamSync = feed };
        var kim = new Visitor { Id = "samsync:kim", Email = "kim@softcat.example", Name = "Kim Test", Role = "Admin", Team = "SAM Technical" };
        Func<object[], Answer> ask = pairs => new Answer(store.Handle(Json.Write(With(pairs)), kim));
        var e = ask(new object[] { "op", "enter" }); string t = e.Text("token");
        Check("before the first read, nothing is sent", e.Ok && e["samsync"] == null && ask(new object[] { "op", "sync", "token", t })["samsync"] == null);
        only["v"] = 1; feed.Latest = only;
        Check("signing in brings the latest read", ask(new object[] { "op", "enter" }).Size("samsync", "customers") == 3);
        Check("sync sends it to a page that hasn't got it", ask(new object[] { "op", "sync", "token", t, "srev", 0 }).Number("samsync", "v") == 1);
        Check("and not again once it has", ask(new object[] { "op", "sync", "token", t, "srev", 1 })["samsync"] == null);
        Check("nobody signed out gets it", ask(new object[] { "op", "sync", "token", "nope", "srev", 0 })["samsync"] == null);
        Check("the reader only ever reads", !File.ReadAllText(Source("src", "Orbit.Web", "SamSyncCustomers.cs")).Split('"').Where((s, i) => i % 2 == 1).Any(s => System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(INSERT|UPDATE|DELETE|TRUNCATE|DROP|ALTER|GRANT|CREATE)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)));

        Section("Source health from the admin console's connections");
        var none = SourceHealth.Build(null, now);
        Check("when ORBIT can't read the connections yet, it says so with nothing made up", Json.Bool(none, "ok") && !Json.Bool(none, "read") && Json.List(none, "sources").Count == 0);
        var health = Json.List(SourceHealth.Build(Rows(new object[] { "ServiceNow", true, false, now.AddHours(-1) }, new object[] { "ServiceNow", true, true, null }, new object[] { "SnowAtlas", false, true, now }), now), "sources");
        Check("per type, in name order: turned on, failing (only those on) and the newest sync",
            string.Join("|", health.Select(x => Json.Str(x, "type") + Json.Str(x, "on") + Json.Str(x, "off") + Json.Str(x, "failing") + Json.Str(x, "last"))) == "ServiceNow2012026-12-15T08:00:00Z|SnowAtlas010");
        Check("Source health only ever reads", !File.ReadAllText(Source("src", "Orbit.Web", "SourceHealth.cs")).Split('"').Where((s, i) => i % 2 == 1).Any(s => System.Text.RegularExpressions.Regex.IsMatch(s, @"\b(INSERT|UPDATE|DELETE|DROP|ALTER|GRANT|TRUNCATE)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)));
    }

    // A file in ORBIT's source, found by walking up from where the tests run
    static string Source(params string[] path)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            string p = Path.Combine(new[] { d.FullName }.Concat(path).ToArray());
            if (File.Exists(p)) return p;
        }
        throw new FileNotFoundException(string.Join("/", path));
    }
}
