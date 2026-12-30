// Checks Customer Journey: what the pages are given from Sync's tables (SamSyncCustomers.cs), who may change what (Journey.cs), and how ORBIT passes it on (OrbitStore.cs).
// No database: the rows are made up, in the order the queries give them. PostgresTests.cs checks the queries and the saving against a real one
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static Program;

static class JourneyTests
{
    public static void Run() { Feed(); Rules(); Asked(); }

    const string cust = "11111111-1111-1111-1111-111111111111", row = "22222222-2222-2222-2222-222222222222", svc = "33333333-3333-3333-3333-333333333333", promise = "44444444-4444-4444-4444-444444444444";
    static List<object[]> Rows(params object[][] r) { return r.ToList(); }
    static Dictionary<string, object> Built(JourneyRows j, List<object[]> projects = null)
    {
        var accounts = Rows(new object[] { "a1", "Fabrikam Ltd", new string('a', 32), "Sam Hill", true, false }, new object[] { "a2", "Alpine Ski House", "", "", true, false });
        return SamSyncCustomers.Build(accounts, Rows(), Rows(), Rows(), Rows(), Rows(), projects ?? Rows(), new DateTime(2026, 12, 25, 9, 0, 0, DateTimeKind.Utc), caseSites: Rows(new object[] { "https://softcat.service-now.com/api" }), journey: j);
    }

    static void Feed()
    {
        Section("Customer Journey, from the tables shared with Sync");
        var projects = Rows(new object[] { "a1", "Snow Atlas setup", "In Progress", "Implementation", "Carl Consultant", "p1", "2026-12-01", "2027-01-20", "Their firewall change", null }, new object[] { "a1", "First one", "Completed", "Implementation", "Carl Consultant", "p2", "2026-05-01", null, "", "2026-06-10" });
        var j = new JourneyRows
        {
            Steps = Rows(new object[] { "p1", "Kick-off", "Completed", "Carl Consultant", "2026-12-01", "2026-12-02" }, new object[] { "p1", "Install the connector", "In Progress", "Carl Consultant", "2026-12-10", "2026-12-11" }, new object[] { "p1", "Sign-off", "New", "", "" }),
            Notes = Rows(new object[] { "p1", "Waiting for their change window on Tuesday.", new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc), "Carl Consultant" }),
            Services = Rows(new object[] { svc, "Everyday service", "Snow Atlas", "Stops", 12, "working days", 3, 30 }), Promises = Rows(new object[] { svc, promise, "A review every three months", "cjt", 3, "QBR" }),
            Meetings = Rows(new object[] { "a1", "m1", "Journey review", "QBR", "Confirmed", "2027-01-12", "10:00", 60, "Ann Journey", "sarah@fabrikam.example", "", "https://teams.microsoft.com/l/x", "2026-12-20T09:00:00.000001" }, new object[] { "a1", "m2", "Call", "Call", "Planned", "2027-02-12", "", 0, "", "", "", "javascript:alert(1)", "x" }),
            Deals = Rows(new object[] { "a1", "d1", new DateTime(2026, 4, 1), new DateTime(2027, 3, 31), svc, null, "", "", null, "x" }, new object[] { "a1", "d2", new DateTime(2027, 4, 1), new DateTime(2028, 3, 31), null, new DateTime(2026, 12, 1), "Ann Journey", "Staying", new DateTime(2026, 12, 3), "x" }),
            Spoken = Rows(new object[] { "a1", "s1", "Call", "2026-12-18", "Sarah", "Spoke about the move", "Happy", "2027-01-05", "Ann Journey", false, "Ann Journey" }),
            Kept = Rows(new object[] { "a1", promise, "2026-10-12" }), Tickets = Rows(new object[] { "a1", 8, 9 }),
        };
        var all = Built(j, projects); var list = Json.List(all, "customers").OrderByDescending(x => Json.Str(x, "n")).ToList(); var c = list[0]; var ps = Json.List(c, "projects"); var p = ps[0]; var steps = Json.List(p, "steps");
        Check("everything the consultant is doing comes with the project: every step, what's done, who has it, when it should finish, what it's waiting on and the last note",
            steps.Count == 3 && Json.Bool(steps[0], "done") && Json.Bool(steps[1], "now") && !Json.Bool(steps[2], "done") && Json.Str(steps[1], "who") == "Carl Consultant" && Json.Str(p, "due") == "2027-01-20" && Json.Str(p, "wait") == "Their firewall change" && Json.Str(Json.Dict(p, "note"), "text").StartsWith("Waiting for") && Json.Str(Json.Dict(p, "note"), "who") == "Carl Consultant");
        Check("a step that's done says the day it was ticked off, and one that isn't doesn't, however lately it changed", Json.Str(steps[0], "on") == "2026-12-02" && Json.Str(steps[1], "on") == "" && Json.Str(steps[2], "on") == "");
        Check("a finished one says the day it finished, which is when their first 90 days start", !Json.Bool(ps[1], "open") && Json.Str(ps[1], "finished") == "2026-06-10" && Json.List(ps[1], "steps").Count == 0);
        // Issues #781 and #782: who needs replacing, and the time state, on open projects only
        var flagged = Rows(new object[] { "a1", "Short of time", "In Progress", "Implementation", "Carl Consultant", "p1", "", "", "", null, "Cam Journey", "10", "false", true, "SAM Technical", false, "Delivery" },
            new object[] { "a1", "Finished", "Completed", "Implementation", "Carl Consultant", "p2", "", "", "", null, "", "10", "false", true, null, null, null });
        var timed = new JourneyRows { Steps = Rows(new object[] { "p1", "Long one", "In Progress", "", "", "", "10", "9" }, new object[] { "p1", "Still to do", "New", "", "", "", "3", null }) };
        var two = Json.List(Json.List(Built(timed, flagged), "customers").Single(x => Json.Str(x, "n") == "Fabrikam Ltd"), "projects"); var time = Json.Dict(two[0], "time");
        Check("an open project says its consultant has left and its CJT has moved team", Json.Str(two[0], "whoGone") == "Left" && Json.Str(two[0], "cjtGone") == "Moved team" && !two[1].ContainsKey("whoGone") && !two[1].ContainsKey("time"));
        Check("and that it may run out of time: 9 used, 1 left on the first and 3 to come against 10", Json.Str(time, "state") == "AtRisk" && Convert.ToDecimal(time["forecast"], System.Globalization.CultureInfo.InvariantCulture) == 13);
        var meets = Json.List(c, "meets"); Check("their meetings, with the time and how to join, and never a link that isn't https", meets.Count == 2 && Json.Str(meets[0], "time") == "10:00" && Json.Str(meets[0], "join").StartsWith("https://teams") && Json.Str(meets[1], "join") == "");
        var deals = Json.List(c, "deals"); Check("the last day to decide is worked out from the service they're on, counting back 12 working days past two bank holidays at Easter", Json.Str(deals[0], "by") == "2027-03-11");
        Check("and it's empty when nobody has said which service it is, with what they answered kept", Json.Str(deals[1], "by") == "" && Json.Str(deals[1], "answer") == "Staying" && Json.Str(deals[1], "told") == "2026-12-01");
        Check("what was spoken about, what's next, which promises were kept, and how busy their tickets are", Json.Str(Json.List(c, "spoke")[0], "next") == "2027-01-05" && Json.Str(Json.Dict(c, "kept"), promise) == "2026-10-12" && string.Join(",", (object[])c["tix"]) == "8,9");
        Check("the link to everything they have open in ServiceNow, only when ORBIT has their id", Json.Str(c, "queue").StartsWith("https://softcat.service-now.com/nav_to.do?uri=sn_customerservice_case_list") && Json.Str(list[1], "queue") == "");
        Check("a customer with nothing yet has empty lists, not missing ones", Json.List(list[1], "meets").Count == 0 && list[1].ContainsKey("meets") && string.Join(",", (object[])list[1]["tix"]) == "0,0");
        var s = Json.List(all, "services"); Check("our services and what each one promises", s.Count == 1 && Json.Int(s[0], "reviews") == 3 && Json.Str(Json.List(s[0], "promises")[0], "counts") == "QBR" && Json.Bool(Json.Dict(all, "access"), "journey"));

        var before = Built(null, Rows(new object[] { "a1", "Snow Atlas setup", "In Progress", "Implementation", "Carl Consultant" })); var b = Json.List(before, "customers").First(x => Json.Str(x, "n") == "Fabrikam Ltd");
        Check("before the shared database has been updated, the pages are told so rather than shown nothing", !Json.Bool(Json.Dict(before, "access"), "journey") && !Json.Bool(Json.Dict(before, "access"), "steps") && !b.ContainsKey("meets") && !b.ContainsKey("deals") && !Json.List(b, "projects")[0].ContainsKey("steps"));
        Check("and a customer's priorities are never sent, because Customer Journey don't use them", !Json.Write(all).Contains("prior", StringComparison.OrdinalIgnoreCase));
    }

    static string Why(string what, string home, bool admin, params object[] pairs) { try { Journey.Check(what, With(pairs), home, admin); return ""; } catch (JourneyRefused e) { return e.Code; } }
    static object[] Book(params object[] more) { return new object[] { "account", cust, "kind", "QBR", "title", "Journey review", "day", "2027-01-12", "time", "10:00", "mins", 60 }.Concat(more).ToArray(); }

    static void Rules()
    {
        Section("Who may book, write up and answer");
        Check("Customer Journey, Intelligence and admins can book, and nobody else", Why("book", "cjt", false, Book()) == "" && Why("book", "intel", false, Book()) == "" && Why("book", "tech", true, Book()) == "" && Why("book", "tech", false, Book()) == "denied");
        var known = new object[] { "account", cust, "factor", "noActivity", "facts", "never", "reason", "Summer break" };
        Check("anybody who can change things can mark a risk factor as known, but only a real one and with a reason", Why("known", "tech", false, known) == "" && Why("known", "cjt", false, "account", cust, "factor", "score", "facts", "1", "reason", "x") == "bad" && Why("known", "cjt", false, "account", cust, "factor", "noActivity", "facts", "never", "reason", " ") == "bad");
        Check("any team can acknowledge or snooze an unusual change, for a sensible number of days", Why("alertack", "tech", false, "account", cust, "id", row) == "" && Why("alertsnooze", "dex", false, "account", cust, "id", row, "days", 30) == "" && Why("alertsnooze", "tech", false, "account", cust, "id", row, "days", 400) == "bad");
        Check("only an admin can change what our services give", Why("services", "cjt", false) == "denied");
        var wrote = new object[] { "account", cust, "kind", "Call", "day", "2026-12-20", "summary", "Spoke about the move" };
        Check("any team can write up a call, because every team speaks to customers", Why("wrote", "tech", false, wrote) == "" && Why("wrote", "dex", false, wrote) == "");
        Check("not one with nothing said, or on a day that hasn't happened", Why("wrote", "cjt", false, "account", cust, "kind", "Call", "day", "2026-12-20", "summary", " ") == "bad" && Why("wrote", "cjt", false, "account", cust, "kind", "Call", "day", "2059-01-01", "summary", "x") == "bad");
        Check("a meeting needs a real time and a kind Sync knows", Why("book", "cjt", false, Book("time", "25:00").Where((x, i) => i != 8 && i != 9).ToArray()) == "bad" && Why("book", "cjt", false, "account", cust, "kind", "Party", "title", "x", "day", "2027-01-12", "time", "10:00", "mins", 60) == "bad");
        Check("and its title can't say anything about their health score, because the customer sees it", Why("book", "cjt", false, "account", cust, "kind", "QBR", "title", "Your technical health score", "day", "2027-01-12", "time", "10:00", "mins", 60) == "bad");
        Check("a report needs its days the right way round", Why("report", "cjt", false, "account", cust, "from", "2026-01-01", "to", "2026-03-31") == "" && Why("report", "cjt", false, "account", cust, "from", "2026-03-31", "to", "2026-01-01") == "bad");
        var clean = Journey.Check("wrote", With(wrote.Concat(new object[] { "created_by_user_id", row, "archived_at", "now" }).ToArray()), "cjt", false);
        Check("nothing else a tampered page sends gets any further", !clean.Keys.Any(k => k.Contains("created") || k.Contains("archived")));
        Check("KEEP IN STEP: the kinds of meeting are ones the database takes, and the answers and units too", InDatabase(Journey.MeetingKinds, "ck_calendar_event_type") && InDatabase(Journey.Answers, "ck_account_renewals_answer") && InDatabase(Journey.IfSilent, "if_silent IN") && InDatabase(Journey.Teams, "team IN") && InDatabase(NoticeDays.Units, "notice_unit IN"));
    }
    // Every word is inside the list that follows this in db/118
    static bool InDatabase(string[] words, string after)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory); while (!File.Exists(Path.Combine(d.FullName, "db", "118_customer_journey.sql"))) d = d.Parent;
        string sql = File.ReadAllText(Path.Combine(d.FullName, "db", "118_customer_journey.sql")); int at = sql.IndexOf("CONSTRAINT " + after, StringComparison.Ordinal); if (at < 0) at = sql.IndexOf(after, StringComparison.Ordinal);
        string list = sql.Substring(sql.IndexOf(" IN (", sql.IndexOf(after.StartsWith("ck_") ? "ADD CONSTRAINT " + after : after, StringComparison.Ordinal) - 1, StringComparison.Ordinal)); list = list.Substring(0, list.IndexOf("))", StringComparison.Ordinal));
        return words.All(w => list.Contains("'" + w + "'"));
    }

    class Shared : ISavedWork { public bool KeepsLog { get { return true; } } public List<string> Read() { return new List<string>(); } public void Write(string json, IList<Done> done = null) { } }
    class Reading : ISamSyncFeed { public int Reads; public Dictionary<string, object> Latest { get { return With("v", Reads, "customers", new List<object>()); } } public Dictionary<string, object> Year { get { return null; } } public void Read() { Reads++; } }
    class Pretend : IJourney
    {
        public string Did = "", By = "", Refuse; public Dictionary<string, object> Last;
        public void Do(string what, Dictionary<string, object> ask, string who) { if (Refuse != null) throw new JourneyRefused("again", Refuse); Did = what; By = who; Last = ask; }
        public Dictionary<string, object> Report(string account, string from, string to) { return With("tickets", With("opened", 4), "spoke", new List<Dictionary<string, object>> { With("kind", "Call", "day", "2026-12-01", "people", "Sarah", "summary", "Our private notes", "outcome", "Risky", "next", "", "nextWho", "", "done", false) }); }
    }

    static void Asked()
    {
        Section("Booking and writing up from the pages");
        var calls = new Pretend(); var feed = new Reading(); var store = new OrbitStore(new Shared(), "samsync") { SamSync = feed, Calls = calls }; string raw = "";
        Func<string, string, string, Visitor> who = (n, role, team) => new Visitor { Id = "samsync:" + n, Email = n + "@x.example", Name = n, Role = role, Team = team };
        Func<OrbitStore, Visitor, object[], Answer> ask = (s, v, q) => { raw = s.Handle(Json.Write(With(q)), v); return new Answer(raw); };
        Visitor cara = who("cara", "Consultant", "Customer Journey Team"), tom = who("tom", "Consultant", "SAM Technical"), ann = who("ann", "ReadOnly", "Customer Journey Team");
        var me = ask(store, cara, new object[] { "op", "enter" }); string t = me.Text("token"), toms = ask(store, tom, new object[] { "op", "enter" }).Text("token"), anns = ask(store, ann, new object[] { "op", "enter" }).Text("token");
        Check("the pages are told they can book here", me.Yes("me", "journey"));
        Func<string, object[], object[]> op = (name, more) => new object[] { "op", name }.Concat(more).ToArray();
        int reads = feed.Reads; var a = ask(store, cara, op("cj.book", Book("token", t)));
        Check("a call booked in ORBIT is saved as that person's, and everyone sees it straight away", a.Ok && calls.Did == "book" && calls.By == "samsync:cara" && feed.Reads == reads + 1 && a["samsync"] != null);
        Check("somebody signed out can't, nor somebody whose account can only look, nor a team that doesn't book", ask(store, cara, op("cj.book", Book("token", "made-up"))).Code == "signin" && ask(store, ann, op("cj.book", Book("token", anns))).Code == "denied" && ask(store, tom, op("cj.book", Book("token", toms))).Code == "denied");
        // Owner decision, 30 Dec 2026: as Sync's RenewalsWrite. Every role that may change things, whatever the team; never ReadOnly or a role ORBIT doesn't know
        Func<Visitor, Answer> mark = v => { string token = ask(store, v, new object[] { "op", "enter" }).Text("token"); return ask(store, v, op("cj.known", new object[] { "token", token, "account", cust, "factor", "noActivity", "facts", "never", "reason", "Summer break" })); };
        Check("every role Sync lets edit renewals can mark a risk as known", new[] { "Admin", "Lead", "Consultant", "Support", "CJT" }.All(role => mark(who("k" + role, role, "SAM Technical")).Ok && calls.Did == "known"));
        calls.Did = "";
        Check("and nobody else can, even from Customer Journey", new[] { "ReadOnly", "Visitor", "" }.All(role => mark(who("n" + role, role, "Customer Journey")).Code == "denied") && calls.Did == "");
        calls.Refuse = "Somebody else changed it."; Check("and when it can't be saved, the page is told why", ask(store, cara, op("cj.book", Book("token", t))).Code == "again" && raw.Contains("Somebody else")); calls.Refuse = null;
        var days = new object[] { "account", cust, "from", "2026-12-01", "to", "2026-12-24" };
        Check("our own report has what was said on each call", ask(store, ann, op("cj.report", days.Concat(new object[] { "token", anns, "for", "us" }).ToArray())).Ok && raw.Contains("Our private notes"));
        Check("the customer's never does, only that we spoke and when, and that's what you get unless you ask for ours", ask(store, cara, op("cj.report", days.Concat(new object[] { "token", t, "for", "them" }).ToArray())).Ok && raw.Contains("2026-12-01") && !raw.Contains("private") && !raw.Contains("Risky") && !raw.Contains("Sarah")
            && ask(store, cara, op("cj.report", days.Concat(new object[] { "token", t }).ToArray())).Ok && !raw.Contains("private"));
        var alone = new OrbitStore(new Shared(), "samsync"); var mine = ask(alone, cara, new object[] { "op", "enter" });
        Check("a copy that isn't next to Sync says so, and hides the buttons", !mine.Yes("me", "journey") && ask(alone, cara, op("cj.book", Book("token", mine.Text("token")))).Code == "denied");
    }
}