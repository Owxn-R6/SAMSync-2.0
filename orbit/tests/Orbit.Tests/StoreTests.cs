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

    public static void Run() { People(); Connections(); Morning(); }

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
        Save(rob, "raised", "Y Ltd", With("p1", With("number", "CS1")));
        Check("the same problem cannot be raised twice", Save(pri, "raised", "Y Ltd", With("p1", With("number", "CS2"))).Code == "taken");
        Save(pri, "raised", "Y Ltd", With("p2", With("number", "CS3"))); r = Sync(rob);
        Check("a second problem keeps the first", r.Text("data", "raised", "Y Ltd", "p1", "number") == "CS1" && r.Text("data", "raised", "Y Ltd", "p2", "number") == "CS3");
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
        readAt("2027-03-29 05:00"); Check("7am UK in summer time", readAt("2027-03-29 05:59") == 0 && readAt("2027-03-29 06:00") == 9);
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
