// SERVICENOW. ORBIT has no connection to it. What's here:
//   - the case ORBIT asks for. Next to SAMSync it goes on the Admin console's "Outbound to ServiceNow (not sent)" list (NotSentList.cs in Orbit.Web)
//   - the practice ServiceNow, for demos: made-up accounts and cases from demo/fake-servicenow/cases.json, kept in memory. No address, no sign-in, nothing sent
// A case raised in the practice one moves along by itself: New, then Work in Progress after an hour, then Closed after two days. When it was raised is part of its ID,
// so ORBIT can be restarted and still follow it. Leave cases.json out (build.ps1 -NoDemo) and there's no practice ServiceNow at all
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// What to put in a new case. Message is what the customer reads, Notes is only for Softcat
// Team: the home team of whoever raised it (tech or cjt), FoundAt: when ORBIT first saw the problem, First: who knew first (us or customer). They're for Team Day and aren't ServiceNow's fields
// Automatic: ORBIT raised it by itself (RaiseNew in OrbitStore.cs). Isn't ServiceNow's either
public class NewCase { public string Account, Issue, Title, Priority, Category, Group, AssignedTo, Contact, Message, Notes, Team, FoundAt, First; public bool Automatic; }
// A practice case as it is now. Ended: when it was resolved or closed
public class SnCase { public string Id, Number, State, AssignedTo, Updated; public bool Open; public DateTime? Ended; }
// Message is safe to show to people: it never names a customer
public class ServiceNowException : Exception { public ServiceNowException(string message) : base(message) { } }

public class MadeUpServiceNow
{
    const string Mark = "ORBIT|";
    static readonly TimeSpan Started = TimeSpan.FromHours(1), Done = TimeSpan.FromDays(2);

    readonly object gate = new object();
    readonly Dictionary<string, string> accounts = new Dictionary<string, string>();   // name, then its 32-letter ID
    readonly List<Dictionary<string, string>> cases = new List<Dictionary<string, string>>();
    // For tests and Orbit.DevServer: what time it is here, whether it's broken, whether it makes a case but its answer gets lost, and how many it has been asked to make
    public Func<DateTime> Clock = () => DateTime.UtcNow;
    public bool Broken, LoseAnswer; public int Made;

    // The practice one, or null when its file isn't there (build.ps1 -NoDemo)
    public static MadeUpServiceNow Practice(string engineFolder)
    {
        string file = Path.Combine(engineFolder, "fake-servicenow", "cases.json");
        return File.Exists(file) ? new MadeUpServiceNow(file) : null;
    }

    public MadeUpServiceNow(string file)
    {
        foreach (var a in Json.List((Dictionary<string, object>)Json.Read(File.ReadAllText(file, Encoding.UTF8)), "accounts"))
        {
            string id = Id(Json.Str(a, "number")); accounts[Json.Str(a, "name")] = id;
            foreach (var c in Json.List(a, "cases")) cases.Add(new Dictionary<string, string> { { "sys_id", Id(Json.Str(c, "number")) }, { "number", Json.Str(c, "number") }, { "account", id }, { "state", Json.Str(c, "state") }, { "assigned_to", Json.Str(c, "assigned") },
                { "correlation_id", Json.Str(c, "issue") == "" ? "" : "ORBIT|" + Json.Str(c, "issue") }, { "active", "true" } });
        }
    }

    // A made-up customer's account, or "" for anybody else. Only here: with the real one a customer is never matched by name
    public string AccountFor(string name) { string id; return accounts.TryGetValue(name, out id) ? id : ""; }
    // Softcat's own account, for cases about our own servers
    public string OurAccount { get { return AccountFor("Softcat (internal)"); } }

    // KEEP IN STEP: the same IDs as demo/ServiceNow.psm1
#pragma warning disable CA5351 // only makes a made-up ID. It protects nothing
    static string Id(string s) { return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant(); }
#pragma warning restore CA5351

    void Answering() { if (Broken) throw new ServiceNowException("ServiceNow didn't answer. Try again: ORBIT looks for the case before making another."); }

    // The open case ORBIT already has for this problem, or null. Asked before every new one, in case the last try got through but its answer didn't
    public SnCase Find(string account, string issue)
    {
        Answering();
        lock (gate) return cases.Where(c => Has(c, "account", account) && Has(c, "correlation_id", Mark + issue)).Select(c => Read(Now(c))).FirstOrDefault(c => c.Open);
    }
    static bool Has(Dictionary<string, string> c, string field, string value) { string v; return c.TryGetValue(field, out v) && v == value; }

    public SnCase Raise(NewCase c)
    {
        Answering();
        lock (gate)
        {
            if (!accounts.ContainsValue(c.Account)) throw new ServiceNowException("ServiceNow doesn't have that account.");
            Made++;
            string id = ((uint)new DateTimeOffset(Clock()).ToUnixTimeSeconds()).ToString("x8", CultureInfo.InvariantCulture) + Id(c.Account + "|" + c.Issue + "|" + Made + "|" + Clock().Ticks).Substring(0, 24);   // with the time, so a number is never used twice, even after a restart
            var row = new Dictionary<string, string> { { "sys_id", id }, { "account", c.Account }, { "correlation_id", Mark + c.Issue }, { "assigned_to", c.AssignedTo } };
            cases.Add(row);
            if (LoseAnswer) throw new ServiceNowException("ServiceNow didn't answer. Try again: ORBIT looks for the case before making another.");
            return Read(Now(row));
        }
    }

    // How these cases are now. One that isn't in the answer isn't here
    public List<SnCase> Read(IEnumerable<string> ids)
    {
        Answering(); var want = ids.Distinct().ToList();
        lock (gate)
        {
            // Cases raised before ORBIT was restarted: only their ID is left, which is enough to say how they're doing
            var lost = want.Where(id => Regex.IsMatch(id, @"\A[0-9a-f]{32}\z") && cases.All(c => c["sys_id"] != id) && Likely(id)).Select(id => new Dictionary<string, string> { { "sys_id", id } });
            return cases.Where(c => want.Contains(c["sys_id"])).Concat(lost).Select(c => Read(Now(c))).ToList();
        }
    }

    static SnCase Read(Dictionary<string, string> c)
    {
        Func<string, string> f = k => { string v; return c.TryGetValue(k, out v) ? v : ""; };
        bool over = f("active") == "false" || Regex.IsMatch(f("state"), "^(Resolved|Closed|Cancell?ed)", RegexOptions.IgnoreCase);
        DateTime ended; bool known = DateTime.TryParseExact(f("resolved_at"), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out ended);
        return new SnCase { Id = f("sys_id"), Number = f("number"), State = f("state"), AssignedTo = f("assigned_to"), Updated = f("sys_updated_on"), Open = !over, Ended = over && known ? ended : null };
    }

    // How a case is at this moment. The ones in the file stay as they are
    Dictionary<string, string> Now(Dictionary<string, string> c)
    {
        if (c.ContainsKey("number")) return c;
        string id = c["sys_id"]; DateTime made = DateTimeOffset.FromUnixTimeSeconds(uint.Parse(id.Substring(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).UtcDateTime; var age = Clock() - made;
        bool over = age >= Done; string ended = over ? When(made + Done) : "";
        return new Dictionary<string, string>(c) { { "number", "CS" + (2000000 + int.Parse(id.Substring(8, 5), NumberStyles.HexNumber, CultureInfo.InvariantCulture) % 900000) }, { "state", over ? "Closed" : age >= Started ? "Work in Progress" : "New" },
            { "active", over ? "false" : "true" }, { "sys_updated_on", over ? ended : When(age >= Started ? made + Started : made) }, { "resolved_at", ended }, { "closed_at", ended } };
    }
    static string When(DateTime t) { return t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }

    // Was this ID made here, by its time? Anything before 2026 or in the future wasn't
    bool Likely(string id) { long t = uint.Parse(id.Substring(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture); return t > 1767225600 && t <= new DateTimeOffset(Clock()).ToUnixTimeSeconds(); }
}
