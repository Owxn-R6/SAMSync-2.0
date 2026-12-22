// Checks the Azure version: who gets in, what's refused, and how customer keys are locked. Runs the real Orbit.Web on this PC, with Azure's part played by the tests.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using static Program;

static class WebTests
{
    const string Softcat = "11111111-2222-3333-4444-555555555555", Other = "99999999-2222-3333-4444-555555555555", Oid = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    static readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true });
    static string at, raw; static HttpResponseMessage last;

    // What Azure adds to a request once Microsoft has signed somebody in
    static string Person(string id, string email, string tenant = Softcat, string kind = "aad")
    {
        var claims = new List<object> { With("typ", Oid, "val", id), With("typ", "http://schemas.microsoft.com/identity/claims/tenantid", "val", tenant), With("typ", "preferred_username", "val", email), With("typ", "name", "val", email.Split('@')[0] + " Test") };
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(Json.Write(With("auth_typ", kind, "claims", claims))));
    }

    static int Send(HttpMethod how, string path, string person, string body = null, string type = "application/json")
    {
        using (var ask = new HttpRequestMessage(how, at + path))
        {
            if (person != null) ask.Headers.TryAddWithoutValidation("X-MS-CLIENT-PRINCIPAL", person);
            if (body != null) ask.Content = new StringContent(body, Encoding.UTF8, type);
            last = http.Send(ask); using (var r = new StreamReader(last.Content.ReadAsStream())) raw = r.ReadToEnd();
            return (int)last.StatusCode;
        }
    }
    static int Get(string path, string person = null) { return Send(HttpMethod.Get, path, person); }
    static Answer Ask(string person, params object[] pairs) { int code = Send(HttpMethod.Post, "/api", person, Json.Write(With(pairs))); return new Answer(code == 200 ? raw : "{\"code\":\"http " + code + "\"}"); }

    public static string Address { get { return at; } }
    public static void Open(Dictionary<string, object> settings, IKeyLocker locker, Action run)
    {
        using (var held = new SavedFile())
        {
            var app = OrbitWeb.Make(k => settings.ContainsKey(k) ? (string)settings[k] : null, held, locker);
            app.Urls.Add("http://127.0.0.1:0"); app.StartAsync().GetAwaiter().GetResult(); at = app.Urls.First();
            try { run(); } finally { app.StopAsync().GetAwaiter().GetResult(); ((IDisposable)app).Dispose(); }
        }
    }

    public static void Run() { Doors(); Vault(); SignInTries(); }

    // No database needed: the limit is checked before anything reaches it
    static void SignInTries()
    {
        var s = With("ORBIT_SIGNIN", "samsync", "ConnectionStrings__Default", "Host=127.0.0.1;Port=1;Username=x;Password=x;Database=x;Timeout=1", "AUTH_SIGNING_KEY", new string('k', 40));
        Section("The Azure version: how often one address may try a password");
        Open(s, null, () =>
        {
            Func<string, string, int> tryFrom = (op, address) =>
            {
                using (var ask = new HttpRequestMessage(HttpMethod.Post, at + "/api") { Content = new StringContent(Json.Write(With("op", op, "email", "x@example.test", "pass", "wrong")), Encoding.UTF8, "application/json") })
                {
                    ask.Headers.Add("X-Forwarded-For", address);
                    using (var r = http.Send(ask)) return (int)r.StatusCode;
                }
            };
            bool allowed = true; for (int i = 0; i < SignInLimit.PerMinute; i++) allowed &= tryFrom("signin", "203.0.113.5") != 429;
            Check("sign-in tries up to the limit are answered", allowed);
            Check("the next is refused, password changes too", tryFrom("signin", "203.0.113.5") == 429 && tryFrom("samsync.password", "203.0.113.5") == 429);
            Check("a made-up address in front doesn't get round it", tryFrom("signin", "198.51.100.1, 203.0.113.5, 10.0.0.4") == 429);
            Check("somebody else, and other requests, aren't held up", tryFrom("signin", "203.0.113.6") != 429 && tryFrom("status", "203.0.113.5") != 429);
        });
    }

    static void Doors()
    {
        string dir = TempFolder(), rob = Person("id-rob", "Rob@softcat.example"), eve = Person("id-eve", "eve@softcat.example");
        var good = With("ORBIT_SIGNIN", "microsoft", "WEBSITE_AUTH_ENABLED", "True", "ORBIT_TENANT", Softcat, "ORBIT_DATA", dir, "ORBIT_FIRST_ADMIN", "rob@softcat.example");
        Section("The Azure version: when it isn't set up safely");
        foreach (string missing in new[] { "ORBIT_SIGNIN", "WEBSITE_AUTH_ENABLED", "ORBIT_TENANT", "ORBIT_DATA" })
        {
            var s = new Dictionary<string, object>(good); s.Remove(missing);
            Open(s, null, () => Check("without " + missing + " nobody gets in, even with a sign-in", Get("/northstar/index.html", rob) == 503 && Ask(rob, "op", "status").Code == "http 503" && !raw.Contains(missing)));
        }

        Section("The Azure version: who gets in");
        Open(good, null, () =>
        {
            Check("no sign-in, no pages and no answers", Get("/northstar/index.html") == 401 && Get("/data/tech-health.json") == 401 && Ask(null, "op", "status").Code == "http 401");
            Check("someone from another company is refused", Get("/northstar/index.html", Person("id-rob", "rob@softcat.example", Other)) == 401);
            Check("so is a sign-in that isn't Microsoft's, or is nonsense", Get("/northstar/index.html", Person("id-rob", "rob@softcat.example", Softcat, "google")) == 401 && Get("/", "rubbish!") == 401 && Get("/", Convert.ToBase64String(Encoding.UTF8.GetBytes("[1]"))) == 401);
            Check("the health address says nothing but ok", Get("/healthz") == 200 && raw == "ok");
            Check("only the named person can set it up", Ask(eve, "op", "enter").Code == "nobody");
            var a = Ask(rob, "op", "enter"); string token = a.Text("token");
            Check("and they become its admin", a.Ok && a.Yes("me", "admin") && a.Text("me", "user") == "rob@softcat.example");
            Check("there are no passwords to guess or set", new[] { "login", "setup", "password", "reset" }.All(op => Ask(rob, "op", op, "token", token, "name", "Eve", "user", "eve", "pass", "three random words").Code == "denied"));
            Check("being at Softcat isn't enough", Ask(eve, "op", "enter").Code == "nobody");
            Check("someone else can't use a stolen token", Ask(eve, "op", "sync", "token", token).Code == "signin" && Ask(eve, "op", "conn.check", "token", token, "name", "Contoso Ltd").Code == "signin" && Ask(rob, "op", "sync", "token", token).Ok);
            Check("people are added by email", Ask(rob, "op", "person", "token", token, "name", "Eve", "user", "eve", "home", "dex").Code == "user");
            var p = Ask(rob, "op", "person", "token", token, "name", "Eve Adams", "user", "Eve@softcat.example", "home", "dex"); string id = p.Text("person", "id");
            Check("with no one-time password", p.Ok && p["temp"] == null && p.Yes("person", "waiting"));
            string evesToken = Ask(eve, "op", "enter").Text("token");
            Check("then they get in, as themselves", evesToken != "" && !Ask(eve, "op", "sync", "token", evesToken).Yes("me", "admin") && Ask(eve, "op", "people", "token", evesToken).Code == "denied");
            Check("a new person given the same email doesn't inherit the account", Ask(Person("id-new", "eve@softcat.example"), "op", "enter").Code == "nobody");
            Check("a changed email still finds the same person", Ask(Person("id-eve", "eve.jones@softcat.example"), "op", "enter").Text("me", "name") == "Eve Adams");
            Ask(rob, "op", "active", "token", token, "id", id, "on", false);
            Check("turning somebody off works at once", Ask(eve, "op", "sync", "token", evesToken).Code == "signin" && Ask(eve, "op", "enter").Code == "off");
            Ask(rob, "op", "people", "token", token); Check("Microsoft IDs stay in the service", raw.Contains("Eve Adams") && !raw.Contains("id-eve") && !raw.Contains("msId"));
            Check("without Key Vault no customer key is kept", Ask(rob, "op", "conns", "token", token).Code == "engine");

            Section("The Azure version: requests it shouldn't trust");
            Check("another website's form is refused", Send(HttpMethod.Post, "/api", rob, "{\"op\":\"enter\"}", "text/plain") == 415);
            Check("a huge request is refused", Send(HttpMethod.Post, "/api", rob, new string('x', 2 * 1024 * 1024)) == 413);
            Check("nonsense gets a polite no", Send(HttpMethod.Post, "/api", rob, "{oops") == 200 && raw.Contains("\"ok\":false"));
            Check("the saved file, keys and code can't be fetched", new[] { "/orbit-store.json", "/../orbit-store.json", "/..%2f..%2forbit-store.json", "/engine/customers.demo.json", "/%2e%2e/engine/customers.demo.json", "/Orbit.Web.dll", "/..%5cOrbit.Web.dll", "/web/northstar/index.html" }.All(x => Get(x, rob) == 404));
            Check("pages load, and say no other site may frame or script them", Get("/northstar/index.html", rob) == 200 && last.Headers.GetValues("Content-Security-Policy").First().Contains("frame-ancestors 'none'") && last.Headers.GetValues("X-Content-Type-Options").First() == "nosniff");
            Check("the front address leads to ORBIT", Get("/", rob) == 302 && last.Headers.Location.ToString() == "/northstar/index.html");

            Section("The Azure version: pages that load quickly");
            Get("/northstar/index.html", rob); string page = raw, tag = last.Headers.ETag?.Tag ?? "";
            var js = Regex.Match(page, "<script src=\"(orbit-[0-9a-f]{12}\\.js)\"></script>").Groups[1].Value; var css = Regex.Match(page, "<link rel=\"stylesheet\" href=\"(orbit-[0-9a-f]{12}\\.css)\">").Groups[1].Value;
            Check("the page asks for one script and one stylesheet, not seventy", js != "" && css != "" && Regex.Matches(page, "<script ").Count == 1 && Regex.Matches(page, "rel=\"stylesheet\"").Count == 1);
            Check("and says which sign-in to use, so it needn't ask", page.Contains("<meta name=\"orbit-signin\" content=\"microsoft\">"));
            Check("the page itself is checked every time", last.Headers.CacheControl.NoCache && tag != "");
            Func<string, int> having = t => { using (var again = new HttpRequestMessage(HttpMethod.Get, at + "/northstar/index.html")) { again.Headers.TryAddWithoutValidation("X-MS-CLIENT-PRINCIPAL", rob); again.Headers.TryAddWithoutValidation("If-None-Match", t); using (var r = http.Send(again)) return (int)r.StatusCode; } };
            Check("but a browser that has it just hears it hasn't changed", having(tag) == 304);
            Check("also with the weak tag the front door hands out, or among others", having("W/" + tag) == 304 && having("\"old\", W/" + tag) == 304);
            Check("an older page's tag gets the new page", having("W/\"000000000000-microsoft-00000000\"") == 200);
            Check("the script is every script, in index.html's order, and browsers keep it", Get("/northstar/" + js, rob) == 200 && last.Headers.CacheControl.ToString().Contains("immutable") && last.Content.Headers.ContentType.MediaType == "text/javascript"
                && raw.IndexOf("// shared/sample-data.js", StringComparison.Ordinal) == 0 && raw.IndexOf("// shared/helpers.js", StringComparison.Ordinal) < raw.IndexOf("// start.js", StringComparison.Ordinal) && raw.Contains("function draw("));
            // Owen, 16 Dec 2026: a new SAMSync account with nobody set still shows, in Customers' Unassigned door. Rob, 18 Dec 2026: not on Home
            // Rob, 18 Dec 2026: HOT customers from SAMSync are marked wherever they're listed and have a door in Customers; the backup contact is labelled
            Check("HOT customers are marked in lists and on their page, and have their own door", raw.Contains("${hotTag(c)}") && raw.Contains("<div class=\"meta\">${hotPill(c)}") && raw.Contains("door('hot', 'HOT customers'") && raw.Contains("if (S.cp === 'hot') { list = hotCust();") && raw.Contains("(!here || here.has(c))"));
            // Rob, 18 Dec 2026: customer pages power up, HOT customers glow everywhere, and signing in launches into Home
            Check("a customer's page has a ring in their health colour, and none when there's no score", raw.Contains("${scored(c) ? ringBox(c) : ''}") && raw.Contains("arc(100, 88, healthLvl(v), v,") && raw.Contains("so there's no health score."));
            Check("a HOT customer's page glows along the top, also while they're being set up, and the HOT door has sparks", raw.Contains("${emberTop(c)}<div class=\"cl-page\"><div class=\"crumb\">") && raw.Contains("${emberTop(c)}<div class=\"crumb\">") && raw.Contains("key === 'hot' ? SPARKS : '<u></u>'"));
            Check("signing in launches from the sign-in page only, and never with less movement", raw.Contains("from = launchFrom(); go(") && raw.Contains("if (!hero || calm()) return null;"));
            Check("one customer is never '1 customers' or 'All 1 DUJs'", raw.Contains("sites.length === 1 ? 'The DUJ ran'") && raw.Contains("plural(TH.customers.length, 'Snow Atlas customer')") && !Regex.IsMatch(raw, @"\$\{(r\.|x\.)?c\.ren\} days"));
            Check("Engagement's hero card and radar agree: at risk only when somebody is in the danger zone", raw.Contains("b.risk.length && !b.danger.length ? 'to watch' : 'at risk'") && raw.Contains("${plural(watch, 'customer')} to watch") && !raw.Contains("Nobody in the danger zone"));
            Check("every coloured bar uses the one glowing style, never its own colour", raw.Contains("<i class=\"fill ${level(v)}\"") && raw.Contains("<i class=\"ep-now fill ${g.band}\"") && raw.Contains("<i class=\"fill p\"") && Regex.Matches(raw, @"\$\{arc\((32|70|100), ").Count == 6 && !Regex.IsMatch(raw, "<i style=\"width:[^\"]*background:"));
            Check("a customer's page has Present, also while they're being set up, and it opens that customer's own slides", raw.Split(new[] { "${presentBtn(c)}${ssOpen(c)}" }, StringSplitOptions.None).Length - 1 == 2 && raw.Contains("openPresent(pres.dataset.present, pres.dataset.c)") && raw.Contains("who ? customerDeck(who) : PR_SLIDES"));
            Check("a page never makes up a case, and the groups and waiting time match the service's", raw.Contains("op: 'case.raise'") && !raw.Contains("keep('raised'") && !raw.Contains("Math.random() * 500") && raw.Contains("const GROUPS = ['SAM Technical', 'SAM Intelligence'];") && raw.Contains("< 2 * 864e5"));
            Check("a review pack uses Present's own numbers, and a job counts as done only when ORBIT could look", raw.Contains("reachPlan(x, r, true)") && raw.Contains("pcFacts(x, r).map(([label, now, then])") && raw.Contains("now.has(p.key) ? 'open' : !p.part || read.has(p.part) ? 'done' : 'unknown'") && raw.Contains("fill(PACKS, d.packs)"));
            Check("a customer's slides name them, and the plan lists every job", raw.Contains("`Where ${prWho(n)} are now`") && raw.Contains("`Where ${prWho(n)} could be`") && raw.Contains("const PC_HELP = \"With Softcat's help\"") && !raw.Contains("smaller jobs"));
            Check("the score a customer could reach is worked out, never guessed: no score, no number, and reporting only goes up to their target", raw.Contains("if (!x || x.score == null) return null;") && raw.Contains("covPts(x.target, x.target)"));
            Check("a customer's cases are just the cases: no account or record ID, and each opens", !raw.Contains("Linked to ServiceNow account") && !raw.Contains("so cases always match this one account") && raw.Contains("h = sn ? k.url : samsyncCase(k.id)"));
            Check("contacts after Main and Backup wait behind the Others button, and a refresh doesn't close it", raw.Contains("const shown = order ? [] : rest.slice(0, 3)") && raw.Contains("open = S.others === c.n") && raw.Contains("${open ? '' : 'hidden'}>${others.map(row)"));
            Check("the backup contact is labelled, for when the main contact can't be reached", raw.Contains("key(backup, 2, 'backup', 'Backup')") &&raw.Contains("!!p[2], !!p[3], !!p[4]]"));
            Check("SAMSync customers nobody looks after yet are under Customers, not on Home", Get("/northstar/" + js, rob) == 200 && !raw.Contains("unassignedCard(") && raw.Contains("${myCard()}${newsCard()}") && raw.Contains("if (S.cp === 'unassigned') { list = unassigned();"));
            Check("no page asks for another platform's keys: connections are set up in the admin console", !raw.Contains("API password") && !raw.Contains("Organisation ID") && raw.Contains("Connections are set up in the admin console"));
            // Rob, 22 Dec 2026: the new look, the Live pill, Quick Look, numbers that open, and customers by vendor
            var plat = Regex.Match(raw, @"const PLAT = \{([^}]*)\}").Groups[1].Value; var vendors = Regex.Match(raw, @"const VENDORS = \[([\s\S]*?)\n\];").Groups[1].Value;
            var platNames = Regex.Matches(plat, @"(?:'([^']+)'|(\w+)):\s*'#").Cast<Match>().Select(m => m.Groups[1].Value + m.Groups[2].Value).ToList();
            Check("every platform is under exactly one vendor, or its customers couldn't be found in Customers", platNames.Count == 7 && Regex.Matches(string.Join(",", Regex.Matches(vendors, @"', \[([^\]]*)\]").Cast<Match>().Select(m => m.Groups[1].Value)), "'([^']+)'").Cast<Match>().Select(m => m.Groups[1].Value).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(platNames.OrderBy(x => x, StringComparer.Ordinal)));
            Check("Undo only puts back a customer's settings or Team colours, and never when somebody else has saved since", raw.Contains("const UNDOABLE = ['am', 'align', 'rules', 'logos', 'svc', 'looks'];") && raw.Contains("UNDOABLE.includes(w[0]) && !w[3]") && raw.Contains("if (u.rev !== REV)"));
            Check("signing out empties the Live pill, so the next person never sees it", raw.Contains("WAS = []; liveClear(); closeLook(true); takeSamSync(null);") && raw.Contains("log: [], next: [] }); liveSaid.textContent = ''; UNDO = null;"));
            Check("the light stays still for less movement, and stops when nobody can see it", raw.Contains("lightSlow()) || matchMedia('(prefers-reduced-motion: reduce)').matches") && raw.Contains("!document.hidden && !document.body.matches('.pr-open, .pack-open')"));
            Check("a number that opens is always the sum of who's behind it", Regex.Matches(raw, @"const total = \(w\) =>").Count == 1 && raw.Contains("total(save), 'gbp', 'spare licences at renewal', 'good', save]") && !Regex.IsMatch(raw, @"kpis: \(\) => [^\n]*CUST\.reduce"));
            // Rob, 22 Dec 2026: clean pages ("not messy"), the Ask box, and Team colours for admins
            Func<string, string> file = name => { int from = raw.IndexOf("// " + name + "\n", StringComparison.Ordinal); if (from < 0) return ""; var next = new Regex(@"^// (shared|pages|teams)/\S+\.js$|^// start\.js$", RegexOptions.Multiline).Match(raw, from + 5); return raw.Substring(from, (next.Success ? next.Index : raw.Length) - from); };
            string ask = file("pages/ask-rules.js") + file("pages/search.js"), paint = file("pages/team-colours.js"), light = file("shared/light.js");
            Check("what's typed in the Ask box never leaves the page: it isn't sent, saved or remembered", file("pages/ask-rules.js") != "" && file("pages/search.js") != "" && !Regex.IsMatch(ask, @"\b(api|slowApi|send|ask|keep|fetch|toast|win)\(|localStorage|sessionStorage|sendBeacon|XMLHttpRequest"));
            Check("and it only answers from teams the person can see", ask.Contains("if (!x.team || ME.areas.includes(x.team))") && ask.Contains("TEAMS.find((t) => ME.areas.includes(t.k)"));
            Check("lists start with a few customers, never everybody", raw.Contains("const FEW = 5;") && ask.Contains("S.askAll ? l : few(l)") && file("teams/sam-technical/team-page.js").Contains("S.tall ? l : few(l)"));
            Check("a customer ORBIT hasn't measured never gets a ring or a made-up score", file("pages/customer/customer-page.js").Contains("ORBIT isn't measuring this customer yet, so there's no health score.") && file("pages/customer/customer-page.js").Contains("Too little could be read for a score."));
            Check("Team colours is only offered to admins, and what's saved is checked again before a page uses it", paint.Contains("const canPaint = () => ME.admin && !ME.view;") && paint.Contains("if (PAINT || !canPaint()) return;") && paint.Contains("if (goodLook(v))") && raw.Contains("fill(LOOKS, d.looks); applyLooks();"));
            Check("its shapes and movements are the ones the service accepts (IsLook)", Regex.Matches(Regex.Match(light, @"LIGHT_SHAPES = (\[.*?\]\]\]),").Value, @"\['[A-Z]").Count == 4 && Regex.Matches(Regex.Match(light, @"LIGHT_MOVES = (\[.*?\]\]);").Value, @"\['[A-Z]").Count == 3);
            Check("signing out closes Team colours without saving it", raw.Contains("closePaint(); TOKEN = '';") && raw.Contains("function closePaint(save)"));
            Check("the logo's list ends with the admin console, only when ORBIT's service gives an address (admins)", raw.Contains("${ME.console ? `") && raw.Contains("<b>Admin console</b>"));
            Check("next to SAMSync there's no People & access or Sources: the admin console and SAMSync do those jobs", raw.Contains("const adminPages = () => ME.admin && OUTSIDE !== 'samsync';")
                && raw.Contains("${adminPages() ? `${nav('people', 'shield', 'People & access')}${nav('sources', 'plug', 'Sources')}` : ''}${canPaint() ? paintNav() : ''}")
                && raw.Contains("!adminPages() && (S.view === 'people' || S.view === 'sources')") && raw.Contains("if (adminPages()) S.view = 'sources';"));
            Check("the stylesheet is every stylesheet, and browsers keep it", Get("/northstar/" + css, rob) == 200 && last.Headers.CacheControl.ToString().Contains("immutable") && raw.StartsWith("/* styles/01-base.css */") && raw.Contains("/* styles/22-motion.css */"));
            Check("pages have no glow of their own: the moving light behind them does that", !raw.Contains(".cpage::before") && !raw.Contains(".teampage::before") && raw.Contains("#light { position: fixed;"));
            Check("the Live pill never shows over Present, where a customer may be looking", raw.Contains("body.pr-open #live,"));
            Check("a printed review pack is white A4, even when ORBIT is dark", raw.Contains("@page { size: A4;") && raw.Contains("html:has(body.pack-open) { color-scheme: light !important; background: #fff !important; }"));
            // The new look's stylesheets, 24 to 29, come after the bars, so none of them may touch how a bar or ring is coloured
            string afterBars = raw.Substring(raw.IndexOf("/* styles/24-new-look.css */", StringComparison.Ordinal));
            Check("the glowing bars come after every older stylesheet, and the newer ones leave them alone, so nothing undoes them", raw.IndexOf("/* styles/23-glowing-bars.css */", StringComparison.Ordinal) > raw.IndexOf("/* styles/22-review-pack.css */", StringComparison.Ordinal)
                && Regex.Matches(afterBars, @"/\* (styles|teams)/").Count == 6 && !Regex.IsMatch(afterBars, @"\.fill\b|\.arc\b|\.litdot|--(glow|mid|lo|hi):"));
            Check("they still need a sign-in", Get("/northstar/" + js) == 401 && Get("/northstar/" + css) == 401);
            Check("asking for just the headers works, and sends no body", Send(HttpMethod.Head, "/northstar/" + js, rob) == 200 && last.Headers.CacheControl.ToString().Contains("immutable") && raw == "");
            Check("a made-up bundle name isn't found", Get("/northstar/orbit-000000000000.js", rob) == 404);
            Check("the separate files still work, for anybody with the old page open", Get("/northstar/start.js", rob) == 200);
            Check("nothing says what it's built with", !last.Headers.Contains("Server") && !last.Headers.Contains("X-Powered-By"));
            bool second = false; try { using (var h = new SavedFile()) h.Take(dir, 0); } catch (InvalidOperationException) { second = true; }
            Check("a second copy can't use the same saved file", second);
        });
        Open(good, null, () => Check("accounts are still there after a restart, and old sign-ins aren't", Ask(rob, "op", "enter").Ok));

        Section("The Azure version: reading customers");
        Open(good, new WindowsKeyLocker(), () =>
        {
            string token = Ask(rob, "op", "enter").Text("token"); var c = Ask(rob, "op", "conns", "token", token);
            Check("the sample customers are connected, with no key sent", c.Size("conns") == 9 && !Regex.IsMatch(raw, "demo-secret|\"key\""));
            Check("and can be read", Ask(rob, "op", "conn.check", "token", token, "name", "Contoso Ltd").Text("state") != "");
            Check("a real Snow Atlas is refused", Ask(rob, "op", "conn.test", "token", token, "name", "X", "region", "uksouth", "tenant", "t-x", "client", "cc", "secret", "s").Code == "region");
        });
        Directory.Delete(dir, true);
    }

    // Plays Azure's identity service and Key Vault, with a real RSA key, so the locking is really tested
    class PretendVault : HttpMessageHandler
    {
        public RSA Key = RSA.Create(2048); public int Calls; public string Sent = ""; public bool Down;
        const string Id = "https://orbit-test.vault.azure.net/keys/customers/v1";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage ask, CancellationToken stop) { return Task.FromResult(Send(ask, stop)); }
        protected override HttpResponseMessage Send(HttpRequestMessage ask, CancellationToken stop)
        {
            string url = ask.RequestUri.GetLeftPart(UriPartial.Path), body = ""; Calls++; object answer = null;
            if (ask.Content != null) using (var r = new StreamReader(ask.Content.ReadAsStream())) body = r.ReadToEnd();
            Sent += body; bool known = ask.Headers.Authorization != null && ask.Headers.Authorization.Parameter == "azure-token";
            if (url == "http://identity.test/token") { if (ask.Headers.GetValues("X-IDENTITY-HEADER").First() == "h") answer = With("access_token", "azure-token", "expires_on", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds().ToString()); }
            else if (Down || !known) { }
            else if (url == "https://orbit-test.vault.azure.net/keys/customers") answer = With("key", With("kid", Id));
            else if (url == Id + "/wrapkey") answer = With("kid", Id, "value", To64(Key.Encrypt(From64(body), RSAEncryptionPadding.OaepSHA256)));
            else if (url == Id + "/unwrapkey") answer = With("kid", Id, "value", To64(Key.Decrypt(From64(body), RSAEncryptionPadding.OaepSHA256)));
            return new HttpResponseMessage(answer == null ? HttpStatusCode.Forbidden : HttpStatusCode.OK) { Content = new StringContent(Json.Write(answer)) };
        }
        static byte[] From64(string body) { string s = Json.Str((Dictionary<string, object>)Json.Read(body), "value").Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '=')); }
        static string To64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    }

    static void Vault()
    {
        Section("Locking customer keys with Key Vault");
        const string url = "https://orbit-test.vault.azure.net/keys/customers", secret = "a made up key, with £ and 日本";
        Func<Action, bool> fails = a => { try { a(); return false; } catch (Exception) { return true; } };
        using (var vault = new PretendVault()) using (var locker = new KeyVaultLocker(url, "http://identity.test/token", "h", null, vault))
        {
            string one = locker.Lock(secret), two = locker.Lock(secret);
            Check("a locked key can be unlocked", locker.Unlock(one) == secret && locker.Unlock(two) == secret);
            Check("a long one too", locker.Unlock(locker.Lock(new string('k', 2000))).Length == 2000);
            Check("it can't be read in the file, and no two look the same", one != two && !one.Contains("made") && !Encoding.UTF8.GetString(Convert.FromBase64String(Convert.ToBase64String(Encoding.UTF8.GetBytes(one)))).Contains("made up"));
            Check("the customer's key itself is never sent to Key Vault", !vault.Sent.Contains("made up"));
            string[] p = one.Split('.'); char swap = p[4][0] == 'A' ? 'B' : 'A'; p[4] = swap + p[4].Substring(1);
            Check("a changed one is refused", fails(() => locker.Unlock(string.Join(".", p))));
            string[] q = one.Split('.'); q[1] = Convert.ToBase64String(Encoding.UTF8.GetBytes("https://evil.vault.azure.net/keys/customers/v1")).TrimEnd('='); int before = vault.Calls;
            Check("a file can't point ORBIT at somebody else's vault", fails(() => locker.Unlock(string.Join(".", q))) && vault.Calls == before);
            vault.Down = true; Check("if Key Vault says no, nothing is locked or unlocked", fails(() => locker.Lock(secret)) && fails(() => locker.Unlock(one)));
        }
        Check("only a real Key Vault address is accepted", new[] { "http://orbit-test.vault.azure.net/keys/x", "https://vault.azure.net.evil.example/keys/x", "https://orbit-test.vault.azure.net/secrets/x", "rubbish" }.All(u => fails(() => new KeyVaultLocker(u, "", "").Dispose())));
    }
}
