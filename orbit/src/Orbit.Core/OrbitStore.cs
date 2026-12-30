// ORBIT's accounts and saving service (12 Dec 2026)
// One request in (JSON text), one answer out (JSON text). Orbit.exe runs it inside itself, so nothing listens on the network.
// In Azure, Orbit.Web runs it and the same requests go over HTTPS, saved in the PostgreSQL database shared with SAMSync (SavedWork.cs).
//
// The rules that matter are checked HERE, never only in the page: a hidden button is not protection.
//  - Passwords are never stored. Only a salted PBKDF2-SHA256 hash is kept, so nobody (admins included) can read one back.
//  - 5 wrong tries locks that username for 5 minutes.
//  - New and reset accounts get a one-time password that must be changed at first sign-in, and runs out after 7 days.
//  - ORBIT connects to nothing of its own: external connections and their keys are set up in the admin console (Connections).
//    It scores the Snow Atlas readings the connector platform stores (TakeStored).
//  - In Azure, SAMSync or Microsoft signs people in instead. ORBIT has no passwords there.
//  - With SAMSync, people are managed in the admin console both apps share: its role and team decide what somebody can do here (Follow), read again on every request.
//    With Microsoft, an ORBIT admin still has to add each person first.
//  - Every request re-reads the person's account, so turning somebody off or changing their access works straight away.
//
//  What's in the saved file (orbit-store.json):
//    version, rev    the file's layout, and a number that goes up with every change to the shared work, so pages know when to fetch it
//    people          everyone who can sign in, with their scrambled password
//    data            the shared work, one list for each name in Stores below, plus health. Everyone signed in gets all of it, so nothing secret goes here
//    packs           each customer's review packs, the latest few, in full. data.packs has the short version for the pages (ReviewPack.Short)
//    history         each customer's daily score, for the trend
//    raisedPast      the dates of cases ORBIT raised that a newer one for the same problem has replaced, for Team Day (TeamDay)
//    problems        when ORBIT found each customer's problems and when they went, for Team Day (Found) and automatic raising (RaiseNew)
//    log             who changed what, the latest 2,000 lines. In the shared database the log is shared.audit_log instead
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Who Microsoft or SAMSync says is asking. Id never changes for a person, even if their email does
// Role and Team: what the admin console says, with SAMSync only
public class Visitor { public string Id, Email, Name, Role, Team; }

public class OrbitStore
{
    // Throw this to say no. The page shows msg to the person, and uses code to decide what to do (signin signs them out)
    class Refused : Exception { public readonly string Code; public Refused(string code, string msg) : base(msg) { Code = code; } }
    // Somebody signed in. Kept in memory only, so restarting ORBIT signs everybody out
    class Session { public string PersonId; public DateTime Until; }
    class Miss { public int Count; public DateTime Until; }

    // KEEP IN STEP: each team's k in web/northstar/teams. A new team has to be added here too, or nobody can be given access to it
    static readonly string[] Teams = { "tech", "intel", "deliv", "dex", "cjt", "finops" };
    // Their names, for the log. KEEP IN STEP: n: in each team.js
    static readonly Dictionary<string, string> TeamSays = new Dictionary<string, string> { { "tech", "SAM Technical" }, { "intel", "SAM Intelligence" }, { "deliv", "Delivery" }, { "dex", "Aternity DEX" }, { "cjt", "Customer Journey" }, { "finops", "FinOps" } };
    // What each team can be called in the admin console, where it's a typing box. Capitals, spaces and the word "team" don't matter. Anything else means no team, so a slip
    // of the keyboard can't give somebody SAM Technical's rights
    static readonly Dictionary<string, string> TeamNames = new Dictionary<string, string> { { "samtechnical", "tech" }, { "technical", "tech" }, { "samintelligence", "intel" }, { "intelligence", "intel" }, { "samdelivery", "deliv" }, { "delivery", "deliv" },
        { "aternitydex", "dex" }, { "aternity", "dex" }, { "dex", "dex" }, { "customerjourney", "cjt" }, { "cjt", "cjt" }, { "cjtoperations", "cjt" }, { "finops", "finops" } };
    // Each store in the log: what the action is called, and the words for it
    static readonly Dictionary<string, string[]> Said = new Dictionary<string, string[]> { { "cust", new[] { "Customer", "details" } }, { "plats", new[] { "Platforms", "platforms" } }, { "am", new[] { "AccountManager", "account manager" } }, { "svc", new[] { "Services", "services and contacts" } },
        { "align", new[] { "Consultant", "aligned consultant" } }, { "rules", new[] { "HealthTarget", "health target" } }, { "logos", new[] { "Logo", "logo" } }, { "raised", new[] { "Case", "cases" } }, { "looks", new[] { "TeamColours", "colours" } }, { "service", new[] { "ServiceScore", "managed service work" } }, { "takes", new[] { "Case", "case" } }, { "monday", new[] { "Monday", "Monday meeting" } } };
    // What can be saved, each filed by customer name, except looks. WHO MAY SAVE EACH ONE is decided in SaveEntry below.
    //   cust   customers added in ORBIT (admins)           plats  a sample customer's platforms (admins)     am     account manager (anyone)
    //   svc    their Softcat services and contacts (anyone) align  their aligned consultant (SAM Technical)   rules  their own health target (SAM Technical)
    //   logos  their logo (anyone)                          raised cases raised in ServiceNow, one per problem (SAM Technical, and only through case.raise: see RaiseCase)
    //   looks  a team's colours and how its light moves, filed by the team's k (admins)
    //   service what SAM Intelligence has ticked off for a managed customer, who has what was found, and the month's workshop (SAM Intelligence)
    //   takes  who has said they'll take a ticket nobody has, filed by its case number: { who, at }. Only until ServiceNow gives it a name (SAM Technical, for themselves only)
    //   monday what was agreed in SAM Technical's Monday meeting, and who's asking for help, filed by letters the page makes up: { t what, c customer, on what it's about, who, help, done, by, id, at, doneBy, doneAt } (SAM Technical and Customer Journey)
    // TO ADD ONE: put its name here, its rules in SaveEntry, a fill(...) in hydrate in shared/saving.js, and a test in StoreTests.cs
    static readonly string[] Stores = { "cust", "plats", "am", "svc", "align", "rules", "logos", "raised", "looks", "service", "takes", "monday" };
    // Next to SAMSync these are only in its shared tables (issue #24, owner decision): ORBIT never reads or writes its own copy. Saves go to SAMSync, the pages get them
    // from SAMSync's feed, and db/058 takes what's left in the saved work out once db/056 has copied it. On a PC, with no shared tables, the file keeps them
    static readonly string[] SamSyncOwns = { "cust", "plats", "am", "svc", "align", "raised" };
    bool NextToSamSync { get { return work.KeepsLog; } }
    // The saved work as the pages get it: next to SAMSync, without what only SAMSync keeps
    Dictionary<string, object> PageData()
    {
        return NextToSamSync ? Data.Where(x => !SamSyncOwns.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value) : Data;
    }
    // Rounds: how slow checking a password is, on purpose, so stolen hashes take too long to guess. It can go up: it's saved with each password, so old ones still work.
    // MaxValue: the biggest single save, 600 KB, which leaves room for a logo
    const int Rounds = 600000, MaxTries = 5, MinPassword = 10, MaxValue = 600 * 1024, MaxLog = 2000;
    static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5), SessionFor = TimeSpan.FromHours(12), TempFor = TimeSpan.FromDays(7);

    readonly ISavedWork work;
    // Only one request changes the saved data at a time. Anything touching db or sessions has to be inside lock (gate).
    readonly object gate = new object();
    readonly Dictionary<string, Session> sessions = new Dictionary<string, Session>();
    readonly Dictionary<string, Miss> strangers = new Dictionary<string, Miss>();   // wrong tries on usernames that don't exist
    // The whole saved file, in memory. Always change it and then Commit: nothing is really saved until that works
    Dictionary<string, object> db;
    string broken;   // set when the saved file can't be read: ORBIT then refuses to start afresh over the top of it

    readonly string outside;      // who signs people in, in Azure: "microsoft" or "samsync". Null on a PC, where ORBIT does it itself
    bool Outside { get { return outside != null; } }
    bool Console { get { return outside == "samsync"; } }   // people are managed in the admin console, not here
    public string AdminSite = "";   // where that is, for admins' menu
    public MadeUpServiceNow Cases;   // the practice ServiceNow, for demos (MadeUpServiceNow.cs). Null next to SAMSync
    // Next to SAMSync: puts a case for this customer on the Admin console's "not sent" list. With neither this nor Cases, the pages hide the buttons
    public Action<string, NewCase> NotSent;
    // Next to SAMSync: the customers ORBIT may raise cases for by itself, asked for each time (AutoRaiseRules.cs). None, which is how it starts, means it's off: see RaiseNew
    public Func<List<AutoRules>> Automatic;
    public string SamSyncSite = "";   // where SAMSync is, for the switcher on the logo (everybody next to SAMSync)
    public ISamSyncFeed SamSync;   // SAMSync's customers (SamSyncFeed.cs). Null on a PC
    public IJourney Calls;   // Customer Journey's calls, renewals and promises, kept in the tables shared with Sync (Journey.cs). Null on a PC, so the pages hide the buttons
    // Adds SAMSync's customers to an answer, unless the page already has this read (srev is the v it last got)
    void SamSyncTo(Dictionary<string, object> q, Dictionary<string, object> a)
    {
        var s = SamSync == null ? null : SamSync.Latest; object v;
        if (s != null && s.TryGetValue("v", out v) && !(v is int && (int)v == Num(q, "srev"))) a["samsync"] = s;
    }
    readonly List<Done> done = new List<Done>();   // log lines waiting for the next Commit, when the log is kept outside the saved file
    readonly string firstAdmin;   // the email allowed to set a new ORBIT up in Azure. Otherwise it would be whoever found the address first
    // folder: where the saved file goes
    public OrbitStore(string folder, string outside = null, string firstAdmin = null)
        : this(new FileWork(folder), outside, firstAdmin) { }

    public OrbitStore(ISavedWork work, string outside = null, string firstAdmin = null)
    {
        this.outside = outside; this.work = work; this.firstAdmin = (firstAdmin ?? "").Trim().ToLowerInvariant();
        Load();
    }

    // The one way in. Every answer has ok, and when that's false, a code and a message for the person
    // visitor: who Microsoft or SAMSync says is asking, in Azure only. CAREFUL: Orbit.Web has to have checked it, never from anything the page sent
    public string Handle(string request, Visitor visitor = null)
    {
        var answer = new Dictionary<string, object>();
        try
        {
            var q = Json.Read(request) as Dictionary<string, object>;
            if (q == null) throw new Refused("bad", "That request wasn't understood.");
            string op = Str(q, "op");
            if (op == "case.raise") RaiseCase(q, answer, visitor);   // waits for ServiceNow, so it mustn't hold everybody else up
            else if (op.StartsWith("cj.", StringComparison.Ordinal)) JourneyAsk(op.Substring(3), q, answer, visitor);   // so does the shared database
            else lock (gate) { Run(op, q, answer, visitor); }
            answer["ok"] = true;
        }
        catch (Refused r) { answer.Clear(); answer["ok"] = false; answer["code"] = r.Code; answer["error"] = r.Message; }
        // The details are left out on purpose: an error's text could hold a customer's name or a key
        catch (Exception) { answer.Clear(); answer["ok"] = false; answer["code"] = "fault"; answer["error"] = "Something went wrong, so nothing was saved."; }
        return Json.Write(answer);
    }

    // Every request a page can make, by op. The order is the protection: what's above Who() needs no sign-in, what's below the admin line is for admins only.
    // TO ADD A REQUEST: put its line in the right part, and never above the check it needs
    void Run(string op, Dictionary<string, object> q, Dictionary<string, object> a, Visitor visitor)
    {
        if (broken != null) Load();   // it may be back
        if (broken != null) throw new Refused("broken", broken);
        if (op == "status") { a["setup"] = !Outside && People.Count == 0; a["outside"] = outside ?? ""; return; }
        if (Outside && op == "enter") { Enter(visitor, a); return; }
        if (Outside && (op == "setup" || op == "login" || op == "password" || op == "reset")) throw new Refused("denied", "ORBIT uses your " + Whose + " sign-in here, so it has no passwords of its own.");
        if (op == "setup") { Setup(q, a); return; }
        if (op == "login") { Login(q, a); return; }

        string token = Str(q, "token");
        var me = Who(token, visitor);
        if (op == "logout") { sessions.Remove(token); return; }
        if (op == "password") { ChangePassword(me, token, q, a); return; }
        if (Bool(me, "mustChange")) throw new Refused("change", "Choose your own password first.");
        // The page says which version it has. It only gets the data when there's something newer
        if (op == "sync")
        {
            a["me"] = Me(me); a["rev"] = Rev;
            if (Num(q, "rev") != Rev) a["data"] = PageData();
            SamSyncTo(q, a);
            return;
        }
        if (op == "save") { SaveEntry(me, q, a); return; }
        if (op == "pack.save") { SavePack(me, q, a); return; }
        if (op == "pack.open") { OpenPack(q, a); return; }
        // One customer's score for each day ORBIT has one, oldest first, for Over time on their page. Not sent with everything else, because it's long and rarely looked at.
        // Anyone signed in may look, as they can see today's score anyway
        if (op == "history") { a["days"] = Json.List(Bag(db, "history"), Str(q, "key")); return; }
        if (op == "teamday") { TeamDay(a); return; }
        // What's New on the Briefing: the newest update this person has seen (an id from whats-new.js), so newer ones show as New on any computer.
        // Only about themselves, so look-only accounts can do it too. Ids are a date then a short name: 2026-12-15-switcher
        if (op == "news.seen")
        {
            string seen = Str(q, "seen");
            if (!Regex.IsMatch(seen, @"\A\d{4}-\d{2}-\d{2}(-[a-z0-9]+){0,6}\z") || seen.Length > 60) throw new Refused("bad", "That request wasn't understood.");
            if (string.CompareOrdinal(seen, Str(me, "newsSeen")) > 0)   // never goes backwards, so an old tab can't undo it
            {
                me["newsSeen"] = seen;
                // Next to SAMSync it's kept with their SAMSync preferences, as people aren't kept here
                if (newsSeen != null && FromSamSync(Str(me, "msId"))) { newsSeen[Str(me, "msId")] = seen; done.Add(new Done { Who = Str(me, "msId"), NewsSeen = seen }); }
                Commit(false);
            }
            a["me"] = Me(me); return;
        }

        if (!Bool(me, "admin")) throw new Refused("denied", "Only an ORBIT admin can do that.");
        if (Console && (op == "people" || op == "person" || op == "active")) throw new Refused("denied", "People are managed in the admin console, for Sync and ORBIT together.");
        if (op == "people") { a["people"] = People.Select(Public).ToList(); return; }
        if (op == "person") { SavePerson(me, q, a); return; }
        if (op == "reset") { Reset(me, q, a); return; }
        if (op == "active") { SetActive(me, q, a); return; }
        throw new Refused("bad", "That request wasn't understood.");
    }

    // ------------------------------------------------------------ signing in
    // The first person to open a new ORBIT becomes its admin. Refused as soon as anybody exists
    void Setup(Dictionary<string, object> q, Dictionary<string, object> a)
    {
        if (People.Count > 0) throw new Refused("denied", "ORBIT is already set up. Sign in instead.");
        var p = new Dictionary<string, object>();
        p["id"] = Guid.NewGuid().ToString("N");
        Describe(p, q, null);
        p["home"] = "tech"; p["areas"] = Teams.ToList(); p["admin"] = true; p["active"] = true; p["mustChange"] = false; p["created"] = Now();
        SetPassword(p, Str(q, "pass"), null);
        p["lastIn"] = Now();
        People.Add(p);
        Log(p, "OrbitSetUp", "Set up ORBIT and became its first admin");
        Commit(false);
        Open(p, a);
    }

    string Whose { get { return outside == "samsync" ? "Sync" : "Microsoft"; } }

    // Microsoft or SAMSync has already checked who this is. With SAMSync, anybody active in the admin console may come in.
    // With Microsoft, ORBIT decides: an admin adds their email, and the first time they arrive
    // their account is tied to their ID there, so somebody given the same email later can't use it. Moving from SAMSync's sign-in to Microsoft's ties it again, once
    void Enter(Visitor v, Dictionary<string, object> a)
    {
        if (v == null || string.IsNullOrEmpty(v.Id)) throw new Refused("signin", "Sign in first.");
        string email = (v.Email ?? "").Trim().ToLowerInvariant();
        var p = People.FirstOrDefault(x => Str(x, "msId") == v.Id) ?? People.FirstOrDefault(x => email != "" && Str(x, "user") == email && (Str(x, "msId") == "" || FromSamSync(Str(x, "msId")) != FromSamSync(v.Id)));
        if (Console)
        {
            if (p == null)
            {
                p = new Dictionary<string, object> { { "id", Guid.NewGuid().ToString("N") }, { "mustChange", false }, { "created", Now() } };
                p["msId"] = v.Id; Follow(p, v); People.Add(p);
                if (legacy == null) Log(p, "OrbitFirstOpened", "Opened ORBIT for the first time");   // with ORBIT's own tables people aren't kept, so it would say so after every restart
            }
            p["msId"] = v.Id; Follow(p, v);
            object seen; if (newsSeen != null && newsSeen.TryGetValue(v.Id, out seen) && string.CompareOrdinal(seen as string, Str(p, "newsSeen")) > 0) p["newsSeen"] = seen;
            foreach (var x in People) if (x != p && Str(x, "user") == email) x["user"] = "";   // the email has moved to somebody new
        }
        if (p == null && People.Count == 0 && firstAdmin != "" && email == firstAdmin)
        {
            p = new Dictionary<string, object> { { "id", Guid.NewGuid().ToString("N") } };
            Describe(p, new Dictionary<string, object> { { "name", (v.Name ?? "").Trim().Length < 2 ? email.Split('@')[0] : v.Name }, { "user", email } }, null);
            p["home"] = "tech"; p["areas"] = Teams.ToList(); p["admin"] = true; p["active"] = true; p["mustChange"] = false; p["created"] = Now();
            People.Add(p);
            Log(p, "OrbitSetUp", "Set up ORBIT and became its first admin");
        }
        if (p == null) throw new Refused("nobody", "You're signed in to " + Whose + (email == "" ? "" : " as " + email) + ", but you haven't been added to ORBIT. Ask an ORBIT admin to add you.");
        if (!Bool(p, "active")) throw new Refused("off", "This account has been turned off. Ask your ORBIT admin.");
        p["msId"] = v.Id; p["lastIn"] = Now();
        Commit(false);
        Open(p, a);
    }

    // WHAT A ROLE AND TEAM IN THE ADMIN CONSOLE MEAN HERE. Change these only if both developers agree, and add a test
    //   Admin      ORBIT admin            ReadOnly, or a role ORBIT doesn't know   can look at everything and change nothing
    //   the rest   everyday work          team   their home team. Everybody can look at every team's pages
    //   Support    everyday work, but never the aligned consultant, as in Sync's ConsultancyWrite (owner decision, 25 Dec)
    static void Follow(Dictionary<string, object> p, Visitor v)
    {
        string role = v.Role ?? "", name = Regex.Replace((v.Name ?? "").Trim(), @"\s+", " "), email = (v.Email ?? "").Trim().ToLowerInvariant();
        p["name"] = name == "" ? email : name.Length > 60 ? name.Substring(0, 60) : name; p["user"] = email;
        p["home"] = TeamOf(v.Team); p["areas"] = Teams.ToList(); p["active"] = true;
        p["admin"] = role == "Admin"; p["view"] = !new[] { "Admin", "Lead", "Consultant", "Support", "CJT" }.Contains(role);
        p["support"] = role == "Support";
    }

    /// <summary>The team k a typed team name means, or "" for no team.</summary>
    public static string TeamOf(string typed)
    {
        string team = Regex.Replace((typed ?? "").ToLowerInvariant(), "[^a-z]", ""), home;
        if (team.EndsWith("team")) team = team.Substring(0, team.Length - 4);
        return TeamNames.TryGetValue(team, out home) ? home : "";
    }

    static bool FromSamSync(string id) { return id.StartsWith("samsync:", StringComparison.Ordinal); }

    void Login(Dictionary<string, object> q, Dictionary<string, object> a)
    {
        string user = Str(q, "user").Trim().ToLowerInvariant(), pass = Str(q, "pass");
        const string wrong = "That username or password isn't right.";
        var p = People.FirstOrDefault(x => Str(x, "user") == user);
        if (p == null)
        {
            // Take as long and answer the same as for a real account, so nobody can fish for usernames
            Miss m;
            if (!strangers.TryGetValue(user, out m)) { if (strangers.Count > 500) strangers.Clear(); strangers[user] = m = new Miss(); }
            if (m.Until > DateTime.UtcNow) throw Locked(m.Until);
            Hash(pass, new byte[16], Rounds);
            if (++m.Count >= MaxTries) { m.Count = 0; m.Until = DateTime.UtcNow + LockFor; throw Locked(m.Until); }
            throw new Refused("wrong", wrong);
        }
        DateTime until = Date(p, "lockedUntil");
        if (until > DateTime.UtcNow) throw Locked(until);
        if (!Matches(p, pass))
        {
            int n = Num(p, "misses") + 1;
            p["misses"] = n >= MaxTries ? 0 : n;
            if (n >= MaxTries) { p["lockedUntil"] = (DateTime.UtcNow + LockFor).ToString("o"); Log(p, "LoginLocked", "Locked for 5 minutes after 5 wrong passwords"); }
            Commit(false);
            if (n >= MaxTries) throw Locked(DateTime.UtcNow + LockFor);
            throw new Refused("wrong", wrong);
        }
        // Only said once the password is right, so it gives nothing away
        if (!Bool(p, "active")) throw new Refused("off", "This account has been turned off. Ask your ORBIT admin.");
        if (Bool(p, "mustChange") && Date(p, "tempUntil") < DateTime.UtcNow) throw new Refused("expired", "This one-time password has run out. Ask your ORBIT admin for a new one.");
        p["misses"] = 0; p.Remove("lockedUntil"); p["lastIn"] = Now();
        Commit(false);
        Open(p, a);
    }

    static Refused Locked(DateTime until)
    {
        int min = Math.Max(1, (int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes));
        return new Refused("locked", "Too many wrong tries. Try again in " + min + (min == 1 ? " minute." : " minutes."));
    }

    // Signs somebody in and gives them their token. Someone with a one-time password gets no data until they've chosen their own
    void Open(Dictionary<string, object> p, Dictionary<string, object> a)
    {
        foreach (var k in sessions.Where(s => s.Value.Until < DateTime.UtcNow).Select(s => s.Key).ToList()) sessions.Remove(k);
        string token = Hex(Random(32));
        sessions[token] = new Session { PersonId = Str(p, "id"), Until = DateTime.UtcNow + SessionFor };
        a["token"] = token; a["me"] = Me(p); a["mustChange"] = Bool(p, "mustChange");
        if (!Bool(p, "mustChange")) { a["rev"] = Rev; a["data"] = PageData(); SamSyncTo(new Dictionary<string, object>(), a); }
    }

    // Who is this? Asked on every request, so being turned off works at once
    Dictionary<string, object> Who(string token, Visitor visitor)
    {
        Session s;
        if (token == "" || !sessions.TryGetValue(token, out s)) throw new Refused("signin", "You've been signed out. Sign in again.");
        var p = People.FirstOrDefault(x => Str(x, "id") == s.PersonId);
        if (s.Until < DateTime.UtcNow || p == null || !Bool(p, "active")) { sessions.Remove(token); throw new Refused("signin", "You've been signed out. Sign in again."); }
        // In Azure the token alone isn't enough: it has to come from the same person it was given to
        if (Outside && (visitor == null || string.IsNullOrEmpty(visitor.Id) || visitor.Id != Str(p, "msId"))) throw new Refused("signin", "You've been signed out. Sign in again.");
        if (Console) Follow(p, visitor);   // a new role or team in the admin console works straight away
        return p;
    }

    void ChangePassword(Dictionary<string, object> me, string token, Dictionary<string, object> q, Dictionary<string, object> a)
    {
        // Somebody already signed in has to prove it's them; guessing here counts towards the same lockout
        if (!Bool(me, "mustChange"))
        {
            if (Date(me, "lockedUntil") > DateTime.UtcNow) throw Locked(Date(me, "lockedUntil"));
            if (!Matches(me, Str(q, "old")))
            {
                int n = Num(me, "misses") + 1;
                me["misses"] = n >= MaxTries ? 0 : n;
                if (n >= MaxTries) { me["lockedUntil"] = (DateTime.UtcNow + LockFor).ToString("o"); Log(me, "LoginLocked", "Locked for 5 minutes after 5 wrong passwords"); SignOut(Str(me, "id"), null); }
                Commit(false);
                throw new Refused("wrong", "Your current password isn't right.");
            }
        }
        SetPassword(me, Str(q, "pass"), me);
        me["mustChange"] = false; me["misses"] = 0; me.Remove("tempUntil");
        Log(me, "PasswordChanged", "Changed their password");
        Commit(false);
        SignOut(Str(me, "id"), token);   // any other window signed in as them
        a["me"] = Me(me); a["rev"] = Rev; a["data"] = PageData(); SamSyncTo(new Dictionary<string, object>(), a);
    }

    // ------------------------------------------------------------ people (admins only)
    void SavePerson(Dictionary<string, object> me, Dictionary<string, object> q, Dictionary<string, object> a)
    {
        string id = Str(q, "id");
        bool isNew = id == "";
        var old = isNew ? null : Find(id);
        var p = old == null ? new Dictionary<string, object>() : new Dictionary<string, object>(old);   // work on a copy: a refusal changes nothing
        Describe(p, q, old);
        string home = Str(q, "home");
        if (!Teams.Contains(home)) throw new Refused("bad", "Choose their home team.");
        var areas = List(q, "areas").Where(t => Teams.Contains(t)).ToList();
        if (!areas.Contains(home)) areas.Add(home);   // everybody sees their own team
        bool admin = Bool(q, "admin");
        if (!isNew && Str(me, "id") == id && !admin) throw new Refused("self", "You can't take away your own admin access. Ask another admin to do it.");
        p["home"] = home; p["areas"] = Teams.Where(areas.Contains).ToList(); p["admin"] = admin;
        if (isNew)
        {
            p["id"] = Guid.NewGuid().ToString("N"); p["active"] = true; p["created"] = Now();
            if (Outside) p["mustChange"] = false; else a["temp"] = Temporary(p);
            People.Add(p);
            Log(me, "PersonAdded", "Added " + Str(p, "name") + (admin ? " as an admin" : ""));
        }
        else
        {
            if (Str(p, "user") != Str(old, "user")) p.Remove("msId");   // a different email is a different person there: tie it again when they next arrive
            string what = admin != Bool(old, "admin") ? (admin ? "Made {0} an admin" : "Took admin access away from {0}") : "Changed {0}'s details or access";
            PeopleRaw[PeopleRaw.IndexOf(old)] = p;
            Log(me, "PersonChanged", string.Format(what, Str(p, "name")));
        }
        Commit(false);
        a["person"] = Public(p);
    }

    // Checks and sets the name and username. old is the person before the change, so they don't clash with themselves
    void Describe(Dictionary<string, object> p, Dictionary<string, object> q, Dictionary<string, object> old)
    {
        string name = Regex.Replace(Str(q, "name").Trim(), @"\s+", " "), user = Str(q, "user").Trim().ToLowerInvariant();
        if (name.Length < 2 || name.Length > 60) throw new Refused("name", "Type their name.");
        if (Outside) { if (user.Length > 120 || !Regex.IsMatch(user, @"\A[a-z0-9._%+'-]+@[a-z0-9-]+(\.[a-z0-9-]+)+\z")) throw new Refused("user", "Type their work email address."); }
        else if (!Regex.IsMatch(user, @"\A[a-z0-9][a-z0-9._-]{1,39}\z")) throw new Refused("user", "A username is 2 to 40 letters, numbers, dots or dashes, with no spaces.");
        if (People.Any(x => x != old && Str(x, "user") == user)) throw new Refused("user", Outside ? "Somebody already has that email address." : "Somebody already has that username.");
        p["name"] = name; p["user"] = user;
    }

    // A new one-time password. The admin is shown it once, and the person is signed out everywhere
    void Reset(Dictionary<string, object> me, Dictionary<string, object> q, Dictionary<string, object> a)
    {
        var p = Find(Str(q, "id"));
        if (p == me) throw new Refused("self", "Change your own password from your name at the bottom of the menu.");
        a["temp"] = Temporary(p);
        Log(me, "PasswordReset", "Reset " + Str(p, "name") + "'s password");
        Commit(false);
        SignOut(Str(p, "id"), null);
    }

    // Turned off means they can't sign in and everything they did is kept. People are never deleted, so the log still makes sense
    void SetActive(Dictionary<string, object> me, Dictionary<string, object> q, Dictionary<string, object> a)
    {
        var p = Find(Str(q, "id"));
        bool on = Bool(q, "on");
        if (p == me) throw new Refused("self", "You can't turn off your own account.");
        p["active"] = on;
        Log(me, on ? "PersonTurnedOn" : "PersonTurnedOff", (on ? "Turned on " : "Turned off ") + Str(p, "name") + "'s account");
        Commit(false);
        if (!on) SignOut(Str(p, "id"), null);
        a["person"] = Public(p);
    }

    // Makes the one-time password: 14 letters and numbers. Any lockout is cleared with it
    string Temporary(Dictionary<string, object> p)
    {
        const string letters = "abcdefghjkmnpqrstuvwxyz23456789";   // no i, l, o, 0 or 1: easy to read out
        var sb = new StringBuilder();
        while (sb.Length < 14)
        {
            if (sb.Length == 4 || sb.Length == 9) { sb.Append('-'); continue; }
            byte b = Random(1)[0];
            if (b < 248) sb.Append(letters[b % 31]);   // 248 = 8 x 31, so every letter is equally likely
        }
        string temp = sb.ToString();
        Keep(p, temp);
        p["mustChange"] = true; p["misses"] = 0; p.Remove("lockedUntil"); p["tempUntil"] = (DateTime.UtcNow + TempFor).ToString("o");
        return temp;
    }

    // ------------------------------------------------------------ saved work
    // Saves one thing about one customer, or one team's colours. No value means remove it
    void SaveEntry(Dictionary<string, object> me, Dictionary<string, object> q, Dictionary<string, object> a)
    {
        string store = Str(q, "store"), key = Str(q, "key");
        object value; q.TryGetValue("value", out value);
        if (!Stores.Contains(store) || key.Trim() == "" || key.Length > 200) throw new Refused("bad", "That request wasn't understood.");
        if (Bool(me, "view")) throw new Refused("denied", "Your account can look but not change anything.");
        // WHO MAY SAVE WHAT. Anyone signed in can save the ones not named here. Change these only with a developer's agreement, and add a test
        // CJT run the whole customer journey, so they may change every team's customer work; never customers, connections or colours (owner decision, 23 Dec; SAMSync's AuthorizationPolicies)
        bool admin = Bool(me, "admin"), tech = Str(me, "home") == "tech", intel = Str(me, "home") == "intel", cjt = Str(me, "home") == "cjt";
        if ((store == "cust" || store == "plats") && !admin) throw new Refused("denied", "Only an ORBIT admin can change customers and their connections.");
        if (store == "looks" && !admin) throw new Refused("denied", "Only an ORBIT admin can change the team colours.");
        if ((store == "align" || store == "rules") && !admin && !tech && !cjt) throw new Refused("denied", "Only SAM Technical can change that.");
        // The aligned consultant is written into Sync's consultancy project, so it also follows Sync's ConsultancyWrite: not Support (owner decision, 25 Dec)
        if (store == "align" && Bool(me, "support")) throw new Refused("denied", "Your role can't change the aligned consultant.");
        if (store == "service" && !admin && !intel && !cjt) throw new Refused("denied", "Only SAM Intelligence can change that.");
        // A page can never say a case exists: only ServiceNow's own answer is kept (RaiseCase)
        if (store == "raised") throw new Refused("denied", "Cases are raised in ServiceNow, so they can't be changed here.");
        if (store == "takes") { value = Take(me, key, value); q.Remove("was"); }
        if (store == "monday") { object had; q.TryGetValue("was", out had); value = Monday(me, key, value, had as Dictionary<string, object>); q.Remove("was"); }
        if (store == "looks" && !Teams.Contains(key)) throw new Refused("bad", "ORBIT doesn't have that team.");
        // Is what they sent the right kind of thing? Pages can be tampered with, so never trust that they checked
        if (value != null)
        {
            if (Json.Write(value).Length > MaxValue) throw new Refused("big", "That's too big to save.");
            if (store == "logos" && !(value is string && ((string)value == "" || Regex.IsMatch((string)value, @"\Adata:image/png;base64,[A-Za-z0-9+/=]+\z")))) throw new Refused("bad", "That logo isn't a picture ORBIT can use.");
            if ((store == "am" || store == "align") && !(value is string && ((string)value).Length <= 80)) throw new Refused("bad", "That name is too long.");
            if ((store == "cust" || store == "svc" || store == "rules") && !(value is Dictionary<string, object>)) throw new Refused("bad", "That request wasn't understood.");
            if (store == "plats" && !(value is IList)) throw new Refused("bad", "That request wasn't understood.");
            if (store == "looks" && !IsLook(value as Dictionary<string, object>)) throw new Refused("bad", "Those aren't colours ORBIT can use.");
            if (store == "rules" && !IsRule((Dictionary<string, object>)value)) throw new Refused("bad", "That isn't a target ORBIT can use.");
            if (store == "service" && !IsService(value as Dictionary<string, object>)) throw new Refused("bad", "That isn't something ORBIT can keep about their service.");
        }
        int before = Rev;
        var data = (Dictionary<string, object>)db["data"];
        // was: what the page thinks it's replacing. If somebody else has changed it since, stop rather than undo theirs
        // Next to SAMSync, the ones it keeps have no copy here to compare with: SAMSync's own value is what's changed
        bool theirs = NextToSamSync && SamSyncOwns.Contains(store);
        object was, now; Bag(data, store).TryGetValue(key, out now);
        if (!theirs && q.TryGetValue("was", out was) && !Same(was, now)) throw new Refused("again", "Somebody else changed that first. Have another look, then try again.");
        // Removing a customer takes everything ORBIT saved about them too. Never SAMSync's customer
        if (store == "cust" && value == null) { foreach (var s in Stores.Where(x => x != "looks" && !(NextToSamSync && SamSyncOwns.Contains(x)))) Bag(data, s).Remove(key); Bag(data, "packs").Remove(key); Bag(db, "packs").Remove(key); Bag(db, "raisedPast").Remove(key);
            var kept = Bag(db, "problems"); foreach (var k in kept.Where(x => x.Key == key || Json.Str(x.Value as Dictionary<string, object>, "name") == key).Select(x => x.Key).ToList()) kept.Remove(k);
            var jobs = Bag(data, "monday"); foreach (var k in jobs.Where(x => Json.Str(x.Value as Dictionary<string, object>, "c") == key).Select(x => x.Key).ToList()) jobs.Remove(k); }
        else if (theirs) { }
        else if (value == null) Bag(data, store).Remove(key);
        else Bag(data, store)[key] = value;
        // Their own target or window changed: their score changes with it, here and in SAMSync
        if (store == "rules") { var h = Json.Dict(Bag(data, "health"), key); if (h != null) { Bag(data, "health")[key] = h = TechHealth.Rescore(h, Json.Dict(Bag(data, "rules"), key)); Since(key, h); } }
        // Snow Atlas taken off a customer, or the customer removed: their health goes too
        object plats = store == "plats" ? value : store == "cust" && value != null ? (((Dictionary<string, object>)value).ContainsKey("plats") ? ((Dictionary<string, object>)value)["plats"] : null) : null;
        if ((store == "cust" || store == "plats") && !(plats is IList && ((IList)plats).OfType<string>().Contains("Snow Atlas")) && !(store == "plats" && value == null))
        {
            Bag(data, "health").Remove(key); Bag(db, "history").Remove(key);
        }
        string[] said = Said[store];
        if (store == "cust" && value == null) Log(me, "CustomerRemoved", "Removed " + key + " and everything saved about them", key);
        else if (store == "looks") Log(me, said[0] + (value == null ? "Cleared" : "Saved"), (value == null ? "Put back the colours for " : "Changed the colours for ") + TeamSays[key]);   // no customer: it isn't about one
        else if (store == "takes") Log(me, value == null ? "TicketPutBack" : "TicketTaken", (value == null ? "Put back " : "Is taking ") + key);
        else if (store == "monday") { var j = (value ?? now) as Dictionary<string, object>; if (j != null) Log(me, value == null ? "MondayRemoved" : Bool(j, "done") ? "MondayDone" : "MondaySaved", (value == null ? "Took off" : Bool(j, "done") ? "Ticked off" : now == null ? "Added" : "Changed") + (Bool(j, "help") ? " something somebody needs help with" : " a job from the Monday meeting"), Str(j, "c") == "" ? null : Str(j, "c")); }   // never what was typed
        else Log(me, said[0] + (value == null ? "Cleared" : "Saved"), (value == null ? "Cleared" : "Saved") + " the " + said[1] + " for " + key, key);
        // Next to SAMSync these go in its tables, saved together with the log line (issue #24). Removing a customer never removes SAMSync's
        var shared = theirs ? ToShared(store, value) : null;
        if (shared != null) done[done.Count - 1].Shared = shared;
        // Next to SAMSync with db/060, ORBIT's own per-customer work goes in its tables by account, with the log line. A new target rescores what SAMSync shows too
        if (legacy != null && (store == "rules" || store == "logos" || store == "service"))
        {
            var h = store == "rules" ? Json.Dict(Bag(data, "health"), key) : null;
            done[done.Count - 1].Own = new OwnChange { Store = store, Value = value == null ? null : Json.Write(value), Health = h == null ? null : Json.Write(h) };
        }
        // Team colours aren't about a customer: all of them go in their own row
        if (legacy != null && store == "looks") done[done.Count - 1].Own = new OwnChange { Store = store, Value = Json.Write(Bag(data, "looks")) };
        Commit(true);
        if (shared != null && SamSync != null) SamSync.Read();   // so the pages see it now, not at the next 5-minute read
        // The version before and after, so the page can tell whether somebody else saved in between
        a["before"] = before; a["rev"] = Rev;
    }

    // Somebody in SAM Technical says they'll take a ticket, or puts theirs back. The page only says which ticket: who and when are worked out here, so nobody can put a ticket in somebody else's name.
    // It changes nothing in ServiceNow, so they still put their name on it there. After two weeks it's forgotten: by then ServiceNow has a name, or it's nobody's again
    object Take(Dictionary<string, object> me, string key, object value)
    {
        if (!Bool(me, "admin") && Str(me, "home") != "tech") throw new Refused("denied", "Only SAM Technical can take these cases.");
        if (!Regex.IsMatch(key, @"\A[A-Z]{2,8}[0-9]{3,12}\z") || !(value == null || value is bool && (bool)value)) throw new Refused("bad", "That request wasn't understood.");
        var all = Bag(Data, "takes"); foreach (var k in all.Where(x => Date((Dictionary<string, object>)x.Value, "at") < DateTime.UtcNow.AddDays(-14)).Select(x => x.Key).ToList()) all.Remove(k);
        var had = Json.Dict(all, key);
        if (had != null && Str(had, "id") != Str(me, "id") && !(value == null && Bool(me, "admin"))) throw new Refused("again", Str(had, "who") + " already has that one.");
        return value == null ? null : new Dictionary<string, object> { { "id", Str(me, "id") }, { "who", Str(me, "name") }, { "at", Now() } };
    }

    // A job from SAM Technical's Monday meeting, or somebody asking for help (28 Dec 2026). The page says what it is and who has it. Who wrote it down, who ticked it off and when are worked out here, so nobody can say it for somebody else.
    // Ticked ones are forgotten after five weeks: the meeting only looks back at the last few. was: what the page thought it was changing, so an old page can't untick what somebody has just ticked
    static readonly string[] MondayHas = { "t", "c", "on", "who", "help", "done" };
    object Monday(Dictionary<string, object> me, string key, object value, Dictionary<string, object> was)
    {
        bool admin = Bool(me, "admin");
        if (!admin && Str(me, "home") != "tech" && Str(me, "home") != "cjt") throw new Refused("denied", "Only SAM Technical and Customer Journey can change the Monday meeting's jobs.");
        if (!Regex.IsMatch(key, @"\A[a-z0-9]{10,24}\z")) throw new Refused("bad", "That request wasn't understood.");
        var all = Bag(Data, "monday"); foreach (var k in all.Where(x => Bool((Dictionary<string, object>)x.Value, "done") && Date((Dictionary<string, object>)x.Value, "doneAt") < DateTime.UtcNow.AddDays(-35)).Select(x => x.Key).ToList()) all.Remove(k);
        var had = Json.Dict(all, key);
        if (value == null)
        {
            if (had != null && !admin && Str(had, "id") != Str(me, "id")) throw new Refused("denied", "Only whoever added that, or an ORBIT admin, can take it off. You can tick it off instead.");
            return null;
        }
        var v = value as Dictionary<string, object>;
        Func<string, int, bool> words = (k, most) => v.ContainsKey(k) && v[k] is string && ((string)v[k]).Length <= most && !Regex.IsMatch((string)v[k], @"[\x00-\x1f<>]");
        if (v == null || v.Count != MondayHas.Length || !words("t", 200) || ((string)v["t"]).Trim() == "" || !words("c", 200) || !words("on", 160) || !words("who", 80) || !new[] { "help", "done" }.All(k => v.ContainsKey(k) && v[k] is bool)) throw new Refused("bad", "That job isn't something ORBIT can keep.");
        if (had == null && all.Count >= 500) throw new Refused("bad", "There are too many jobs on the list. Tick some off first.");
        if (had != null && was != null && MondayHas.Any(k => !Same(was.ContainsKey(k) ? was[k] : null, had.ContainsKey(k) ? had[k] : null))) throw new Refused("again", "Somebody else changed that first. Have another look, then try again.");
        var kept = MondayHas.ToDictionary(k => k, k => v[k]); bool done = (bool)v["done"], before = had != null && Bool(had, "done");
        kept["by"] = had == null ? Str(me, "name") : Str(had, "by"); kept["id"] = had == null ? Str(me, "id") : Str(had, "id"); kept["at"] = had == null ? Now() : Str(had, "at");
        if (done) { kept["doneBy"] = before ? Str(had, "doneBy") : Str(me, "name"); kept["doneAt"] = before ? Str(had, "doneAt") : Now(); }
        return kept;
    }

    // What SAMSync gets from one save, or null when there's nothing for it. "" clears the account manager or CJT contact
    static SharedChange ToShared(string store, object value)
    {
        Func<string, string> name = x => string.IsNullOrWhiteSpace(x) ? null : Regex.Replace(x.Trim(), @"\s+", " ");
        var d = value as Dictionary<string, object>;
        if (store == "am") return new SharedChange { Am = name(value as string) ?? "" };
        if (store == "align" && name(value as string) != null) return new SharedChange { Align = name((string)value) };
        Func<object, List<string>> plats = x => x is IList ? ((IList)x).OfType<string>().Select(p => p.Trim()).Where(p => p != "").Distinct().ToList() : null;
        if (store == "cust" && d != null) return new SharedChange { Add = true, Am = name(Str(d, "am")), Sn = name(Str(Json.Dict(d, "sn") ?? new Dictionary<string, object>(), "sys")), Plats = d.ContainsKey("plats") ? plats(d["plats"]) : null };
        // A customer's platforms are SAMSync's products (owner decision H(b)). Clearing ORBIT's old override changes nothing there
        if (store == "plats") { var l = plats(value); return l == null ? null : new SharedChange { Plats = l }; }
        // The Intelligence service is SAMSync's managed service. Unticking it keeps their analyst, who is SAMSync's for other reasons too; unticking CJT clears the contact
        if (store == "svc" && d != null) return new SharedChange { Managed = Bool(d, "intel"), Intel = Bool(d, "intel") ? name(Str(d, "intelName")) : null, Cjt = Bool(d, "cjt") ? name(Str(d, "cjtName")) : "" };
        return null;
    }

    // The same saved value, whatever order the database hands its names back in
    static bool Same(object a, object b)
    {
        var d = a as Dictionary<string, object>; var e = b as Dictionary<string, object>;
        if (d != null || e != null) return d != null && e != null && d.Count == e.Count && d.All(x => e.ContainsKey(x.Key) && Same(x.Value, e[x.Key]));
        var l = a as IList; var m = b as IList;
        if (l != null || m != null) return l != null && m != null && l.Count == m.Count && Enumerable.Range(0, l.Count).All(i => Same(l[i], m[i]));
        return Json.Write(a) == Json.Write(b);
    }

    // A team's look: its two colours (c, c2), the shape of its light (fl, 0 to 3) and how much it moves (sp, 0 to 2), and nothing else, because every page puts these straight into its styles.
    // KEEP IN STEP: LIGHT_SHAPES and LIGHT_MOVES in shared/light.js
    static bool IsLook(Dictionary<string, object> v)
    {
        Func<string, int, bool> upTo = (k, most) => v.ContainsKey(k) && v[k] is int && (int)v[k] >= 0 && (int)v[k] <= most;
        return v != null && v.Count == 4 && new[] { "c", "c2" }.All(k => v.ContainsKey(k) && v[k] is string && Regex.IsMatch((string)v[k], @"\A#[0-9a-fA-F]{6}\z")) && upTo("fl", 3) && upTo("sp", 2);
    }

    // A customer's own health target: the share of devices that must report (target, 1 to 100) and the window that counts (days), and nothing else, because every page gets it.
    // KEEP IN STEP: WINDOWS in teams/sam-technical/technical-health.js
    static bool IsRule(Dictionary<string, object> v)
    {
        return v.Keys.All(k => k == "target" || k == "days") && (!v.ContainsKey("target") || v["target"] is int && (int)v["target"] >= 1 && (int)v["target"] <= 100)
            && (!v.ContainsKey("days") || v["days"] is int && new[] { 7, 14, 30 }.Contains((int)v["days"]));
    }

    // What SAM Intelligence keeps about a managed customer, and nothing else. Every page draws from this, so words are short, days are real days and nothing extra gets in.
    // What each part means is beside SVKEPT and wsState. KEEP IN STEP: SVKEPT in teams/sam-intelligence/service-score.js, and wsState in workshop.js
    static bool IsService(Dictionary<string, object> v)
    {
        Func<object, bool> day = x => { DateTime d; return x is string && Regex.IsMatch((string)x, @"\A20\d\d-\d\d-\d\d\z") && DateTime.TryParseExact((string)x, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d); };
        Func<object, bool> dayOrNone = x => x is string && (string)x == "" || day(x);
        Func<object, int, bool> words = (x, most) => x is string && ((string)x).Length <= most, name = (x, most) => words(x, most) && ((string)x).Trim() != "";
        Func<object, int, bool> upTo = (x, most) => x is int && (int)x >= 0 && (int)x <= most;
        // Has these names, and may have those, and no others
        Func<Dictionary<string, object>, string[], string[], bool> only = (d, must, may) => d != null && must.All(d.ContainsKey) && d.Keys.All(k => must.Contains(k) || may.Contains(k));
        var none = new string[0];
        if (!only(v, new[] { "m", "did", "own", "next", "ws" }, none) || !(v["m"] is string) || !day(v["m"] + "-01") || !dayOrNone(v["next"])) return false;
        // Ticked off: what it was, and the day
        var did = v["did"] as Dictionary<string, object>;
        if (did == null || did.Count > 60 || !did.All(x => Regex.IsMatch(x.Key, @"\A(buy(\.none|\.wait)?|report|second|call|(elp|ren)\|[^<>]{1,80})\z") && day(x.Value))) return false;
        // What was found: somebody has it, they decided to leave it, or it's done
        var own = v["own"] as Dictionary<string, object>;
        if (own == null || own.Count > 200 || !own.All(x => { var o = x.Value as Dictionary<string, object>; return name(x.Key, 120) && (only(o, new[] { "who", "by" }, none) && name(o["who"], 80) && day(o["by"]) || only(o, new[] { "left" }, none) && day(o["left"]) || only(o, new[] { "done" }, none) && day(o["done"])); })) return false;
        if (v["ws"] == null) return true;
        // The month's workshop: what they were asked, and what they said
        var ws = v["ws"] as Dictionary<string, object>;
        if (!only(ws, new[] { "list", "picks", "next", "held" }, new[] { "i", "step", "was", "now" }) || !(ws["held"] is bool) || !dayOrNone(ws["next"]) || new[] { "i", "step", "was", "now" }.Any(k => ws.ContainsKey(k) && !upTo(ws[k], 100))) return false;
        var list = ws["list"] as IList; var picks = ws["picks"] as Dictionary<string, object>; var asked = new HashSet<string>();
        if (list == null || picks == null || list.Count > 40) return false;
        foreach (var x in list)
        {
            var q = x as Dictionary<string, object>; var tag = q != null && q.ContainsKey("tag") ? q["tag"] as IList : null;
            if (!only(q, new[] { "k", "ask", "why", "doing", "tag", "save" }, none) || !name(q["k"], 130) || !asked.Add((string)q["k"]) || !name(q["ask"], 300) || !words(q["why"], 500) || !name(q["doing"], 300) || !upTo(q["save"], 100000000)
                || tag == null || tag.Count != 2 || !words(tag[0], 80) || !new object[] { "", "r", "a", "g" }.Contains(tag[1])) return false;
        }
        return picks.All(x => { var p = x.Value as Dictionary<string, object>; return asked.Contains(x.Key) && only(p, new[] { "yes" }, new[] { "who", "when" }) && p["yes"] is bool && (!p.ContainsKey("who") || words(p["who"], 80)) && (!p.ContainsKey("when") || dayOrNone(p["when"])); });
    }

    // ------------------------------------------------------------ Customer Journey (Journey.cs)
    // cj.book, cancel, wrote, follow, renewal, kept and services save one change in the tables shared with Sync. cj.report gives the numbers for one customer's report
    void JourneyAsk(string what, Dictionary<string, object> q, Dictionary<string, object> a, Visitor visitor)
    {
        string who; Dictionary<string, object> ask;
        try
        {
            lock (gate)
            {
                // The same checks as Run, because this doesn't go through it. KEEP IN STEP with Run
                if (broken != null) throw new Refused("broken", broken);
                var me = Who(Str(q, "token"), visitor);
                if (Bool(me, "mustChange")) throw new Refused("change", "Choose your own password first.");
                if (Calls == null) throw new Refused("denied", "Calls and renewals are kept in Sync, and this copy of ORBIT isn't next to it.");
                if (what != "report" && Bool(me, "view")) throw new Refused("denied", "Your account can look but not change anything.");
                ask = Journey.Check(what, q, Str(me, "home"), Bool(me, "admin")); who = Str(me, "msId");
            }
            if (what != "report") Calls.Do(what, ask, who);
            else
            {
                var r = Calls.Report((string)ask["account"], (string)ask["from"], (string)ask["to"]);
                // CAREFUL: what's written up about a call is ours, and never goes in anything a customer gets. Only that we spoke, and when
                if (Str(q, "for") != "us" && r.ContainsKey("spoke")) r["spoke"] = Json.List(r, "spoke").Select(x => new Dictionary<string, object> { { "kind", Str(x, "kind") }, { "day", Str(x, "day") } }).ToList();
                a["report"] = r;
            }
        }
        catch (JourneyRefused e) { throw new Refused(e.Code, e.Message); }
        if (what != "report" && SamSync != null) { SamSync.Read(); SamSyncTo(q, a); }   // so the pages show it now, not at the next 5-minute read
    }

    // ------------------------------------------------------------ cases (MadeUpServiceNow.cs)
    // One open case per problem. ORBIT raises it, follows it until it closes, then uses the next reading to see whether the problem has really gone (18 Dec 2026).
    // data.raised[customer][problem key]: number, id (ServiceNow's), title, state, priority, assignedTo, contact, group, raisedAt, by, updatedAt, url, closedAt ("" while it's open),
    //   check  once it's closed: waiting (no reading since), fixed, or still (the problem is still there). "" for our own servers' cases, which have no reading
    //   gone   true while it's open but the problem isn't there any more, so somebody can close it
    //   before the numbers of earlier cases for the same problem
    //   foundAt when ORBIT first saw the problem, from their reading. "" when it doesn't know
    //   first  who knew about it first, which whoever raises it says: us, customer, or "" when they didn't say
    // A shared server's case is filed under site:<name>, problem duj, on Softcat's own account
    // KEEP IN STEP: GROUPS and raisedHolds, both in raise-case.js. The priorities and the health score rule are in CaseRaising.cs, shared with SAMSync
    static readonly string[] CaseGroups = { "SAM Technical", "SAM Intelligence" };
    static readonly TimeSpan WaitForReading = TimeSpan.FromDays(2);   // after this long with no reading, the problem can be raised again anyway
    readonly HashSet<string> raising = new HashSet<string>();
    bool following;

    // Does this case stop another being raised for the same problem? Ones with no ID were made up by the prototype, before ORBIT could raise any
    static bool Holds(Dictionary<string, object> c, DateTime utc) { return Str(c, "id") != "" && (Str(c, "closedAt") == "" || (Str(c, "check") == "waiting" && Date(c, "closedAt") > utc - WaitForReading)); }

    void RaiseCase(Dictionary<string, object> q, Dictionary<string, object> a, Visitor visitor)
    {
        NewCase n; Dictionary<string, object> me;
        lock (gate)
        {
            // The same checks as Run, because this doesn't go through it. KEEP IN STEP with Run
            if (broken != null) throw new Refused("broken", broken);
            me = Who(Str(q, "token"), visitor);
            if (Bool(me, "mustChange")) throw new Refused("change", "Choose your own password first.");
            if (Bool(me, "view")) throw new Refused("denied", "Your account can look but not change anything.");
            if (Str(me, "home") != "tech" && Str(me, "home") != "cjt") throw new Refused("denied", "Only SAM Technical and CJT can raise cases.");
            n = Ready(q, me);
        }
        Raise(Str(q, "key"), n, me, a);
    }
    // Every check on the case itself, whoever is raising it, and the case ready to go. Needs the lock. It's marked as being raised, so Raise has to come next: that's what takes the mark off
    NewCase Ready(Dictionary<string, object> q, Dictionary<string, object> me)
    {
        string key = Str(q, "key"), issue = Str(q, "issue"); bool site = key.StartsWith("site:", StringComparison.Ordinal);
        if (Cases == null && NotSent == null) throw new Refused("denied", "ORBIT can't raise ServiceNow cases here.");
        if (key.Trim() == "" || key.Length > 200 || issue.Length > 200 || issue.Any(char.IsControl) || (site ? issue != "duj" : !Regex.IsMatch(issue, @"\A(extender|extender-release|connector|agents|coverage|arriving|housekeeping)\|\S"))) throw new Refused("bad", "That request wasn't understood.");
        var n = new NewCase { Issue = issue, Title = Words(q, "title", 160, false), Priority = Str(q, "priority"), Category = Words(q, "kind", 80, false), Group = Str(q, "group"), AssignedTo = Words(q, "assign", 80, false), Contact = Words(q, "contact", 120, false), Message = Words(q, "msg", 4000, true), Notes = Words(q, "notes", 8000, true), Team = Str(me, "home"), First = Str(q, "first") == "us" || Str(q, "first") == "customer" ? Str(q, "first") : "", FoundAt = "" };
        if (n.Title == "") throw new Refused("bad", "Give the case a subject.");
        if (n.Message == "" && !site) throw new Refused("bad", "Write a message to the customer.");
        if (CaseRaising.MentionsHealthScore(n.Title, n.Message, n.Notes, n.Category, n.Contact, n.AssignedTo)) throw new Refused("bad", CaseRaising.HealthScoreRefused);
        if (!CaseRaising.Priorities.Contains(n.Priority) || !(CaseGroups.Contains(n.Group) || (n.Group == "" && Cases == null))) throw new Refused("bad", "That request wasn't understood.");
        var had = Cases == null ? null : Json.Dict(Json.Dict(Bag(Data, "raised"), key), issue);
        if (had != null && Holds(had, DateTime.UtcNow)) throw new Refused("taken", Str(had, "closedAt") == "" ? "Somebody has already raised that one." : Str(had, "number") + " has just closed. ORBIT checks whether it worked at the next reading.");
        var health = Json.Dict(Bag(Data, "health"), key);
        if (!site && health != null && Problem(health, Json.Dict(Bag(Data, "rules"), key), issue) == false) throw new Refused("gone", "That problem has gone since you opened this. Refresh the page.");
        // When ORBIT found it comes from what's saved too: it's what Team Day shows as proof
        if (!site && health != null) n.FoundAt = Json.List(health, "fixes").Where(f => Str(f, "key") == issue).Select(f => Str(f, "since")).FirstOrDefault() ?? "";
        // The account comes from what's saved, never from the page
        string account = NextToSamSync ? "" : Str(Json.Dict(Json.Dict(Bag(Data, "cust"), key), "sn") ?? new Dictionary<string, object>(), "sys");
        if (Cases != null && account == "") account = site ? Cases.OurAccount : Cases.AccountFor(key);
        // A request that isn't sent can be kept without one: whoever reviews the list sees it's missing
        if (account == "" && Cases != null) throw new Refused("account", "ORBIT doesn't know this customer's ServiceNow account. Add it in Sources first.");
        n.Account = account;
        if (!raising.Add(key + "\n" + issue)) throw new Refused("taken", "Somebody is raising that one right now.");
        return n;
    }
    void Raise(string key, NewCase n, Dictionary<string, object> me, Dictionary<string, object> a)
    {
        string issue = n.Issue;
        try
        {
            if (Cases == null)
            {
                // Nothing is sent, so there's no case to keep or follow: only the request, on the Admin console's list
                try { NotSent(key, n); } catch (ServiceNowException e) { throw new Refused("servicenow", e.Message); }
                lock (gate)
                {
                    int before = Rev; foreach (var p in StillThere(key).Where(p => Str(p, "k") == issue && Str(p, "asked") == "")) p["asked"] = Now();   // so ORBIT never raises one somebody has seen to (RaiseNew)
                    Log(me, "CaseRequested", (n.Automatic ? "Automatically saved" : "Saved") + " a ServiceNow case request for " + key + ". Not sent", key); Commit(true); a["before"] = before; a["rev"] = Rev; a["notSent"] = true;
                }
                return;
            }
            SnCase got; bool linked;
            // Looks first. If an earlier try got through but its answer was lost, or somebody raised it by hand, that case is used instead of making another
            try { got = Cases.Find(n.Account, issue); linked = got != null; if (!linked) got = Cases.Raise(n); }
            catch (ServiceNowException e) { throw new Refused("servicenow", e.Message); }
            lock (gate)
            {
                int before = Rev; var raised = Bag(Data, "raised"); var old = Json.Dict(Json.Dict(raised, key), issue);
                var c = new Dictionary<string, object> { { "number", got.Number }, { "id", got.Id }, { "title", n.Title }, { "priority", n.Priority }, { "contact", n.Contact }, { "group", n.Group }, { "issue", issue }, { "raisedAt", Now() }, { "by", Str(me, "name") }, { "team", n.Team }, { "first", n.First }, { "foundAt", n.FoundAt }, { "closedAt", "" }, { "check", "" } };
                Copy(got, c);
                if (old != null && Str(old, "id") != "" && Str(old, "id") != got.Id) { c["before"] = List(old, "before").Concat(new[] { Str(old, "number") }).Reverse().Take(5).Reverse().ToList(); KeepPast(key, old); }
                Bag(raised, key)[issue] = c;
                Log(me, "CaseRaised", (linked ? "Linked " : "Raised ") + got.Number + " for " + key, key);
                Commit(true);
                a["before"] = before; a["rev"] = Rev; a["case"] = c; a["linked"] = linked; a["practice"] = true;
            }
        }
        finally { lock (gate) raising.Remove(key + "\n" + issue); }
    }

    // ------------------------------------------------------------ automatic raising (issue #21, db/069). Off until an admin switches it on in the admin console
    // Who raises these, for the log and Team Day: ORBIT itself, for SAM Technical. Never a person's name
    static readonly Dictionary<string, object> Itself = new Dictionary<string, object> { { "name", "ORBIT" }, { "home", "tech" } };
    class New { public AutoRules Rules; public string Name, Contact; public Dictionary<string, object> Problem, Fix; }

    // Raises a case for each new problem that passes every rule, worst first, the same way as a person's (Ready and Raise above). Runs after the stored readings are taken in. Returns how many it raised.
    // Whenever ORBIT can't be sure, it leaves the problem alone, and it stays in Ready to raise for a person (ready-to-raise.js). So does one held back by a daily limit, until there's room
    public int RaiseNew(DateTime utc)
    {
        var rules = NotSent == null || Cases != null || Automatic == null ? null : Automatic();
        var feed = rules == null || rules.Count == 0 || SamSync == null ? null : SamSync.Latest; var access = Json.Dict(feed, "access");
        // Without their cases and what's already on the list, nobody knows whether a problem has been seen to
        if (!Json.Bool(feed, "ok") || !Json.Bool(access, "cases") || !Json.Bool(access, "asked")) return 0;
        List<New> found; int n = 0, failed = 0; lock (gate) found = broken != null ? new List<New>() : NewOnes(rules, Json.List(feed, "customers"), utc);
        // One that couldn't be saved is tried again next time, and never holds up the others. After three, or when ORBIT can't save at all, it's not about that customer, so it stops
        foreach (var one in found) try { if (RaiseItself(one, utc)) n++; } catch (Refused r) { if (r.Code != "servicenow" || ++failed == 3) break; }
        if (n > 0) SamSync.Read();   // so the pages show them straight away
        return n;
    }

    // The problems it may raise. The daily limits come later, because they change with every case
    List<New> NewOnes(List<AutoRules> rules, List<Dictionary<string, object>> customers, DateTime utc)
    {
        var all = new List<New>(); var named = customers.ToLookup(c => Str(c, "n"), StringComparer.OrdinalIgnoreCase);
        foreach (var r in rules)
        {
            var c = customers.FirstOrDefault(x => Str(x, "id") == r.Account); string name = c == null ? "" : Str(c, "n");
            // Nobody can raise these on the page either: a lapsed customer, or one with no ServiceNow ID. With two of the same name, there's no telling whose it is
            if (name == "" || !Bool(c, "active") || Str(c, "sn") == "" || named[name].Count() != 1) continue;
            // They have a case of their own open, and only a person can tell whether it's about this. KEEP IN STEP: theirOwn in raise-case.js
            var cases = Json.List(c, "cases"); if (cases.Any(k => Str(k, "issue") == "")) continue;
            var h = Json.Dict(Bag(Data, "health"), name); if (h == null || Date(h, "checkedAt") < utc - WaitForReading) continue;
            var problems = Json.List(Json.Dict(Bag(db, "problems"), r.Account), "list"); object v; var people = c.TryGetValue("contacts", out v) ? v as List<object[]> : null;
            foreach (var f in Json.List(h, "fixes"))
            {
                string key = Str(f, "key"), level = Str(f, "level"); var p = problems.FirstOrDefault(x => Str(x, "k") == key && Str(x, "to") == "");
                if (!(level == "red" || (level == "amber" && r.Amber)) || !r.Kinds.Contains(key.Split('|')[0])) continue;
                // new, n and asked: see Found. from is when the reading was taken, so one from before it was switched on never counts
                if (p == null || !Bool(p, "new") || Date(p, "from") <= r.Since || Num(p, "n") < r.Readings || Str(p, "asked") != "") continue;
                if (cases.Concat(Json.List(c, "asked")).Any(k => Str(k, "issue") == key)) continue;
                all.Add(new New { Rules = r, Name = name, Contact = people == null || people.Count == 0 ? "" : people[0][0] as string ?? "", Problem = p, Fix = f });
            }
        }
        return all.OrderBy(x => Str(x.Fix, "level") == "red" ? 0 : 1).ThenByDescending(x => Num(x.Fix, "points")).ThenBy(x => Date(x.Problem, "from")).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
    }

    // Raises one, unless a daily limit or one of the checks says no. It's written down before it's raised: if that can't be saved nothing is raised, so a fault can never go past the limits or raise it twice
    bool RaiseItself(New one, DateTime utc)
    {
        NewCase n; string key = Str(one.Fix, "key"); Func<DateTime, DateTime> day = t => TimeZoneInfo.ConvertTimeFromUtc(t.ToUniversalTime(), Uk).Date;
        Func<Dictionary<string, object>> its = () => Json.List(Json.Dict(Bag(db, "problems"), one.Rules.Account), "list").FirstOrDefault(p => Str(p, "k") == key && Str(p, "to") == "");
        lock (gate)
        {
            var p = its(); if (p == null || Str(p, "asked") != "") return false;
            var today = Bag(db, "problems").SelectMany(x => Json.List(x.Value as Dictionary<string, object>, "list").Where(o => Str(o, "on") != "" && day(Date(o, "asked")) == day(utc)).Select(o => new { Account = x.Key, On = Str(o, "on") })).ToList();
            if (today.Count(x => x.Account == one.Rules.Account) >= one.Rules.PerCustomer || today.Count(x => x.On == one.Rules.Connection) >= one.Rules.PerDay) return false;
            var q = CaseWords.Draft(one.Name, Json.Dict(Bag(Data, "health"), one.Name), one.Fix, one.Contact, utc);
            q["key"] = one.Name; q["issue"] = key; q["group"] = ""; q["assign"] = ""; q["first"] = "us";   // nobody's name on it, and the ServiceNow connection's own group
            try { n = Ready(q, Itself); } catch (Refused) { return false; }   // such as words that mention a score: somebody has to look at it
            n.Automatic = true; p["asked"] = utc.ToString("o"); p["on"] = one.Rules.Connection;
            try { Commit(false); } catch (Refused) { raising.Remove(one.Name + "\n" + key); throw; }
        }
        try { Raise(one.Name, n, Itself, new Dictionary<string, object>()); return true; }
        catch (Refused r) when (r.Code == "servicenow") { lock (gate) { var p = its(); if (p != null) { p.Remove("asked"); p.Remove("on"); Commit(false); } } throw; }
    }
    Dictionary<string, object> Data { get { return (Dictionary<string, object>)db["data"]; } }
    static void Copy(SnCase from, Dictionary<string, object> c) { c["state"] = from.State; c["assignedTo"] = from.AssignedTo; c["updatedAt"] = from.Updated; c["url"] = ""; }
    // What somebody typed, tidied and cut to a sensible length. lines: it may have more than one
    static string Words(Dictionary<string, object> q, string k, int max, bool lines)
    {
        string s = lines ? Regex.Replace(Str(q, k).Replace("\r\n", "\n"), @"[\p{Cc}-[\n\t]]", "").Trim() : Regex.Replace(Str(q, k), @"[\s\p{Cc}]+", " ").Trim();
        return s.Length > max ? s.Substring(0, max) : s;
    }

    // Is the problem in their latest reading? Null when that part couldn't be read, because then nobody knows.
    // KEEP IN STEP: rescore() in technical-health.js. Devices reporting depends on the customer's own target, which a reading doesn't know about. The parts are fixPart() in present-customer.js
    static bool? Problem(Dictionary<string, object> health, Dictionary<string, object> rule, string issue)
    {
        string kind = issue.Split('|')[0], part = PartOf(issue);
        var p = Json.List(health, "parts").FirstOrDefault(x => Str(x, "key") == part);
        if (p == null || Json.Str(p, "got") == "") return null;
        if (kind == "coverage")
        {
            int days = Json.Int(rule, "days") ?? Json.Int(health, "days") ?? 7, target = Json.Int(rule, "target") ?? Json.Int(health, "target") ?? 70;
            int? all = Json.Int(health, "devices"), seen = Json.Int(Json.Dict(health, "seen"), days.ToString(System.Globalization.CultureInfo.InvariantCulture)) ?? (days == (Json.Int(health, "days") ?? 7) ? Json.Int(health, "reporting") : null);
            if (all == null || all == 0 || seen == null) return null;
            bool low = 100.0 * seen.Value / all.Value < target;
            return issue == "coverage|unscanned" ? !low && seen < all : low;
        }
        return Json.List(health, "fixes").Any(f => Str(f, "key") == issue);
    }

    static string PartOf(string issue) { string kind = issue.Split('|')[0]; return kind == "connector" ? "connectors" : kind == "agents" ? "agents" : kind.StartsWith("extender", StringComparison.Ordinal) ? "extenders" : kind == "arriving" ? "arriving" : "coverage"; }

    // Asks ServiceNow how the open cases are, then checks the closed ones against the latest reading. Runs every 5 minutes. Returns how many cases changed
    public int FollowCases(DateTime utc)
    {
        List<string> ids;
        lock (gate)
        {
            if (broken != null || Cases == null || following) return 0;
            ids = Raised().Where(x => Str(x.Value, "closedAt") == "").Select(x => Str(x.Value, "id")).ToList();
            following = true;
        }
        try
        {
            List<SnCase> now = null;
            if (ids.Count > 0) try { now = Cases.Read(ids); } catch (ServiceNowException) { }   // no answer: the cases stay as they were, and it tries again in 5 minutes
            lock (gate)
            {
                int n = 0; var health = Bag(Data, "health"); var rules = Bag(Data, "rules"); var orbit = new Dictionary<string, object> { { "name", "ORBIT" } };
                foreach (var x in Raised())
                {
                    string who = x.Key; var c = x.Value; string was = Json.Write(c); bool site = who.StartsWith("site:", StringComparison.Ordinal);
                    if (now != null && Str(c, "closedAt") == "" && ids.Contains(Str(c, "id")))
                    {
                        var got = now.FirstOrDefault(s => s.Id == Str(c, "id")); DateTime? ended = null;
                        if (got != null) { Copy(got, c); c.Remove("missed"); if (!got.Open) ended = got.Ended ?? utc; }
                        // Not there three times running: deleted, or ORBIT isn't allowed to see it. Either way, waiting for it would go on for ever
                        else { c["missed"] = Num(c, "missed") + 1; if (Num(c, "missed") >= 3) { c["state"] = "Not in ServiceNow"; ended = utc; } }
                        if (ended != null)
                        {
                            c["closedAt"] = (ended > utc ? utc : ended.Value).ToString("o"); c["check"] = site ? "" : "waiting"; c.Remove("gone");
                            Log(orbit, "CaseClosed", Str(c, "number") + " for " + who + " has closed", who);
                        }
                    }
                    var h = site ? null : Json.Dict(health, who);
                    if (h != null)
                    {
                        bool open = Str(c, "closedAt") == ""; string check = Str(c, "check");
                        // Only a reading taken since counts. One from before can't say whether it worked
                        bool? there = Date(h, "checkedAt") > Date(c, open ? "raisedAt" : "closedAt") ? Problem(h, Json.Dict(rules, who), Str(c, "issue")) : null;
                        if (open && there != null) { if (there.Value) c.Remove("gone"); else c["gone"] = true; }
                        // Once it's fixed that's that: if the problem comes back, it's a new one and gets a new case
                        if (!open && there != null && check != "fixed")
                        {
                            string result = there.Value ? "still" : "fixed";
                            if (result != check) { c["check"] = result; c["checkedAt"] = Str(h, "checkedAt"); Log(orbit, "CaseChecked", Str(c, "number") + " for " + who + (there.Value ? " closed, but the problem is still there" : " worked: the problem has gone"), who); }
                        }
                    }
                    if (Json.Write(c) != was) n++;
                }
                if (n > 0) try { Commit(true); } catch (Refused) { return 0; }   // couldn't be saved, so it's forgotten and done again next time
                return n;
            }
        }
        finally { lock (gate) following = false; }
    }
    // Every case ORBIT really raised, with the customer it's for
    List<KeyValuePair<string, Dictionary<string, object>>> Raised()
    {
        return Bag(Data, "raised").Where(w => w.Value is Dictionary<string, object>).SelectMany(w => ((Dictionary<string, object>)w.Value).Values.OfType<Dictionary<string, object>>().Where(c => Str(c, "id") != "").Select(c => new KeyValuePair<string, Dictionary<string, object>>(w.Key, c))).ToList();
    }

    // ------------------------------------------------------------ Team Day (team-day.js)
    // A case for the same problem takes the old one's place in data.raised, so the old one's dates are kept here. Without them, a year of cases would come out short
    void KeepPast(string key, Dictionary<string, object> old)
    {
        DateTime since = DateTime.UtcNow.AddDays(-400);
        Bag(db, "raisedPast")[key] = Json.List(Bag(db, "raisedPast"), key).Where(x => Date(x, "raisedAt") > since).Concat(new[] { new Dictionary<string, object> { { "id", Str(old, "id") }, { "raisedAt", Str(old, "raisedAt") }, { "closedAt", Str(old, "closedAt") }, { "check", Str(old, "check") }, { "team", Str(old, "team") }, { "foundAt", Str(old, "foundAt") }, { "first", Str(old, "first") } } }).ToList();
    }

    // When each problem was found and when it went, one reading at a time (23 Dec 2026).
    // problems[SAMSync's account, or the name when there isn't one] = { name, list: [{ k: the problem's key, from, to: "" while it's there, target and days: what a coverage one was judged by }] }
    //  - By account, so a customer renamed in SAMSync keeps theirs. Kept for 400 days, but never dropped while the problem's still there
    //  - Outside data, so the pages only get what TeamDay counts. Next to SAMSync it stays in the saved work, as raisedPast does: there's no table for it
    //  - Each problem in the reading gets since: when it was found. It's carried on for as long as the problem is there, so a problem that comes back later is a new one
    //  - For automatic raising (RaiseNew), each problem also has:
    //      new    it turned up in a part ORBIT had read before. Everything in a customer's first reading was already there, so adding a customer never raises cases. Nor does a new target of ours
    //      n      how many readings in a row have shown it. One that couldn't read that part doesn't count either way
    //      asked  when a case was asked for, by a person or by ORBIT, and on: the ServiceNow connection, only when it was ORBIT. So each is only ever raised once by itself
    //    read is the parts read so far, and target and days what coverage was last judged by
    void Found(string name, string account, Dictionary<string, object> shown, DateTime when)
    {
        var all = Bag(db, "problems"); string key = string.IsNullOrWhiteSpace(account) ? name : account, now = when.ToString("o");
        var had = Json.Dict(all, key) ?? new Dictionary<string, object>(); var read = List(had, "read"); bool sameTarget = Json.Int(had, "target") == Json.Int(shown, "target") && Json.Int(had, "days") == Json.Int(shown, "days");
        var list = Json.List(had, "list").Where(p => Str(p, "to") == "" || Date(p, "to") > when.AddDays(-400)).ToList();
        var here = Json.List(shown, "fixes").Where(f => Str(f, "key") != "").ToList();
        foreach (var p in list.Where(p => Str(p, "to") == "" && !here.Any(f => Str(f, "key") == Str(p, "k"))).ToList())
        {
            // Null when that part couldn't be read. Nobody knows then, so it stays as it was
            bool? there = Problem(shown, p, Str(p, "k"));
            if (there == false) p["to"] = now;
            // Still short of the target it was found with, so somebody only changed the target. That fixed nothing, so it's forgotten, not counted as gone
            else if (there == true && (Json.Int(p, "target") != Json.Int(shown, "target") || Json.Int(p, "days") != Json.Int(shown, "days"))) list.Remove(p);
        }
        foreach (var f in here)
        {
            string k = Str(f, "key"); var p = list.FirstOrDefault(x => Str(x, "k") == k && Str(x, "to") == "");
            if (p == null) list.Add(p = new Dictionary<string, object> { { "k", k }, { "from", now }, { "to", "" }, { "new", read.Contains(PartOf(k)) && (PartOf(k) != "coverage" || sameTarget) } });
            p["n"] = Num(p, "n") + 1;
            if (k.StartsWith("coverage|", StringComparison.Ordinal)) { p["target"] = Json.Int(shown, "target"); p["days"] = Json.Int(shown, "days"); }
            f["since"] = Str(p, "from");
        }
        read = read.Union(Json.List(shown, "parts").Where(p => Json.Str(p, "got") != "").Select(p => Str(p, "key"))).ToList();
        all[key] = new Dictionary<string, object> { { "name", name }, { "list", list }, { "read", read }, { "target", Json.Int(shown, "target") }, { "days", Json.Int(shown, "days") } };
    }
    // Puts since back on a customer's problems after a new target has made their coverage one again. One that's only there because of the new target gets its own at the next reading
    void Since(string name, Dictionary<string, object> health)
    {
        var open = StillThere(name);
        foreach (var f in Json.List(health, "fixes")) { var p = open.FirstOrDefault(x => Str(x, "k") == Str(f, "key")); if (p != null) f["since"] = Str(p, "from"); }
    }
    // A customer's problems that are still there, by name
    List<Dictionary<string, object>> StillThere(string name) { return Bag(db, "problems").Values.OfType<Dictionary<string, object>>().Where(x => Str(x, "name") == name).SelectMany(x => Json.List(x, "list")).Where(p => Str(p, "to") == "").ToList(); }
    // What Team Day counts, for the last year. Sent only when somebody opens it. Anyone signed in may look: it's no more than they can see customer by customer
    //   scores    each customer's score on the days it changed: { customer: [{ d, s }] }
    //   raised    the cases SAM Technical raised in ORBIT: [day raised, day closed or "", check, day ORBIT found the problem or "", first] (check and first: see RaiseCase). practice: they were raised in the practice ServiceNow.
    //             Customer Journey can raise them too, and theirs are in neither count: Team Day is only about SAM Technical (Rob, 23 Dec 2026), and no customer raised them
    //   problems  every problem ORBIT found, whether or not it got a case: [customer, kind, day found, day it had gone or ""]. kind is the first half of its key.
    //             Leaves out ones that are only information, and ones still open for a customer ORBIT has no reading for any more, because nobody knows about those now
    //   cases, projects, withProjects, undated   from SAMSync (SamSyncFeed.cs), without the cases ORBIT raised itself. Null when there's nothing to read them from
    // Next to SAMSync, ORBIT's cases are in its shared tables and not here (issue #24), so they come from there too. sent: false when ORBIT can't read which ones they are
    void TeamDay(Dictionary<string, object> a)
    {
        Func<string, string> on = when => { DateTime t; return DateTime.TryParse(when, null, DateTimeStyles.RoundtripKind, out t) && t != DateTime.MinValue ? TimeZoneInfo.ConvertTimeFromUtc(t.ToUniversalTime(), Uk).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : ""; };
        Func<Dictionary<string, object>, string, string> day = (c, k) => on(Str(c, k));
        var scores = new Dictionary<string, object>();
        foreach (var name in Bag(db, "history").Keys.ToList())
        {
            var days = Json.List(Bag(db, "history"), name);
            scores[name] = days.Where((d, i) => i == 0 || Num(d, "s") != Num(days[i - 1], "s")).ToList();
        }
        var kept = Raised().Select(x => x.Value).Concat(Bag(db, "raisedPast").Keys.ToList().SelectMany(k => Json.List(Bag(db, "raisedPast"), k))).ToList();
        a["scores"] = scores; a["practice"] = Cases != null;
        Func<string, bool> tech = team => team == "tech" || team == "";   // from before the team was written down, when only SAM Technical could raise one
        var raised = kept.Where(c => tech(Str(c, "team"))).Select(c => new object[] { day(c, "raisedAt"), day(c, "closedAt"), Str(c, "check"), day(c, "foundAt"), Str(c, "first") }).Where(c => (string)c[0] != "").ToList();
        var year = SamSync == null ? null : SamSync.Year; var ours = new HashSet<string>(kept.Select(c => Str(c, "id")));
        var cases = year == null ? null : year["cases"] as List<object[]>; var sent = year == null ? null : year["orbit"] as List<string[]>;
        // Whether one that has closed worked: their latest reading says, if it was taken on a later day. The same words as check
        Func<string, string, string, string> worked = (name, issue, closed) =>
        {
            if (closed == "" || issue == "duj") return "";
            var h = Json.Dict(Bag(Data, "health"), name);
            bool? there = h == null || string.CompareOrdinal(day(h, "checkedAt"), closed) <= 0 ? null : Problem(h, Json.Dict(Bag(Data, "rules"), name), issue);
            return there == null ? "waiting" : there.Value ? "still" : "fixed";
        };
        if (sent != null) raised.AddRange(sent.Where(c => ours.Add(c[0]) && tech(c[3])).Select(c => new object[] { c[4], c[5], worked(c[1], c[2], c[5]), on(c[6]), c[7] }));
        a["raised"] = raised; a["sent"] = sent != null;
        DateTime yearAgo = DateTime.UtcNow.AddYears(-1); var read = Bag(Data, "health");
        a["problems"] = Bag(db, "problems").Values.OfType<Dictionary<string, object>>().SelectMany(c => Json.List(c, "list")
            .Where(p => Str(p, "k") != "coverage|unscanned" && !Str(p, "k").StartsWith("housekeeping|", StringComparison.Ordinal) && (Str(p, "to") == "" ? read.ContainsKey(Str(c, "name")) : Date(p, "to") > yearAgo))
            .Select(p => new object[] { Str(c, "name"), Str(p, "k").Split('|')[0], day(p, "from"), day(p, "to") })).ToList();
        a["cases"] = cases == null ? null : cases.Where(c => !ours.Contains((string)c[0])).Select(c => new object[] { c[1], c[2] }).ToList();
        a["projects"] = year == null ? null : year["projects"]; a["undated"] = year == null ? 0 : year["undated"]; a["withProjects"] = year == null ? -1 : year["withProjects"];
    }

    // ------------------------------------------------------------ review packs (ReviewPack.cs)
    const int KeepPacks = 4;   // for each customer, in full. A year of quarterly reviews. Next to SAMSync, every one stays in the shared documents too
    // Keeps a customer's review pack. Anyone who can change things may make one. One a day: another the same day is a new version of it, not a second document
    void SavePack(Dictionary<string, object> me, Dictionary<string, object> q, Dictionary<string, object> a)
    {
        string key = Str(q, "key");
        if (Bool(me, "view")) throw new Refused("denied", "Your account can look but not change anything.");
        var pack = key.Trim() == "" || key.Length > 200 ? null : ReviewPack.Clean(Json.Dict(q, "pack"));
        if (pack == null) throw new Refused("bad", "That request wasn't understood.");
        var all = Json.List(Bag(db, "packs"), key); string now = Now();
        Func<string, string> ukDay = at => { DateTime t; return DateTime.TryParse(at, null, DateTimeStyles.RoundtripKind, out t) ? UkDay(t.ToUniversalTime()) : ""; };
        var today = all.FirstOrDefault(p => ukDay(Str(p, "at")) == ukDay(now));
        // Who made it and when are ORBIT's to say, never the page's
        pack["id"] = today == null ? Guid.NewGuid().ToString() : Str(today, "id"); pack["version"] = today == null ? 1 : Num(today, "version") + 1; pack["at"] = now; pack["by"] = Str(me, "name");
        all.Remove(today); all.Insert(0, pack); all = all.Take(KeepPacks).ToList();
        int before = Rev; var brief = all.Select(ReviewPack.Short).ToList();
        Bag(db, "packs")[key] = all; Bag((Dictionary<string, object>)db["data"], "packs")[key] = brief;
        Log(me, "PackSaved", "Saved a review pack for " + key, key);
        Paper paper = null;
        if (work.KeepsLog) done[done.Count - 1].Paper = paper = new Paper { Id = Guid.Parse(Str(pack, "id")), Version = Num(pack, "version"), Title = key + ": Snow Atlas review", Html = ReviewPack.Page(key, pack), Data = Json.Write(pack),
            Kind = "Review pack", Summary = "Snow Atlas review pack made in ORBIT (version " + Num(pack, "version") + ")", Points = ReviewPack.Points(pack) };
        Commit(true);
        a["before"] = before; a["rev"] = Rev; a["packs"] = brief; a["filed"] = paper != null && paper.Filed; a["html"] = ReviewPack.Inside(key, pack);
    }
    // One saved pack, as it was. Anyone signed in may look
    void OpenPack(Dictionary<string, object> q, Dictionary<string, object> a)
    {
        string key = Str(q, "key"); var pack = Json.List(Bag(db, "packs"), key).FirstOrDefault(p => Str(p, "id") == Str(q, "id"));
        if (pack == null) throw new Refused("gone", "That review pack isn't here any more.");
        a["html"] = ReviewPack.Inside(key, pack);
    }

    // The one time zone the trend counts days in
    public static readonly TimeZoneInfo Uk = Find("Europe/London", "GMT Standard Time");
    // Today is the London day, not the UTC one (issue #673)
    public static string UkDay(DateTime utc) { return TimeZoneInfo.ConvertTimeFromUtc(utc, Uk).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
    static TimeZoneInfo Find(string everywhere, string windows) { TimeZoneInfo z; return TimeZoneInfo.TryFindSystemTimeZoneById(everywhere, out z) ? z : TimeZoneInfo.FindSystemTimeZoneById(windows); }

    // ------------------------------------------------------------ stored readings (issue #91)
    // The connector platform reads each SAMSync customer's Snow Atlas and stores the reading in orbit.platform_checks, with no score (16 Dec 2026).
    // ORBIT scores them here, with its own targets, and keeps them in data.health and its history, so the pages,
    // the trend and SAMSync's account screen (db/017) all work as before. A customer keeps whichever reading is newer.
    // readings: the latest one per customer. score: OrbitEngine.ScoreStored. Returns how many customers got a new score
    public int TakeStored(IList<StoredReading> readings, Func<IDictionary<string, Dictionary<string, object>>, DateTime, Dictionary<string, Dictionary<string, object>>> score, DateTime utc)
    {
        if (readings == null || score == null) return 0;
        // One per SAMSync account, so two with the same name each get their own score (issue #24). Readings with no account (tests, a PC) go by name
        Func<StoredReading, string> keyOf = r => string.IsNullOrWhiteSpace(r.AccountId) ? r.Name.Trim() : r.AccountId;
        var latest = readings.Where(r => r != null && !string.IsNullOrWhiteSpace(r.Name) && r.Reading != null)
            .GroupBy(keyOf, StringComparer.Ordinal).Select(g => g.OrderByDescending(r => r.CheckedAt).First()).ToList();
        if (latest.Count == 0) return 0;
        lock (gate)
        {
            if (broken != null) return 0;
            var taken = Bag(db, "stored");
            var fresh = latest.Where(r => Str(taken, keyOf(r)) != r.CheckId).ToList();
            if (fresh.Count == 0) return 0;
            // Everyone's go in, not only the new ones, so agent versions are judged across the whole fleet
            var scores = score(latest.ToDictionary(keyOf, r => r.Reading, StringComparer.Ordinal), utc);
            var health = Bag((Dictionary<string, object>)db["data"], "health");
            int n = 0;
            foreach (var r in fresh)
            {
                string name = r.Name.Trim(); taken[keyOf(r)] = r.CheckId;
                Dictionary<string, object> h; object had;
                if (scores == null || !scores.TryGetValue(keyOf(r), out h) || h == null) continue;   // nothing worth scoring: the last good score stays
                h["name"] = name;
                if (health.TryGetValue(name, out had) && had is Dictionary<string, object> && Date((Dictionary<string, object>)had, "checkedAt") > r.CheckedAt) continue;
                h["checkedAt"] = r.CheckedAt.ToUniversalTime().ToString("o"); h["from"] = "stored";
                string src = string.IsNullOrWhiteSpace(r.SourcePlatform) ? "SnowAtlas" : r.SourcePlatform.Trim();
                h["sourcePlatform"] = src;
                // Issue #548: shown next to the score, never part of it (TechHealth.Score doesn't read it)
                h["licenceDrift"] = (object)r.LicenceDrift ?? new List<Dictionary<string, object>>();
                // Issue #553: the customer's NPS and CSAT, likewise next to the score and never part of it
                if (r.Surveys != null) h["surveys"] = r.Surveys;
                Keep(name, h, r.CheckedAt.ToUniversalTime(), r.AccountId, src); n++;
            }
            Commit(n > 0);
            return n;
        }
    }

    // The only place a new reading's health is saved. The history keeps the reading's own score, so a changed target never looks like a change at the customer.
    // What's shown is scored with the customer's own rules (TechHealth.Rescore)
    // Next to SAMSync it also goes on the account's row for the day (db/060), saved with everything else at the next Commit
    void Keep(string name, Dictionary<string, object> health, DateTime when, string account = null, string sourcePlatform = "SnowAtlas")
    {
        var data = (Dictionary<string, object>)db["data"];
        Trend(name, health, when); var shown = TechHealth.Rescore(health, Json.Dict(Bag(data, "rules"), name)); Bag(data, "health")[name] = shown;
        Found(name, account, shown, when);
        Guid id; object score;
        if (legacy != null && Guid.TryParse(account, out id))
            done.Add(new Done { Score = new Score { Account = id, Day = TimeZoneInfo.ConvertTimeFromUtc(when, Uk).Date, Value = health.TryGetValue("score", out score) && score is int ? (int?)score : null, Health = Json.Write(shown), SourcePlatform = string.IsNullOrWhiteSpace(sourcePlatform) ? "SnowAtlas" : sourcePlatform } });
    }

    // One score per customer per UK day, kept for a year (15 Dec 2026). The trend is the change since about a week ago.
    // past.week and past.month are the scores just before this Monday and before the 1st, for SAM Technical's health card and Present (null until history goes back that far)
    // past.last is the score just before the Monday before that one, for the Monday meeting: on a Monday, "since Monday" would only be since yesterday
    // past.day is the score on the last working day, for the search bar's "What's changed since yesterday?". Only that day's own: with none saved then it's null, so an older score is never called yesterday's
    public const int HistoryDays = 366;
    void Trend(string name, Dictionary<string, object> health, DateTime when)
    {
        object had, score; var all = Bag(db, "history"); health["trend"] = null; health["past"] = null;
        if (!health.TryGetValue("score", out score) || !(score is int)) return;
        DateTime day = TimeZoneInfo.ConvertTimeFromUtc(when, Uk).Date;
        string today = day.ToString("yyyy-MM-dd");
        var days = (all.TryGetValue(name, out had) ? ((IEnumerable)had).OfType<Dictionary<string, object>>() : new Dictionary<string, object>[0]).Where(d => Str(d, "d") != today).ToList();
        var entry = new Dictionary<string, object> { { "d", today }, { "s", score } }; Reasons(entry, days.LastOrDefault(), health); days.Add(entry);
        if (days.Count > HistoryDays) days = days.Skip(days.Count - HistoryDays).ToList();
        TechHealth.SamePoints(days);   // before anything is compared
        all[name] = days;
        // The last score saved on or before a day, or null if history starts after it
        Func<DateTime, object> at = d => { string k = d.ToString("yyyy-MM-dd"); var o = days.LastOrDefault(x => string.CompareOrdinal(Str(x, "d"), k) <= 0); return o == null ? null : (object)Num(o, "s"); };
        object week = at(day.AddDays(-6));
        if (week != null) health["trend"] = (int)score - (int)week;
        string before = WorkDayBefore(day).ToString("yyyy-MM-dd"); var last = days.LastOrDefault(x => Str(x, "d") == before);
        health["past"] = new Dictionary<string, object> { { "day", last == null ? null : (object)Num(last, "s") }, { "week", at(day.AddDays(-(((int)day.DayOfWeek + 6) % 7) - 1)) }, { "last", at(day.AddDays(-(((int)day.DayOfWeek + 6) % 7) - 8)) }, { "month", at(new DateTime(day.Year, day.Month, 1).AddDays(-1)) } };
    }

    // Friday for a Monday and the weekend, otherwise the day before. KEEP IN STEP: dayBack in web/northstar/pages/my-day.js
    public static DateTime WorkDayBefore(DateTime day) { return day.AddDays(day.DayOfWeek == DayOfWeek.Monday ? -3 : day.DayOfWeek == DayOfWeek.Sunday ? -2 : -1); }

    // What moved the score (#546). day.p is each part's points that day, { coverage: 30, arriving: 10, ... } (null when it wasn't measured), and day.n the note
    // of each part whose points changed since before (the day before), so Over time can say which part moved it, from what to what, and why.
    // Always the standard rules, like day.s: a customer's own target would look like a change at the customer. KEEP IN STEP: trailWhy in trail.js
    public static void Reasons(Dictionary<string, object> day, Dictionary<string, object> before, Dictionary<string, object> health)
    {
        var parts = Json.List(TechHealth.Rescore(health, null), "parts"); if (parts.Count == 0) return;
        var had = before == null ? null : Json.Dict(before, "p"); var p = new Dictionary<string, object>(); var n = new Dictionary<string, object>();
        Func<object, double?> pts = o => o is IConvertible ? Convert.ToDouble(o, CultureInfo.InvariantCulture) : (double?)null;
        foreach (var x in parts)
        {
            string k = Json.Str(x, "key"); object got, was; if (k == "") continue;
            x.TryGetValue("got", out got); p[k] = got;
            if (had == null || !had.TryGetValue(k, out was) || pts(was) != pts(got)) n[k] = Json.Str(x, "note");
        }
        day["p"] = p; if (n.Count > 0) day["n"] = n;
        int? set = TechHealth.PointsOf(health); if (set != null) day["w"] = set.Value;
    }

    // One list from the saved data, made if it isn't there yet. That's why a new list needs no change to old files
    static Dictionary<string, object> Bag(Dictionary<string, object> data, string store)
    {
        object v;
        if (!data.TryGetValue(store, out v) || !(v is Dictionary<string, object>)) data[store] = v = new Dictionary<string, object>();
        return (Dictionary<string, object>)v;
    }

    // ------------------------------------------------------------ passwords
    // The rules for a password people choose. before: who they were, to stop them choosing the same one again
    void SetPassword(Dictionary<string, object> p, string pass, Dictionary<string, object> before)
    {
        if (pass.Length < MinPassword) throw new Refused("pass", "Use at least " + MinPassword + " characters. Three random words work well.");
        if (pass.Length > 200) throw new Refused("pass", "That password is too long.");
        string low = pass.ToLowerInvariant();
        if (low.Contains(Str(p, "user")) && Str(p, "user").Length > 2) throw new Refused("pass", "Don't use your username in your password.");
        if (low.Distinct().Count() < 5 || low.StartsWith("password") || low.StartsWith("1234567890") || low.StartsWith("qwertyuiop")) throw new Refused("pass", "That one is too easy to guess. Try three random words.");
        if (before != null && Matches(before, pass)) throw new Refused("pass", "That's the password you already have. Choose a new one.");
        Keep(p, pass);
    }

    // Scrambles it with its own random salt, so two people with the same password don't look the same
    static void Keep(Dictionary<string, object> p, string pass)
    {
        byte[] salt = Random(16);
        p["salt"] = Convert.ToBase64String(salt); p["rounds"] = Rounds; p["hash"] = Convert.ToBase64String(Hash(pass, salt, Rounds));
    }

    static bool Matches(Dictionary<string, object> p, string pass)
    {
        byte[] want = Convert.FromBase64String(Str(p, "hash")), got = Hash(pass, Convert.FromBase64String(Str(p, "salt")), Num(p, "rounds"));
        return CryptographicOperations.FixedTimeEquals(want, got);   // always checks every byte, so timing gives nothing away
    }

    static byte[] Hash(string pass, byte[] salt, int rounds)
    {
        if (pass.Length > 200) pass = pass.Substring(0, 201);
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pass), salt, rounds, HashAlgorithmName.SHA256, 32);
    }

    static byte[] Random(int n) { return RandomNumberGenerator.GetBytes(n); }
    static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }

    // ------------------------------------------------------------ the file
    // Reads what's saved, or the copy from the save before if it's damaged. If neither can be read, ORBIT stops: starting empty would save over everybody's work
    void Load()
    {
        List<string> saved;
        try { saved = work.Read(); }
        catch (Exception) { broken = "ORBIT can't reach its saved information. Try again in a minute."; return; }
        broken = null;
        if (saved.Count == 0)
        {
            db = new Dictionary<string, object>();
            db["version"] = 1; db["rev"] = 1; db["people"] = new ArrayList(); db["data"] = new Dictionary<string, object>(); db["log"] = new ArrayList();
            Overlay(); return;
        }
        foreach (string text in saved)
        {
            try
            {
                var d = (Dictionary<string, object>)Json.Read(text);
                d["people"] = new ArrayList((ICollection)d["people"]); d["log"] = new ArrayList((ICollection)d["log"]);
                if (!(d["data"] is Dictionary<string, object>)) continue;
                foreach (Dictionary<string, object> p in (ArrayList)d["people"]) if (Str(p, "id") == "") throw new InvalidDataException();
                // ORBIT once connected to Snow Atlas itself: what it kept for that, locked keys included, goes at the next save
                d.Remove("conns"); d.Remove("morning"); d.Remove("seeded");
                db = d; Overlay(); return;
            }
            catch (Exception) { }
        }
        broken = "ORBIT can't read its saved information, so it has stopped to keep it safe. Don't delete anything: ask whoever looks after ORBIT.";
    }

    // Next to SAMSync, health and history come from ORBIT's own tables, by account (db/060), under each account's name today. legacy holds the saved work's
    // own copy, which is written back as it was, untouched, for one release: the way back. Null on a PC, or before db/060 has run
    // Keys are "data.<store>" for data's, otherwise the saved work's own. Review packs come from shared.document_snapshots, team colours from their own
    // orbit.configurations row, and next to SAMSync people aren't kept here at all: they're who SAMSync says, each time they come in (F4)
    Dictionary<string, object> legacy;
    Dictionary<string, object> newsSeen;   // What's New, by SAMSync person: shared.user_preferences
    static readonly string[] Owns = { "health", "rules", "logos", "service", "looks" };
    void Overlay()
    {
        legacy = null; newsSeen = null;
        var owned = work is IOwnedTables ? ((IOwnedTables)work).ReadOwned() : null;
        if (owned == null) return;
        var data = (Dictionary<string, object>)db["data"]; object v;
        legacy = new Dictionary<string, object>();
        Action<Dictionary<string, object>, string, string, object> take = (into, key, said, now) => { object was; legacy[said] = into.TryGetValue(key, out was) ? was : null; into[key] = now; };
        take(db, "history", "history", owned["history"]);
        foreach (var k in Owns) if (owned.TryGetValue(k, out v)) take(data, k, "data." + k, v);
        if (owned.TryGetValue("packs", out v))
        {
            // A customer with none filed there keeps the saved work's: packs from before, or ones that couldn't be filed
            var full = Bag(db, "packs").Where(x => !((Dictionary<string, object>)v).ContainsKey(x.Key)).Concat((Dictionary<string, object>)v)
                .ToDictionary(x => x.Key, x => (object)Json.List(x.Value).Take(KeepPacks).ToList());
            take(db, "packs", "packs", full); take(data, "packs", "data.packs", full.ToDictionary(x => x.Key, x => (object)((List<Dictionary<string, object>>)x.Value).Select(ReviewPack.Short).ToList()));
        }
        if (Console) legacy["people"] = Json.Read(Json.Write(db["people"]));
        newsSeen = owned.TryGetValue("news", out v) ? (Dictionary<string, object>)v : null;
    }
    // What's saved: everything, with the saved work's own copies put back as they were
    Dictionary<string, object> AsSaved()
    {
        var saved = new Dictionary<string, object>(db); var data = new Dictionary<string, object>((Dictionary<string, object>)db["data"]); saved["data"] = data;
        foreach (var x in legacy)
        {
            var into = x.Key.StartsWith("data.", StringComparison.Ordinal) ? data : saved; string key = x.Key.StartsWith("data.", StringComparison.Ordinal) ? x.Key.Substring(5) : x.Key;
            into.Remove(key); if (x.Value != null) into[key] = x.Value;
        }
        return saved;
    }

    // Saves everything. true when the shared work changed, so everyone's page fetches it. false for sign-ins and people
    void Commit(bool dataChanged)
    {
        if (dataChanged) db["rev"] = Rev + 1;
        try { work.Write(Json.Write(legacy == null ? db : AsSaved()), done); done.Clear(); }
        catch (Exception e)
        {
            done.Clear(); Load();   // forget the change that couldn't be saved, so the screen and what's saved agree
            if (e is SavedElsewhere) throw new Refused("again", "Somebody else saved at the same moment. Try that again.");
            if (e is NotShared) throw new Refused("shared", e.Message);
            throw new Refused("disk", "ORBIT couldn't save that. Try again, and if it keeps happening, tell whoever looks after ORBIT.");
        }
    }
    // Adds a line to the log. Never put a key, a password or what was typed in it
    void Log(Dictionary<string, object> who, string action, string what, string customer = null)
    {
        if (work.KeepsLog) { done.Add(new Done { Who = Str(who, "msId"), Name = Str(who, "name"), Action = action, What = what, Customer = customer }); return; }
        var l = (ArrayList)db["log"];
        l.Add(new Dictionary<string, object> { { "at", Now() }, { "by", Str(who, "name") }, { "what", what } });
        if (l.Count > MaxLog) l.RemoveRange(0, l.Count - MaxLog);
    }

    // ------------------------------------------------------------ small helpers
    ArrayList PeopleRaw { get { return (ArrayList)db["people"]; } }
    PeopleList People { get { return new PeopleList(PeopleRaw); } }
    int Rev { get { return Convert.ToInt32(db["rev"]); } }
    Dictionary<string, object> Find(string id) { var p = People.FirstOrDefault(x => Str(x, "id") == id); if (p == null) throw new Refused("bad", "That person isn't in ORBIT any more."); return p; }
    void SignOut(string personId, string except) { foreach (var k in sessions.Where(s => s.Value.PersonId == personId && s.Key != except).Select(s => s.Key).ToList()) sessions.Remove(k); }
    static string Now() { return DateTime.UtcNow.ToString("o"); }

    // What the pages are told. The hash, salt and lock details never leave this file
    Dictionary<string, object> Me(Dictionary<string, object> p)
    {
        var d = new Dictionary<string, object>();
        foreach (var k in new[] { "id", "name", "user", "home", "areas", "admin" }) d[k] = p[k];
        d["view"] = Bool(p, "view"); d["support"] = Bool(p, "support"); d["console"] = Console && Bool(p, "admin") ? AdminSite : ""; d["samsync"] = Console ? SamSyncSite : "";   // for the switcher on the logo: ORBIT and SAMSync, and the admin console for admins
        d["raise"] = Cases != null || NotSent != null;   // can cases be raised here at all?
        d["notSent"] = Cases == null && NotSent != null;   // raising only saves the request for review
        d["journey"] = Calls != null;   // can calls be booked and written up here at all?
        d["newsSeen"] = Str(p, "newsSeen");   // What's New: the newest update they've seen
        return d;
    }
    Dictionary<string, object> Public(Dictionary<string, object> p)
    {
        var d = Me(p);
        d["active"] = Bool(p, "active"); d["waiting"] = Bool(p, "mustChange") || (Outside && Str(p, "lastIn") == ""); d["expired"] = Bool(p, "mustChange") && Date(p, "tempUntil") < DateTime.UtcNow;
        d["lastIn"] = Str(p, "lastIn");
        return d;
    }
    // Reading a value that might be missing or the wrong kind: you get "", false, 0 or an empty list, never an error
    static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is string ? (string)v : ""; }
    static bool Bool(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is bool && (bool)v; }
    static int Num(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is int ? (int)v : 0; }
    static List<string> List(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is IEnumerable && !(v is string) ? ((IEnumerable)v).OfType<string>().ToList() : new List<string>(); }
    static DateTime Date(Dictionary<string, object> d, string k)
    {
        DateTime t;
        return DateTime.TryParse(Str(d, k), null, System.Globalization.DateTimeStyles.RoundtripKind, out t) ? t : DateTime.MinValue;
    }

    // Lets the saved list of people be searched like an ordinary one
    class PeopleList : IEnumerable<Dictionary<string, object>>
    {
        readonly ArrayList l;
        public PeopleList(ArrayList list) { l = list; }
        public int Count { get { return l.Count; } }
        public void Add(Dictionary<string, object> p) { l.Add(p); }
        public IEnumerator<Dictionary<string, object>> GetEnumerator() { return l.Cast<Dictionary<string, object>>().GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
    }
}
