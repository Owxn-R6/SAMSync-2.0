// ORBIT's accounts and saving service (12 Dec 2026)
// One request in (JSON text), one answer out (JSON text). Orbit.exe runs it inside itself, so nothing listens on the network.
// In Azure, Orbit.Web runs it and the same requests go over HTTPS, saved in the PostgreSQL database shared with SAMSync (SavedWork.cs).
//
// The rules that matter are checked HERE, never only in the page: a hidden button is not protection.
//  - Passwords are never stored. Only a salted PBKDF2-SHA256 hash is kept, so nobody (admins included) can read one back.
//  - 5 wrong tries locks that username for 5 minutes.
//  - New and reset accounts get a one-time password that must be changed at first sign-in, and runs out after 7 days.
//  - A customer's key is locked by whatever IKeyLocker ORBIT is given (Windows on a PC, Key Vault in Azure) and is never sent back to a page.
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
//    conns           each customer's Snow Atlas connection, with its key locked. Admins see these, without the key
//    history         each customer's daily score, for the trend
//    log             who changed what, the latest 2,000 lines. In the shared database the log is shared.audit_log instead
//    morning, seeded how the last daily reading went, and whether the demo connections have been added
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Locks and unlocks customer keys. The desktop app uses Windows (WindowsKeyLocker.cs), and Azure uses Key Vault (KeyVaultLocker.cs)
public interface IKeyLocker { string Lock(string secret); string Unlock(string locked); }

// Who Microsoft or SAMSync says is asking. Id never changes for a person, even if their email does
// Role and Team: what the admin console says, with SAMSync only
public class Visitor { public string Id, Email, Name, Role, Team; }

public class OrbitStore
{
    // Throw this to say no. The page shows msg to the person, and uses code to decide what to do (signin signs them out; region, tenant, client and secret point at that box)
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
        { "align", new[] { "Consultant", "aligned consultant" } }, { "rules", new[] { "HealthTarget", "health target" } }, { "logos", new[] { "Logo", "logo" } }, { "raised", new[] { "Case", "cases" } }, { "looks", new[] { "TeamColours", "colours" } } };
    // What can be saved, each filed by customer name, except looks. WHO MAY SAVE EACH ONE is decided in SaveEntry below.
    //   cust   customers added in ORBIT (admins)           plats  a sample customer's platforms (admins)     am     account manager (anyone)
    //   svc    their Softcat services and contacts (anyone) align  their aligned consultant (SAM Technical)   rules  their own health target (SAM Technical)
    //   logos  their logo (anyone)                          raised cases raised in ServiceNow, one per problem (SAM Technical, and only through case.raise: see RaiseCase)
    //   looks  a team's colours and how its light moves, filed by the team's k (admins)
    // TO ADD ONE: put its name here, its rules in SaveEntry, a fill(...) in hydrate in shared/saving.js, and a test in StoreTests.cs
    static readonly string[] Stores = { "cust", "plats", "am", "svc", "align", "rules", "logos", "raised", "looks" };
    // Rounds: how slow checking a password is, on purpose, so stolen hashes take too long to guess. It can go up: it's saved with each password, so old ones still work.
    // MaxValue: the biggest single save, 600 KB, which leaves room for a logo
    const int Rounds = 600000, MaxTries = 5, MinPassword = 10, MaxValue = 600 * 1024, MaxLog = 2000;
    static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5), SessionFor = TimeSpan.FromHours(12), TempFor = TimeSpan.FromDays(7);

    readonly ISavedWork work;
    // Only one request changes the saved data at a time. Anything touching db or sessions has to be inside lock (gate). Never wait for Snow Atlas inside it, or everybody waits
    readonly object gate = new object();
    readonly Dictionary<string, Session> sessions = new Dictionary<string, Session>();
    readonly Dictionary<string, Miss> strangers = new Dictionary<string, Miss>();   // wrong tries on usernames that don't exist
    // The whole saved file, in memory. Always change it and then Commit: nothing is really saved until that works
    Dictionary<string, object> db;
    readonly Func<Dictionary<string, object>, string> engine;   // tests or reads one customer's Snow Atlas (OrbitEngine.cs)
    readonly Dictionary<string, object>[] samples;              // the made-up customers' connections, added once so the demo starts connected
    readonly HashSet<string> checking = new HashSet<string>();
    // Where each region lives. A page can only name one of these, so a key can never be sent anywhere else
    static readonly string[] Regions = { "westeurope", "uksouth", "eastus2", "australiasoutheast" };
    const string DemoRegion = "demo", DemoUrl = MadeUpAtlas.Address;
    // This copy is for made-up data. Turning this on is a deliberate change, after Softcat's security sign-off
    // CAREFUL: also check who can reach this copy, where its data file is, and that the made-up customers have been taken out
    const bool RealConnections = false;
    string broken;   // set when the saved file can't be read: ORBIT then refuses to start afresh over the top of it

    readonly IKeyLocker locker;
    readonly string outside;      // who signs people in, in Azure: "microsoft" or "samsync". Null on a PC, where ORBIT does it itself
    bool Outside { get { return outside != null; } }
    bool Console { get { return outside == "samsync"; } }   // people are managed in the admin console, not here
    public string AdminSite = "";   // where that is, for admins' menu
    public ServiceNow Cases;   // where cases are raised (ServiceNow.cs). Null when ORBIT has nowhere to raise them, and the pages then hide the buttons
    public string SamSyncSite = "";   // where SAMSync is, for the switcher on the logo (everybody next to SAMSync)
    public ISamSyncFeed SamSync;   // SAMSync's customers (SamSyncFeed.cs). Null on a PC
    // Issue #91 (Owen, 17 Dec 2026): next to SAMSync, Snow Atlas is connected in the admin console and the connector platform stores each reading,
    // which ORBIT scores (TakeStored). ORBIT then doesn't read Snow Atlas itself: no saved keys, no morning reading, no Read now. False on a PC
    public bool StoredReadingsOnly;
    const string StoredSay = "Snow Atlas is connected in the admin console now, under Connections. ORBIT scores each reading it stores.";
    // Adds SAMSync's customers to an answer, unless the page already has this read (srev is the v it last got)
    void SamSyncTo(Dictionary<string, object> q, Dictionary<string, object> a)
    {
        var s = SamSync == null ? null : SamSync.Latest; object v;
        if (s != null && s.TryGetValue("v", out v) && !(v is int && (int)v == Num(q, "srev"))) a["samsync"] = s;
    }
    readonly List<Done> done = new List<Done>();   // log lines waiting for the next Commit, when the log is kept outside the saved file
    readonly string firstAdmin;   // the email allowed to set a new ORBIT up in Azure. Otherwise it would be whoever found the address first
    // folder: where the saved file goes. engine, samplesFile and locker can be left out in tests that don't need them
    public OrbitStore(string folder, Func<Dictionary<string, object>, string> engine = null, string samplesFile = null, IKeyLocker locker = null, string outside = null, string firstAdmin = null)
        : this(new FileWork(folder), engine, samplesFile, locker, outside, firstAdmin) { }

    public OrbitStore(ISavedWork work, Func<Dictionary<string, object>, string> engine = null, string samplesFile = null, IKeyLocker locker = null, string outside = null, string firstAdmin = null)
    {
        this.engine = engine; this.locker = locker; this.outside = outside; this.work = work; this.firstAdmin = (firstAdmin ?? "").Trim().ToLowerInvariant();
        samples = new Dictionary<string, object>[0];
        if (samplesFile != null && File.Exists(samplesFile))
        {
            var s = (Dictionary<string, object>)Json.Read(File.ReadAllText(samplesFile, Encoding.UTF8));
            samples = ((IEnumerable)s["customers"]).Cast<Dictionary<string, object>>().ToArray();
        }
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
            if (op == "conn.test" || op == "conn.check") Check(op == "conn.test", q, answer, visitor);   // slow, so it mustn't hold everybody else up
            else if (op == "case.raise") RaiseCase(q, answer, visitor);   // waits for ServiceNow, so the same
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
            if (Num(q, "rev") != Rev) a["data"] = db["data"];
            SamSyncTo(q, a);
            return;
        }
        if (op == "save") { SaveEntry(me, q, a); return; }
        if (op == "pack.save") { SavePack(me, q, a); return; }
        if (op == "pack.open") { OpenPack(q, a); return; }
        // One customer's score for each day ORBIT has one, oldest first, for How it got here on their page. Not sent with everything else, because it's long and rarely looked at.
        // Anyone signed in may look, as they can see today's score anyway
        if (op == "history") { a["days"] = Json.List(Bag(db, "history"), Str(q, "key")); return; }
        // What's New on the Briefing: the newest update this person has seen (an id from whats-new.js), so newer ones show as New on any computer.
        // Only about themselves, so look-only accounts can do it too. Ids are a date then a short name: 2026-12-15-switcher
        if (op == "news.seen")
        {
            string seen = Str(q, "seen");
            if (!Regex.IsMatch(seen, @"\A\d{4}-\d{2}-\d{2}(-[a-z0-9]+){0,6}\z") || seen.Length > 60) throw new Refused("bad", "That request wasn't understood.");
            if (string.CompareOrdinal(seen, Str(me, "newsSeen")) > 0) { me["newsSeen"] = seen; Commit(false); }   // never goes backwards, so an old tab can't undo it
            a["me"] = Me(me); return;
        }

        if (!Bool(me, "admin")) throw new Refused("denied", "Only an ORBIT admin can do that.");
        if (Console && (op == "people" || op == "person" || op == "active")) throw new Refused("denied", "People are managed in the admin console, for SAMSync and ORBIT together.");
        if (op == "people") { a["people"] = People.Select(Public).ToList(); return; }
        if (op == "person") { SavePerson(me, q, a); return; }
        if (op == "reset") { Reset(me, q, a); return; }
        if (op == "active") { SetActive(me, q, a); return; }
        if (op == "conns") { Seed(); a["conns"] = Conns.ToDictionary(c => c.Key, c => (object)Shown(c.Key, (Dictionary<string, object>)c.Value)); a["demo"] = !RealConnections; a["morning"] = Bag(db, "morning"); a["stored"] = StoredReadingsOnly; return; }
        if (op == "conn.save") { SaveConn(me, q, a); return; }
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

    string Whose { get { return outside == "samsync" ? "SAMSync" : "Microsoft"; } }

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
                Log(p, "OrbitFirstOpened", "Opened ORBIT for the first time");
            }
            p["msId"] = v.Id; Follow(p, v);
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

    // WHAT A ROLE AND TEAM IN THE ADMIN CONSOLE MEAN HERE. Change these with Rob and Owen's agreement, and add a test
    //   Admin      ORBIT admin            ReadOnly, or a role ORBIT doesn't know   can look at everything and change nothing
    //   the rest   everyday work          team   their home team. Everybody can look at every team's pages
    static void Follow(Dictionary<string, object> p, Visitor v)
    {
        string role = v.Role ?? "", team = Regex.Replace((v.Team ?? "").ToLowerInvariant(), "[^a-z]", ""), home, name = Regex.Replace((v.Name ?? "").Trim(), @"\s+", " "), email = (v.Email ?? "").Trim().ToLowerInvariant();
        if (team.EndsWith("team")) team = team.Substring(0, team.Length - 4);
        p["name"] = name == "" ? email : name.Length > 60 ? name.Substring(0, 60) : name; p["user"] = email;
        p["home"] = TeamNames.TryGetValue(team, out home) ? home : ""; p["areas"] = Teams.ToList(); p["active"] = true;
        p["admin"] = role == "Admin"; p["view"] = !new[] { "Admin", "Lead", "Consultant", "Support", "CJT" }.Contains(role);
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
        if (!Bool(p, "mustChange")) { a["rev"] = Rev; a["data"] = db["data"]; SamSyncTo(new Dictionary<string, object>(), a); }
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
        a["me"] = Me(me); a["rev"] = Rev; a["data"] = db["data"]; SamSyncTo(new Dictionary<string, object>(), a);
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
        // WHO MAY SAVE WHAT. Anyone signed in can save the ones not named here. Change these with Rob or Owen's agreement, and add a test
        bool admin = Bool(me, "admin"), tech = Str(me, "home") == "tech";
        if ((store == "cust" || store == "plats") && !admin) throw new Refused("denied", "Only an ORBIT admin can change customers and their connections.");
        if (store == "looks" && !admin) throw new Refused("denied", "Only an ORBIT admin can change the team colours.");
        if ((store == "align" || store == "rules") && !admin && !tech) throw new Refused("denied", "Only SAM Technical can change that.");
        // A page can never say a case exists: only ServiceNow's own answer is kept (RaiseCase)
        if (store == "raised") throw new Refused("denied", "Cases are raised in ServiceNow, so they can't be changed here.");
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
        }
        int before = Rev;
        var data = (Dictionary<string, object>)db["data"];
        // was: what the page thinks it's replacing. If somebody else has changed it since, stop rather than undo theirs
        object was, now; Bag(data, store).TryGetValue(key, out now);
        if (q.TryGetValue("was", out was) && !Same(was, now)) throw new Refused("again", "Somebody else changed that first. Have another look, then try again.");
        if (store == "cust" && value == null) { foreach (var s in Stores.Where(x => x != "looks")) Bag(data, s).Remove(key); Bag(data, "packs").Remove(key); Bag(db, "packs").Remove(key); }   // removing a customer takes everything saved about them too
        else if (value == null) Bag(data, store).Remove(key);
        else Bag(data, store)[key] = value;
        // Their own target or window changed: their score changes with it, here and in SAMSync
        if (store == "rules") { var h = Json.Dict(Bag(data, "health"), key); if (h != null) Bag(data, "health")[key] = TechHealth.Rescore(h, Json.Dict(Bag(data, "rules"), key)); }
        // Snow Atlas taken off a customer, or the customer removed: their key and health go too
        object plats = store == "plats" ? value : store == "cust" && value != null ? (((Dictionary<string, object>)value).ContainsKey("plats") ? ((Dictionary<string, object>)value)["plats"] : null) : null;
        if ((store == "cust" || store == "plats") && !(plats is IList && ((IList)plats).OfType<string>().Contains("Snow Atlas")) && !(store == "plats" && value == null))
        {
            if (Conns.Remove(key)) Log(me, "KeyDeleted", "Deleted the Snow Atlas key for " + key, key);
            Bag(data, "health").Remove(key); Bag(db, "history").Remove(key);
        }
        string[] said = Said[store];
        if (store == "cust" && value == null) Log(me, "CustomerRemoved", "Removed " + key + " and everything saved about them", key);
        else if (store == "looks") Log(me, said[0] + (value == null ? "Cleared" : "Saved"), (value == null ? "Put back the colours for " : "Changed the colours for ") + TeamSays[key]);   // no customer: it isn't about one
        else Log(me, said[0] + (value == null ? "Cleared" : "Saved"), (value == null ? "Cleared" : "Saved") + " the " + said[1] + " for " + key, key);
        Commit(true);
        // The version before and after, so the page can tell whether somebody else saved in between
        a["before"] = before; a["rev"] = Rev;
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

    // ------------------------------------------------------------ cases (ServiceNow.cs)
    // One open case per problem. ORBIT raises it, follows it until it closes, then uses the next reading to see whether the problem has really gone (Rob, 18 Dec 2026).
    // data.raised[customer][problem key]: number, id (ServiceNow's), title, state, priority, assignedTo, contact, group, raisedAt, by, updatedAt, url, closedAt ("" while it's open),
    //   check  once it's closed: waiting (no reading since), fixed, or still (the problem is still there). "" for our own servers' cases, which have no reading
    //   gone   true while it's open but the problem isn't there any more, so somebody can close it
    //   before the numbers of earlier cases for the same problem
    // A shared server's case is filed under site:<name>, problem duj, on Softcat's own account
    // KEEP IN STEP: GROUPS and the priorities in openRaise, and raisedHolds, all in raise-case.js
    static readonly string[] CaseGroups = { "SAM Technical", "SAM Intelligence" }, Priorities = { "1 - Critical", "2 - High", "3 - Moderate", "4 - Low" };
    static readonly TimeSpan WaitForReading = TimeSpan.FromDays(2);   // after this long with no reading, the problem can be raised again anyway
    readonly HashSet<string> raising = new HashSet<string>();
    bool following;

    // Does this case stop another being raised for the same problem? Ones with no ID were made up by the prototype, before ORBIT could raise any
    static bool Holds(Dictionary<string, object> c, DateTime utc) { return Str(c, "id") != "" && (Str(c, "closedAt") == "" || (Str(c, "check") == "waiting" && Date(c, "closedAt") > utc - WaitForReading)); }

    void RaiseCase(Dictionary<string, object> q, Dictionary<string, object> a, Visitor visitor)
    {
        string key = Str(q, "key"), issue = Str(q, "issue"), mine = key + "\n" + issue; bool site = key.StartsWith("site:", StringComparison.Ordinal);
        NewCase n; Dictionary<string, object> me;
        lock (gate)
        {
            // The same checks as Run, because this doesn't go through it. KEEP IN STEP with Run
            if (broken != null) throw new Refused("broken", broken);
            me = Who(Str(q, "token"), visitor);
            if (Bool(me, "mustChange")) throw new Refused("change", "Choose your own password first.");
            if (Bool(me, "view")) throw new Refused("denied", "Your account can look but not change anything.");
            if (Str(me, "home") != "tech") throw new Refused("denied", "Only SAM Technical can raise cases.");
            if (Cases == null) throw new Refused("denied", "ORBIT can't raise ServiceNow cases yet. Softcat has to let it first.");
            if (key.Trim() == "" || key.Length > 200 || issue.Length > 200 || issue.Any(char.IsControl) || (site ? issue != "duj" : !Regex.IsMatch(issue, @"\A(extender|extender-release|connector|agents|coverage|arriving|housekeeping)\|\S"))) throw new Refused("bad", "That request wasn't understood.");
            n = new NewCase { Issue = issue, Title = Words(q, "title", 160, false), Priority = Str(q, "priority"), Category = Words(q, "kind", 80, false), Group = Str(q, "group"), AssignedTo = Words(q, "assign", 80, false), Contact = Words(q, "contact", 120, false), Message = Words(q, "msg", 4000, true), Notes = Words(q, "notes", 8000, true) };
            if (n.Title == "") throw new Refused("bad", "Give the case a subject.");
            if (n.Message == "" && !site) throw new Refused("bad", "Write a message to the customer.");
            if (!Priorities.Contains(n.Priority) || !CaseGroups.Contains(n.Group)) throw new Refused("bad", "That request wasn't understood.");
            var had = Json.Dict(Json.Dict(Bag(Data, "raised"), key), issue);
            if (had != null && Holds(had, DateTime.UtcNow)) throw new Refused("taken", Str(had, "closedAt") == "" ? "Somebody has already raised that one." : Str(had, "number") + " has just closed. ORBIT checks whether it worked at the next reading.");
            var health = Json.Dict(Bag(Data, "health"), key);
            if (!site && health != null && Problem(health, Json.Dict(Bag(Data, "rules"), key), issue) == false) throw new Refused("gone", "That problem has gone since you opened this. Refresh the page.");
            // The account comes from what's saved, never from the page
            string account = Str(Json.Dict(Json.Dict(Bag(Data, "cust"), key), "sn") ?? new Dictionary<string, object>(), "sys");
            if (Cases.IsPractice != null && account == "") account = site ? Cases.IsPractice.OurAccount : Cases.IsPractice.AccountFor(key);
            if (account == "") throw new Refused("account", "ORBIT doesn't know this customer's ServiceNow account. Add it in Sources first.");
            n.Account = account;
            if (!raising.Add(mine)) throw new Refused("taken", "Somebody is raising that one right now.");
        }
        try
        {
            SnCase got; bool linked;
            // Looks first. If an earlier try got through but its answer was lost, or somebody raised it by hand, that case is used instead of making another
            try { got = Cases.Find(n.Account, issue); linked = got != null; if (!linked) got = Cases.Raise(n); }
            catch (ServiceNowException e) { throw new Refused("servicenow", e.Message); }
            lock (gate)
            {
                int before = Rev; var raised = Bag(Data, "raised"); var old = Json.Dict(Json.Dict(raised, key), issue);
                var c = new Dictionary<string, object> { { "number", got.Number }, { "id", got.Id }, { "title", n.Title }, { "priority", n.Priority }, { "contact", n.Contact }, { "group", n.Group }, { "issue", issue }, { "raisedAt", Now() }, { "by", Str(me, "name") }, { "closedAt", "" }, { "check", "" } };
                Copy(got, c);
                if (old != null && Str(old, "id") != "" && Str(old, "id") != got.Id) c["before"] = List(old, "before").Concat(new[] { Str(old, "number") }).Reverse().Take(5).Reverse().ToList();
                Bag(raised, key)[issue] = c;
                Log(me, "CaseRaised", (linked ? "Linked " : "Raised ") + got.Number + " for " + key, key);
                Commit(true);
                a["before"] = before; a["rev"] = Rev; a["case"] = c; a["linked"] = linked; a["practice"] = Cases.IsPractice != null;
            }
        }
        finally { lock (gate) raising.Remove(mine); }
    }
    Dictionary<string, object> Data { get { return (Dictionary<string, object>)db["data"]; } }
    static void Copy(SnCase from, Dictionary<string, object> c) { c["state"] = from.State; c["assignedTo"] = from.AssignedTo; c["updatedAt"] = from.Updated; c["url"] = from.Url; }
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
        string kind = issue.Split('|')[0], part = kind == "connector" ? "connectors" : kind == "agents" ? "agents" : kind.StartsWith("extender", StringComparison.Ordinal) ? "extenders" : kind == "arriving" ? "arriving" : "coverage";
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
        var today = all.FirstOrDefault(p => string.CompareOrdinal(Str(p, "at"), 0, now, 0, 10) == 0);
        // Who made it and when are ORBIT's to say, never the page's
        pack["id"] = today == null ? Guid.NewGuid().ToString() : Str(today, "id"); pack["version"] = today == null ? 1 : Num(today, "version") + 1; pack["at"] = now; pack["by"] = Str(me, "name");
        all.Remove(today); all.Insert(0, pack); all = all.Take(KeepPacks).ToList();
        int before = Rev; var brief = all.Select(ReviewPack.Short).ToList();
        Bag(db, "packs")[key] = all; Bag((Dictionary<string, object>)db["data"], "packs")[key] = brief;
        Log(me, "PackSaved", "Saved a review pack for " + key, key);
        Paper paper = null;
        if (work.KeepsLog) done[done.Count - 1].Paper = paper = new Paper { Id = Guid.Parse(Str(pack, "id")), Version = Num(pack, "version"), Title = key + ": technical health review", Html = ReviewPack.Page(key, pack), Data = Json.Write(pack) };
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

    // ------------------------------------------------------------ customer connections (admins only)
    Dictionary<string, object> Conns { get { return Bag(db, "conns"); } }

    // SAMPLE: the made-up customers' connections, added the first time only. They come from demo/customers.demo.json: leave that file out of a real copy
    void Seed()
    {
        if (samples.Length == 0 || Bool(db, "seeded")) return;
        foreach (var s in samples)
        {
            string name = Str(s, "name");
            if (Conns.ContainsKey(name)) continue;
            Conns[name] = new Dictionary<string, object> { { "region", DemoRegion }, { "tenant", Str(s, "tenantId") }, { "client", Str(s, "clientId") }, { "key", Lock(MadeUpAtlas.KeyFor(Str(s, "clientId"))) }, { "state", "ok" }, { "msg", "" }, { "ver", Hex(Random(8)) } };
        }
        db["seeded"] = true;
        Commit(false);
    }

    // What a page may know about a connection: everything except the key itself
    Dictionary<string, object> Shown(string name, Dictionary<string, object> c)
    {
        var d = new Dictionary<string, object>();
        foreach (var k in new[] { "region", "tenant", "client", "msg", "checkedAt" }) d[k] = Str(c, k);
        d["state"] = checking.Contains(name) ? "checking" : Str(c, "state"); d["hasKey"] = Str(c, "key") != "";
        object steps; if (c.TryGetValue("steps", out steps)) d["steps"] = steps;
        return d;
    }

    // Checks the typed details. A blank key means "use the one already saved"
    Dictionary<string, object> Details(string name, Dictionary<string, object> q, out string secret)
    {
        string region = Str(q, "region"), tenant = Str(q, "tenant").Trim(), client = Str(q, "client").Trim();
        secret = Str(q, "secret").Trim();
        if (region != DemoRegion && !Regions.Contains(region)) throw new Refused("region", "Choose the region.");
        if (region != DemoRegion && !RealConnections) throw new Refused("region", "This copy of ORBIT only connects to the made-up Snow Atlas. Real ones are switched on after the security sign-off.");
        if (!Regex.IsMatch(tenant, @"\A[A-Za-z0-9._-]{2,100}\z")) throw new Refused("tenant", tenant == "" ? "Fill in the tenant ID." : "That tenant ID has characters it shouldn't.");
        if (client.Length < 2 || client.Length > 200 || client.Any(char.IsControl)) throw new Refused("client", "Fill in the client ID.");
        if (secret.Length > 2000) throw new Refused("secret", "That client secret is too long.");
        if (secret == "")
        {
            object had; string key = name != "" && Conns.TryGetValue(name, out had) ? Str((Dictionary<string, object>)had, "key") : "";
            if (key == "") throw new Refused("secret", "Paste the client secret.");
            // Nothing typed, so the saved key is used with whatever region and tenant are on screen. Only admins reach this, and only the addresses above can be chosen
            secret = Unlock(key);
        }
        return new Dictionary<string, object> { { "region", region }, { "tenant", tenant }, { "client", client } };
    }

    void SaveConn(Dictionary<string, object> me, Dictionary<string, object> q, Dictionary<string, object> a)
    {
        if (StoredReadingsOnly) throw new Refused("stored", StoredSay);
        string name = Str(q, "name"), secret;
        if (name.Trim() == "" || name.Length > 200) throw new Refused("bad", "That request wasn't understood.");
        Seed();
        var c = Details(name, q, out secret);
        // ver changes with every save. Read uses it to notice that the details changed while it was busy
        c["key"] = Lock(secret); c["state"] = "new"; c["msg"] = ""; c["by"] = Str(me, "name"); c["ver"] = Hex(Random(8));
        Conns[name] = c;
        Log(me, "ConnectionSaved", "Saved the Snow Atlas connection for " + name + (Str(q, "secret").Trim() == "" ? "" : ", with a new key"), name);
        Commit(false);
        a["conn"] = Shown(name, c);
    }

    // Test = try the details on screen and change nothing. Check = use the saved ones, then keep the result and the customer's health
    void Check(bool test, Dictionary<string, object> q, Dictionary<string, object> a, Visitor visitor)
    {
        string name = Str(q, "name"), secret = "";
        Dictionary<string, object> c = null, me;
        // The same checks as Run, because this one doesn't go through it. KEEP IN STEP with Run
        lock (gate)
        {
            if (broken != null) throw new Refused("broken", broken);
            me = Who(Str(q, "token"), visitor);
            if (Bool(me, "mustChange")) throw new Refused("change", "Choose your own password first.");
            if (!Bool(me, "admin")) throw new Refused("denied", "Only an ORBIT admin can do that.");
            if (StoredReadingsOnly) throw new Refused("stored", StoredSay);
            if (engine == null) throw new Refused("engine", "ORBIT's engine isn't installed here.");
            Seed();
            if (test) c = Details(name, q, out secret);
        }
        if (test) Result(Ask(true, name, c, secret), a); else Read(name, DateTime.UtcNow, a, me);
    }

    // Reads one saved connection, then keeps the result and shares the customer's health. Used by "Read now" and by the morning reading
    // me: who pressed it, for the log. Null in the morning, which has a line of its own
    void Read(string name, DateTime when, Dictionary<string, object> a, Dictionary<string, object> me = null)
    {
        string secret, ver;
        Dictionary<string, object> c;
        // Take what's needed, then let go of the lock: reading Snow Atlas takes seconds
        lock (gate)
        {
            object had;
            if (!Conns.TryGetValue(name, out had)) throw new Refused("bad", "Nothing is saved for that customer yet.");
            c = (Dictionary<string, object>)had; ver = Str(c, "ver"); secret = Unlock(Str(c, "key"));
            if (!RealConnections && Str(c, "region") != DemoRegion) throw new Refused("region", "This copy of ORBIT only connects to the made-up Snow Atlas.");
            if (!checking.Add(name)) throw new Refused("busy", "ORBIT is already checking that one.");
        }
        Dictionary<string, object> r;
        try { r = Ask(false, name, c, secret); }
        finally { lock (gate) checking.Remove(name); }
        Result(r, a);
        var steps = (List<Dictionary<string, object>>)a["steps"];
        string state = (string)a["state"], msg = (string)a["msg"];

        lock (gate)
        {
            object now;
            // Changed or removed while ORBIT was reading: this answer is about the old details, so drop it
            if (!Conns.TryGetValue(name, out now) || Str((Dictionary<string, object>)now, "ver") != ver) throw new Refused("changed", "The connection changed while ORBIT was checking it.");
            c = (Dictionary<string, object>)now;
            c["tries"] = Date(c, "triedAt") < LastSeven(when) ? 1 : Num(c, "tries") + 1; c["triedAt"] = when.ToString("o");
            c["again"] = r == null || (steps.Count > 0 && Str(steps[0], "text").StartsWith("Couldn't reach"));   // worth another go today; a wrong key isn't
            c["state"] = state; c["msg"] = msg; c["steps"] = steps; c["checkedAt"] = Now();
            object health;
            bool got = r != null && r.TryGetValue("health", out health) && health is Dictionary<string, object>;
            if (got) Keep(name, (Dictionary<string, object>)r["health"], when);   // a failed read keeps the last good one
            if (me != null) Log(me, "ConnectionRead", "Read " + name + "'s Snow Atlas" + (got ? "" : ", but it didn't work"), name);
            Commit(got);
            a["conn"] = Shown(name, c); a["health"] = got;
        }
    }

    // Asks the engine. Null means it couldn't finish
    Dictionary<string, object> Ask(bool test, string name, Dictionary<string, object> c, string secret)
    {
        Dictionary<string, object> r = null;
        bool demo = Str(c, "region") == DemoRegion;
        string json = engine(new Dictionary<string, object> { { "mode", test ? "test" : "check" }, { "name", name == "" ? "New customer" : name }, { "baseUrl", demo ? DemoUrl : "https://" + Str(c, "region") + ".snowsoftware.io" },
            { "tenantId", Str(c, "tenant") }, { "clientId", Str(c, "client") }, { "secret", secret }, { "demo", demo } });
        try { if (json != null) r = Json.Read(json) as Dictionary<string, object>; }
        catch (Exception) { }   // a garbled answer counts as no answer
        return r != null && Str(r, "error") != "" ? null : r;
    }

    // Turns the steps into one answer: ok all fine, part some failed, bad can't connect
    static void Result(Dictionary<string, object> r, Dictionary<string, object> a)
    {
        var steps = r != null && r.ContainsKey("steps") ? ((IEnumerable)r["steps"]).OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
        var wrong = steps.Where(s => Str(s, "state") == "bad").ToList();
        string state = r == null || !Bool(r, "ok") ? "bad" : wrong.Count > 0 ? "part" : "ok";
        string msg = r == null ? "ORBIT couldn't finish the check. Try again." : wrong.Count > 0 ? Str(wrong[0], "name") + ": " + Str(wrong[0], "text") : "";
        a["state"] = state; a["msg"] = msg; a["steps"] = steps;
    }

    // ------------------------------------------------------------ the morning reading
    // Every connected customer is read once a day, at 7am UK time, summer and winter. If ORBIT was closed then, it catches up when it's next opened.
    // Orbit.exe calls this every few minutes; in Azure, Orbit.Web does. One customer at a time, so nobody's Snow Atlas is rushed
    static readonly TimeZoneInfo Uk = Find("Europe/London", "GMT Standard Time");
    static TimeZoneInfo Find(string everywhere, string windows) { TimeZoneInfo z; return TimeZoneInfo.TryFindSystemTimeZoneById(everywhere, out z) ? z : TimeZoneInfo.FindSystemTimeZoneById(windows); }
    const int MorningHour = 7, TriesADay = 3;
    bool reading;

    // The most recent 7am in the UK, in UTC. Uk includes summer time
    static DateTime LastSeven(DateTime utc)
    {
        var uk = TimeZoneInfo.ConvertTimeFromUtc(utc, Uk);
        var seven = uk.Date.AddHours(MorningHour);
        if (uk < seven) seven = seven.AddDays(-1);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(seven, DateTimeKind.Unspecified), Uk);
    }

    // Returns how many customers it read
    public int MorningRead(DateTime utc)
    {
        List<string> due;
        // Who's due: nobody has tried since 7am, or it failed in a way worth trying again, an hour apart and 3 times a day at most
        lock (gate)
        {
            if (StoredReadingsOnly || reading || broken != null || engine == null || People.Count == 0) return 0;
            try { Seed(); } catch (Refused) { return 0; }
            DateTime seven = LastSeven(utc);
            due = Conns.Where(x => { var c = (Dictionary<string, object>)x.Value; DateTime tried = Date(c, "triedAt");
                return tried < seven || (Bool(c, "again") && Num(c, "tries") < TriesADay && tried < utc.AddHours(-1)); }).Select(x => x.Key).OrderBy(x => x).ToList();
            if (due.Count == 0) return 0;
            reading = true;
        }
        int read = 0, failed = 0;
        try
        {
            foreach (string name in due)
            {
                var a = new Dictionary<string, object>();
                try { Read(name, utc, a); if ((string)a["state"] == "bad") failed++; else read++; }
                catch (Refused r)
                {
                    if (r.Code == "busy" || r.Code == "changed" || r.Code == "bad" || r.Code == "broken") continue;
                    failed++;
                    lock (gate)   // its key can't be unlocked, or its address isn't allowed: say so in Sources, and don't keep trying today
                    {
                        object had; if (!Conns.TryGetValue(name, out had)) continue;
                        var c = (Dictionary<string, object>)had; c["state"] = "bad"; c["msg"] = r.Message; c["triedAt"] = utc.ToString("o"); c["again"] = false; c.Remove("steps");
                        try { Commit(false); } catch (Refused) { return read; }
                    }
                }
            }
            lock (gate)
            {
                // Counted across everybody, so a later retry of one or two doesn't hide the rest
                var today = Conns.Values.Cast<Dictionary<string, object>>().Where(c => Date(c, "triedAt") >= LastSeven(utc)).ToList();
                int bad = today.Count(c => Str(c, "state") == "bad");
                db["morning"] = new Dictionary<string, object> { { "at", Now() }, { "read", today.Count - bad }, { "failed", bad } };
                Log(new Dictionary<string, object> { { "name", "ORBIT" } }, "MorningReading", "Morning reading: " + read + " read, " + failed + " couldn't be read");
                try { Commit(false); } catch (Refused) { }
            }
        }
        finally { lock (gate) reading = false; }
        return read;
    }

    // ------------------------------------------------------------ stored readings (issue #91)
    // The connector platform reads each SAMSync customer's Snow Atlas and stores the reading in orbit.platform_checks, with no score (Owen, 16 Dec 2026).
    // ORBIT scores them here, with its own targets, and keeps them as it keeps its own readings: data.health and its history, so the pages,
    // the trend and SAMSync's account screen (db/017) all work as before. A customer ORBIT also reads itself keeps whichever reading is newer.
    // readings: the latest one per customer. score: OrbitEngine.ScoreStored. Returns how many customers got a new score
    public int TakeStored(IList<StoredReading> readings, Func<IDictionary<string, Dictionary<string, object>>, DateTime, Dictionary<string, Dictionary<string, object>>> score, DateTime utc)
    {
        if (readings == null || score == null) return 0;
        // One per customer name: two SAMSync accounts with the same name would otherwise fight over one score
        var latest = readings.Where(r => r != null && !string.IsNullOrWhiteSpace(r.Name) && r.Reading != null)
            .GroupBy(r => r.Name.Trim(), StringComparer.Ordinal).Select(g => g.OrderByDescending(r => r.CheckedAt).First()).ToList();
        if (latest.Count == 0) return 0;
        lock (gate)
        {
            if (broken != null) return 0;
            var taken = Bag(db, "stored");
            var fresh = latest.Where(r => Str(taken, r.Name.Trim()) != r.CheckId).ToList();
            if (fresh.Count == 0) return 0;
            // Everyone's go in, not only the new ones, so agent versions are judged across the whole fleet
            var scores = score(latest.ToDictionary(r => r.Name.Trim(), r => r.Reading, StringComparer.Ordinal), utc);
            var health = Bag((Dictionary<string, object>)db["data"], "health");
            int n = 0;
            foreach (var r in fresh)
            {
                string name = r.Name.Trim(); taken[name] = r.CheckId;
                Dictionary<string, object> h; object had;
                if (scores == null || !scores.TryGetValue(name, out h) || h == null) continue;   // nothing worth scoring: the last good score stays
                if (health.TryGetValue(name, out had) && had is Dictionary<string, object> && Date((Dictionary<string, object>)had, "checkedAt") > r.CheckedAt) continue;
                h["checkedAt"] = r.CheckedAt.ToUniversalTime().ToString("o"); h["from"] = "stored";
                Keep(name, h, r.CheckedAt.ToUniversalTime()); n++;
            }
            Commit(n > 0);
            return n;
        }
    }

    // The only place a new reading's health is saved. The history keeps the reading's own score, so a changed target never looks like a change at the customer.
    // What's shown is scored with the customer's own rules (TechHealth.Rescore)
    void Keep(string name, Dictionary<string, object> health, DateTime when)
    {
        var data = (Dictionary<string, object>)db["data"];
        Trend(name, health, when); Bag(data, "health")[name] = TechHealth.Rescore(health, Json.Dict(Bag(data, "rules"), name));
    }

    // One score per customer per UK day, kept for a year (Rob, 15 Dec 2026). The trend is the change since about a week ago.
    // past.week and past.month are the scores just before this Monday and before the 1st, for SAM Technical's health card and Present (null until history goes back that far)
    public const int HistoryDays = 366;
    void Trend(string name, Dictionary<string, object> health, DateTime when)
    {
        object had, score; var all = Bag(db, "history"); health["trend"] = null; health["past"] = null;
        if (!health.TryGetValue("score", out score) || !(score is int)) return;
        DateTime day = TimeZoneInfo.ConvertTimeFromUtc(when, Uk).Date;
        string today = day.ToString("yyyy-MM-dd");
        var days = (all.TryGetValue(name, out had) ? ((IEnumerable)had).OfType<Dictionary<string, object>>() : new Dictionary<string, object>[0]).Where(d => Str(d, "d") != today).ToList();
        days.Add(new Dictionary<string, object> { { "d", today }, { "s", score } });
        if (days.Count > HistoryDays) days = days.Skip(days.Count - HistoryDays).ToList();
        all[name] = days;
        // The last score saved on or before a day, or null if history starts after it
        Func<DateTime, object> at = d => { string k = d.ToString("yyyy-MM-dd"); var o = days.LastOrDefault(x => string.CompareOrdinal(Str(x, "d"), k) <= 0); return o == null ? null : (object)Num(o, "s"); };
        object week = at(day.AddDays(-6));
        if (week != null) health["trend"] = (int)score - (int)week;
        health["past"] = new Dictionary<string, object> { { "week", at(day.AddDays(-(((int)day.DayOfWeek + 6) % 7) - 1)) }, { "month", at(new DateTime(day.Year, day.Month, 1).AddDays(-1)) } };
    }

    // The only two places a customer's key is locked or unlocked. An unlocked key is never saved, logged or sent back
    string Lock(string secret)
    {
        if (locker == null) throw new Refused("engine", "ORBIT has nowhere safe to keep keys here.");
        try { return locker.Lock(secret); }
        catch (Exception) { throw new Refused("engine", "ORBIT couldn't reach the place it keeps keys, so nothing was saved. Try again."); }
    }
    string Unlock(string key)
    {
        try { return locker.Unlock(key); }
        catch (Exception) { throw new Refused("secret", "ORBIT can't unlock the saved key. Paste the client secret again."); }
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
            return;
        }
        foreach (string text in saved)
        {
            try
            {
                var d = (Dictionary<string, object>)Json.Read(text);
                d["people"] = new ArrayList((ICollection)d["people"]); d["log"] = new ArrayList((ICollection)d["log"]);
                if (!(d["data"] is Dictionary<string, object>)) continue;
                foreach (Dictionary<string, object> p in (ArrayList)d["people"]) if (Str(p, "id") == "") throw new InvalidDataException();
                db = d; return;
            }
            catch (Exception) { }
        }
        broken = "ORBIT can't read its saved information, so it has stopped to keep it safe. Don't delete anything: ask whoever looks after ORBIT.";
    }

    // Saves everything. true when the shared work changed, so everyone's page fetches it. false for sign-ins, people and connections
    void Commit(bool dataChanged)
    {
        if (dataChanged) db["rev"] = Rev + 1;
        try { work.Write(Json.Write(db), done); done.Clear(); }
        catch (Exception e)
        {
            done.Clear(); Load();   // forget the change that couldn't be saved, so the screen and what's saved agree
            if (e is SavedElsewhere) throw new Refused("again", "Somebody else saved at the same moment. Try that again.");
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
        d["view"] = Bool(p, "view"); d["console"] = Console && Bool(p, "admin") ? AdminSite : ""; d["samsync"] = Console ? SamSyncSite : "";   // for the switcher on the logo: ORBIT and SAMSync, and the admin console for admins
        d["raise"] = Cases != null;   // can cases be raised here at all?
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
