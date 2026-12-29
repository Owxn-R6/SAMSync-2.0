// Customer Journey's work: booking calls, writing them up, and recording what a customer bought and what they answered.
// All of it is kept in the tables ORBIT shares with Sync, so what's done here shows there, and the other way round. JourneyWork.cs (Orbit.Web) saves it.
// This file is who may do what, and whether what the page sent makes sense. OrbitStore.cs calls it (JourneyAsk)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

public interface IJourney
{
    // Saves one change, with its log line. ask is what Journey.Check gave back. who is the person, as OrbitStore knows them ("samsync:" and their id). Throws JourneyRefused when it can't be saved
    void Do(string what, Dictionary<string, object> ask, string who);
    // The numbers for one customer's report, both days included (yyyy-MM-dd). CAREFUL: customers get these, so never a health score
    Dictionary<string, object> Report(string account, string from, string to);
}

// Why something wasn't saved, in words for the person. Code "again" means somebody else changed it first
public sealed class JourneyRefused : Exception { public readonly string Code; public JourneyRefused(string code, string words) : base(words) { Code = code; } }

public static class Journey
{
    // KEEP IN STEP: ck_calendar_event_type in db/118. Sync's Reminder, Consultancy and Custom aren't meetings ORBIT books
    public static readonly string[] MeetingKinds = { "QBR", "Call", "Check-in", "Kick-off", "Sign-off", "Session", "Healthcheck" };
    // KEEP IN STEP: the first values of Sync's list of activity types (ActivityType in db/092)
    public static readonly string[] WriteUpKinds = { "Call", "Meeting", "QBR", "Workshop", "Email", "Site visit" };
    // KEEP IN STEP: ck_account_renewals_answer in db/118 and RENEWAL_ANSWERS in frontend/src/types.ts
    public static readonly string[] Answers = { "Staying", "Not sure", "Leaving" };
    // KEEP IN STEP: the checks on samsync.services and service_promises in db/118
    public static readonly string[] IfSilent = { "Renews", "Stops", "Ask" }, Teams = { "tech", "intel", "deliv", "dex", "cjt", "finops" }, CountsAs = { "", "Call", "Meeting", "QBR", "Workshop" };
    // KEEP IN STEP: the factor check in db/155
    public static readonly string[] RiskFactors = { "caseSpike", "noActivity", "championQuiet", "licenceShortfall", "lowSurvey", "scoreFalling" };
    static readonly int[] ReviewMonths = { 0, 3, 6, 12 };

    // What the page asked for, checked, with only the fields that belong. Pages can be tampered with, so nothing else gets any further.
    // Anybody who isn't look-only can write up a call or tick off a promise, because every team speaks to customers. Booking and renewals belong to the people who look after them
    public static Dictionary<string, object> Check(string what, Dictionary<string, object> q, string home, bool admin)
    {
        var a = new Dictionary<string, object>();
        if (what == "services") { if (!admin) throw new JourneyRefused("denied", "Only an ORBIT admin can change our services."); Service(q, a); return a; }
        a["account"] = Id(q, "account", false);
        if ((what == "book" || what == "cancel" || what == "renewal") && !admin && home != "cjt" && home != "intel") throw new JourneyRefused("denied", "Only Customer Journey, SAM Intelligence and admins can change that.");
        if (what == "report")
        {
            a["from"] = Day(q, "from", false); a["to"] = Day(q, "to", false);
            if (string.CompareOrdinal((string)a["from"], (string)a["to"]) > 0) throw Bad();
        }
        else if (what == "book")
        {
            a["id"] = Id(q, "id", true); a["at"] = Words(q, "at", 40, "");
            a["kind"] = One(q, "kind", MeetingKinds); a["title"] = Words(q, "title", 160, "Give the meeting a title.");
            a["day"] = Day(q, "day", false); a["time"] = Words(q, "time", 5, "Pick a time.");
            if (!Regex.IsMatch((string)a["time"], @"\A([01][0-9]|2[0-3]):[0-5][0-9]\z")) throw new JourneyRefused("bad", "Pick a time.");
            a["mins"] = Number(q, "mins", 5, 480); a["people"] = Words(q, "people", 500, ""); a["note"] = Words(q, "note", 2000, "");
            // The title goes in the invite, and a customer never learns they have a health score (owner decision, 23 Dec 2026)
            if (CaseRaising.MentionsHealthScore((string)a["title"])) throw new JourneyRefused("bad", "Take their technical health score out of the title. Customers see it in the invite.");
        }
        else if (what == "cancel") { a["id"] = Id(q, "id", false); a["at"] = Words(q, "at", 40, ""); }
        else if (what == "wrote")
        {
            a["id"] = Id(q, "id", true); a["kind"] = One(q, "kind", WriteUpKinds); a["day"] = Day(q, "day", false);
            if (string.CompareOrdinal((string)a["day"], OrbitStore.UkDay(DateTime.UtcNow)) > 0) throw new JourneyRefused("bad", "That day hasn't happened yet.");
            a["people"] = Words(q, "people", 500, ""); a["summary"] = Words(q, "summary", 4000, "Say what you spoke about."); a["outcome"] = Words(q, "outcome", 2000, "");
            a["next"] = Day(q, "next", true); a["nextWho"] = Words(q, "nextWho", 120, "");
        }
        else if (what == "follow") { a["id"] = Id(q, "id", false); a["done"] = Done(q); }
        else if (what == "renewal")
        {
            a["id"] = Id(q, "id", false); a["at"] = Words(q, "at", 40, "");
            a["service"] = Id(q, "service", true); a["told"] = Day(q, "told", true); a["answer"] = Json.Str(q, "answer") == "" ? "" : One(q, "answer", Answers);
        }
        else if (what == "known")
        {
            a["factor"] = One(q, "factor", RiskFactors); a["facts"] = Words(q, "facts", 500, "That factor no longer applies.");
            a["reason"] = Words(q, "reason", 500, "Say why this is known.");
        }
        // Issue #682: an unusual device or licence change. Anyone who can change things may, as for a promise
        else if (what == "alertack") a["id"] = Id(q, "id", false);
        else if (what == "alertsnooze") { a["id"] = Id(q, "id", false); a["days"] = Number(q, "days", 1, 90); }
        else if (what == "kept") { a["promise"] = Id(q, "promise", false); a["day"] = Day(q, "day", false); a["done"] = Done(q); }
        else throw Bad();
        return a;
    }

    static void Service(Dictionary<string, object> q, Dictionary<string, object> a)
    {
        a["id"] = Id(q, "id", true);
        if (Json.Bool(q, "off")) { if ((string)a["id"] == "") throw Bad(); a["off"] = true; return; }
        a["name"] = Words(q, "name", 120, "Give the service a name."); a["plat"] = Words(q, "plat", 40, ""); a["silent"] = One(q, "silent", IfSilent); a["unit"] = One(q, "unit", NoticeDays.Units);
        a["amount"] = Json.Str(q, "amount") == "" ? null : (object)Number(q, "amount", 1, 400);
        a["reviews"] = Number(q, "reviews", 0, 12); if (!ReviewMonths.Contains((int)a["reviews"])) throw Bad();
        a["calls"] = Number(q, "calls", 0, 366);
        a["promises"] = Json.List(q, "promises").Take(40).Select(p => new Dictionary<string, object> { { "id", Id(p, "id", true) }, { "what", Words(p, "what", 200, "Say what we promise, or take the line out.") },
            { "team", One(p, "team", Teams) }, { "every", Number(p, "every", 0, 24) }, { "counts", One(p, "counts", CountsAs) } }).ToList();
    }

    static JourneyRefused Bad() { return new JourneyRefused("bad", "That request wasn't understood."); }
    static bool Done(Dictionary<string, object> q) { return !q.ContainsKey("done") || Json.Bool(q, "done"); }
    static string Id(Dictionary<string, object> q, string k, bool empty) { string v = Json.Str(q, k); Guid g; if (v == "" && empty) return ""; if (!Guid.TryParseExact(v, "D", out g)) throw Bad(); return g.ToString(); }
    static string One(Dictionary<string, object> q, string k, string[] allowed) { string v = Json.Str(q, k); if (!allowed.Contains(v)) throw Bad(); return v; }
    static int Number(Dictionary<string, object> q, string k, int from, int to) { int? v = Json.Int(q, k); if (v == null || v < from || v > to) throw Bad(); return v.Value; }
    static string Day(Dictionary<string, object> q, string k, bool empty)
    {
        string v = Json.Str(q, k); DateTime d; if (v == "" && empty) return "";
        if (!DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) || d.Year < 2015 || d.Year > 2060) throw new JourneyRefused("bad", "Pick a day.");
        return v;
    }
    // missing: what to say when it's empty, or "" when that's fine
    static string Words(Dictionary<string, object> q, string k, int most, string missing)
    {
        string v = Json.Str(q, k).Replace("\r\n", "\n").Trim();
        if (v == "" && missing != "") throw new JourneyRefused("bad", missing);
        if (v.Length > most) throw new JourneyRefused("bad", "That's too long. Keep it under " + most.ToString("N0", CultureInfo.InvariantCulture) + " letters.");
        if (v.Any(c => char.IsControl(c) && c != '\n' && c != '\t')) throw Bad();
        return v;
    }
}
