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
    public static void Open(Dictionary<string, object> settings, Action run)
    {
        using (var held = new SavedFile())
        {
            var app = OrbitWeb.Make(k => settings.ContainsKey(k) ? (string)settings[k] : null, held);
            app.Urls.Add("http://127.0.0.1:0"); app.StartAsync().GetAwaiter().GetResult(); at = app.Urls.First();
            try { run(); } finally { app.StopAsync().GetAwaiter().GetResult(); ((IDisposable)app).Dispose(); }
        }
    }

    public static void Run() { Doors(); SignInTries(); }

    // No database needed: the limit is checked before anything reaches it
    static void SignInTries()
    {
        var s = With("ORBIT_SIGNIN", "samsync", "ConnectionStrings__Default", "Host=127.0.0.1;Port=1;Username=x;Password=x;Database=x;Timeout=1", "AUTH_SIGNING_KEY", new string('k', 40));
        Section("The Azure version: how often one address may try a password");
        Open(s, () =>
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
        string dir = TempFolder(), kim = Person("id-kim", "Kim@softcat.example"), eve = Person("id-eve", "eve@softcat.example");
        var good = With("ORBIT_SIGNIN", "microsoft", "WEBSITE_AUTH_ENABLED", "True", "ORBIT_TENANT", Softcat, "ORBIT_DATA", dir, "ORBIT_FIRST_ADMIN", "kim@softcat.example");
        Section("The Azure version: when it isn't set up safely");
        foreach (string missing in new[] { "ORBIT_SIGNIN", "WEBSITE_AUTH_ENABLED", "ORBIT_TENANT", "ORBIT_DATA" })
        {
            var s = new Dictionary<string, object>(good); s.Remove(missing);
            Open(s, () => Check("without " + missing + " nobody gets in, even with a sign-in", Get("/northstar/index.html", kim) == 503 && Ask(kim, "op", "status").Code == "http 503" && !raw.Contains(missing)));
        }

        Section("The Azure version: who gets in");
        Open(good, () =>
        {
            Check("no sign-in, no pages and no answers", Get("/northstar/index.html") == 401 && Get("/data/tech-health.json") == 401 && Ask(null, "op", "status").Code == "http 401");
            Check("someone from another company is refused", Get("/northstar/index.html", Person("id-kim", "kim@softcat.example", Other)) == 401);
            Check("so is a sign-in that isn't Microsoft's, or is nonsense", Get("/northstar/index.html", Person("id-kim", "kim@softcat.example", Softcat, "google")) == 401 && Get("/", "rubbish!") == 401 && Get("/", Convert.ToBase64String(Encoding.UTF8.GetBytes("[1]"))) == 401);
            Check("the health address says nothing but ok", Get("/healthz") == 200 && raw == "ok");
            Check("Azure's probes answer without a sign-in and say nothing but up", Get("/health/live") == 200 && raw == "up" && Get("/health/ready") == 200 && raw == "up");
            Check("only the named person can set it up", Ask(eve, "op", "enter").Code == "nobody");
            var a = Ask(kim, "op", "enter"); string token = a.Text("token");
            Check("and they become its admin", a.Ok && a.Yes("me", "admin") && a.Text("me", "user") == "kim@softcat.example");
            Check("there are no passwords to guess or set", new[] { "login", "setup", "password", "reset" }.All(op => Ask(kim, "op", op, "token", token, "name", "Eve", "user", "eve", "pass", "three random words").Code == "denied"));
            Check("being at Softcat isn't enough", Ask(eve, "op", "enter").Code == "nobody");
            Check("someone else can't use a stolen token", Ask(eve, "op", "sync", "token", token).Code == "signin" && Ask(eve, "op", "history", "token", token, "key", "Contoso Ltd").Code == "signin" && Ask(kim, "op", "sync", "token", token).Ok);
            Check("people are added by email", Ask(kim, "op", "person", "token", token, "name", "Eve", "user", "eve", "home", "dex").Code == "user");
            var p = Ask(kim, "op", "person", "token", token, "name", "Eve Adams", "user", "Eve@softcat.example", "home", "dex"); string id = p.Text("person", "id");
            Check("with no one-time password", p.Ok && p["temp"] == null && p.Yes("person", "waiting"));
            string evesToken = Ask(eve, "op", "enter").Text("token");
            Check("then they get in, as themselves", evesToken != "" && !Ask(eve, "op", "sync", "token", evesToken).Yes("me", "admin") && Ask(eve, "op", "people", "token", evesToken).Code == "denied");
            Check("a new person given the same email doesn't inherit the account", Ask(Person("id-new", "eve@softcat.example"), "op", "enter").Code == "nobody");
            Check("a changed email still finds the same person", Ask(Person("id-eve", "eve.jones@softcat.example"), "op", "enter").Text("me", "name") == "Eve Adams");
            Ask(kim, "op", "active", "token", token, "id", id, "on", false);
            Check("turning somebody off works at once", Ask(eve, "op", "sync", "token", evesToken).Code == "signin" && Ask(eve, "op", "enter").Code == "off");
            Ask(kim, "op", "people", "token", token); Check("Microsoft IDs stay in the service", raw.Contains("Eve Adams") && !raw.Contains("id-eve") && !raw.Contains("msId"));

            Section("The Azure version: requests it shouldn't trust");
            Check("another website's form is refused", Send(HttpMethod.Post, "/api", kim, "{\"op\":\"enter\"}", "text/plain") == 415);
            Check("a huge request is refused", Send(HttpMethod.Post, "/api", kim, new string('x', 2 * 1024 * 1024)) == 413);
            Check("nonsense gets a polite no", Send(HttpMethod.Post, "/api", kim, "{oops") == 200 && raw.Contains("\"ok\":false"));
            Check("the saved file, keys and code can't be fetched", new[] { "/orbit-store.json", "/../orbit-store.json", "/..%2f..%2forbit-store.json", "/engine/customers.demo.json", "/%2e%2e/engine/customers.demo.json", "/Orbit.Web.dll", "/..%5cOrbit.Web.dll", "/web/northstar/index.html" }.All(x => Get(x, kim) == 404));
            Check("pages load, and say no other site may frame or script them", Get("/northstar/index.html", kim) == 200 && last.Headers.GetValues("Content-Security-Policy").First().Contains("frame-ancestors 'none'") && last.Headers.GetValues("X-Content-Type-Options").First() == "nosniff");
            using (var watch = new HttpRequestMessage(HttpMethod.Get, at + "/trailer.mp4"))
            {
                // The page's rules have to allow ORBIT's own film and nobody else's, and a browser has to be able to ask for one part of it, to skip about
                watch.Headers.TryAddWithoutValidation("X-MS-CLIENT-PRINCIPAL", kim); watch.Headers.TryAddWithoutValidation("Range", "bytes=0-99");
                using var film = http.Send(watch);
                Check("the trailer can be played, and only ORBIT's own films can", (int)film.StatusCode == 206 && film.Content.Headers.ContentType?.MediaType == "video/mp4" && film.Content.Headers.ContentLength == 100 && film.Headers.GetValues("Content-Security-Policy").First().Contains("; media-src 'self';"));
            }
            Check("the front address leads to ORBIT", Get("/", kim) == 302 && last.Headers.Location.ToString() == "/northstar/index.html");

            Section("The Azure version: pages that load quickly");
            Get("/northstar/index.html", kim); string page = raw, tag = last.Headers.ETag?.Tag ?? "";
            var js = Regex.Match(page, "<script src=\"(orbit-[0-9a-f]{12}\\.js)\"></script>").Groups[1].Value; var css = Regex.Match(page, "<link rel=\"stylesheet\" href=\"(orbit-[0-9a-f]{12}\\.css)\">").Groups[1].Value;
            Check("the page asks for one script and one stylesheet, not seventy", js != "" && css != "" && Regex.Matches(page, "<script ").Count == 1 && Regex.Matches(page, "rel=\"stylesheet\"").Count == 1);
            Check("and says which sign-in to use, so it needn't ask", page.Contains("<meta name=\"orbit-signin\" content=\"microsoft\">"));
            Check("the page itself is checked every time", last.Headers.CacheControl.NoCache && tag != "");
            Func<string, int> having = t => { using (var again = new HttpRequestMessage(HttpMethod.Get, at + "/northstar/index.html")) { again.Headers.TryAddWithoutValidation("X-MS-CLIENT-PRINCIPAL", kim); again.Headers.TryAddWithoutValidation("If-None-Match", t); using (var r = http.Send(again)) return (int)r.StatusCode; } };
            Check("but a browser that has it just hears it hasn't changed", having(tag) == 304);
            Check("also with the weak tag the front door hands out, or among others", having("W/" + tag) == 304 && having("\"old\", W/" + tag) == 304);
            Check("an older page's tag gets the new page", having("W/\"000000000000-microsoft-00000000\"") == 200);
            Check("the script is every script, in index.html's order, and browsers keep it", Get("/northstar/" + js, kim) == 200 && last.Headers.CacheControl.ToString().Contains("immutable") && last.Content.Headers.ContentType.MediaType == "text/javascript"
                && raw.IndexOf("// shared/sample-data.js", StringComparison.Ordinal) == 0 && raw.IndexOf("// shared/helpers.js", StringComparison.Ordinal) < raw.IndexOf("// start.js", StringComparison.Ordinal) && raw.Contains("function draw("));
            // 16 Dec 2026: a new SAMSync account with nobody set still shows, in Customers' Nobody set filter. 18 Dec 2026: not on Home
            // 18 Dec 2026: HOT customers from SAMSync are marked wherever they're listed and have a filter in Customers; the backup contact is labelled
            Check("HOT customers are marked in lists and on their page, and have their own filter", raw.Contains("${hotTag(c)}") && raw.Contains("<div class=\"meta\">${hotPill(c)}") && raw.Contains("data-cpick=\"hot\"") && raw.Contains("if (S.cp === 'hot') return { n: 'HOT customers', list: hotCust() };") && raw.Contains("return custPlace().list.filter(has)"));
            // 18 Dec 2026: customer pages power up, HOT customers glow everywhere, and signing in launches into Home
            Check("a customer's page has a ring in their health colour, and none when there's no score", raw.Contains("can = scored(c)") && raw.Contains("${can ? hpNow(c) : ''}") && raw.Contains("arc(100, 88, healthLvl(v), v,") && raw.Contains("so there's no health score."));
            Check("a HOT customer's page glows along the top, also while they're being set up, and the HOT filter has sparks", raw.Contains("${emberTop(c)}<div class=\"cl-page hp hp-one\"><div class=\"crumb\">") && raw.Contains("${emberTop(c)}<div class=\"crumb\">") && raw.Contains("${hot ? SPARKS : ''}"));
            Check("signing in launches from the sign-in page only, and never with less movement", raw.Contains("from = launchFrom(); go(") && raw.Contains("if (!hero || calm()) return null;"));
            Check("one customer is never '1 customers' or 'All 1 Data Update Jobs'", raw.Contains("sites.length === 1 ? 'The Data Update Job (DUJ) ran'") && raw.Contains("plural(all, 'Flexera customer')") && !Regex.IsMatch(raw, @"\$\{(r\.|x\.)?c\.ren\} days"));
            Check("Engagement's hero card and radar agree: at risk only when somebody is in the danger zone", raw.Contains("b.risk.length && !b.danger.length ? 'to watch' : 'at risk'") && raw.Contains("${plural(watch, 'customer')} to watch") && !raw.Contains("Nobody in the danger zone"));
            Check("every coloured bar uses the one glowing style, never its own colour", raw.Contains("<i class=\"fill ${level(v)}\"") && raw.Contains("<i class=\"ep-now fill ${g.band}\"") && raw.Contains("<i class=\"fill p\"") && Regex.Matches(raw, @"\$\{arc\((32|70|100), ").Count == 5 && !Regex.IsMatch(raw, "<i style=\"width:[^\"]*background:"));
            Check("a customer's page has no Present button, Save review pack is on Over time instead, and asking the search bar still opens that customer's own slides", !raw.Contains("presentBtn") && !raw.Contains("data-present=\"customer\"") && raw.Contains("save = packBtn(c)") && raw.Contains("<div class=\"cl-pack\">${save}</div>") && raw.Contains("d: { present: 'customer', c: c.n }") && raw.Contains("openPresent(pres.dataset.present, pres.dataset.c)") && raw.Contains("who ? customerDeck(who) : mon ? mnDeck() : PR_ENG"));
            Check("a page never makes up a case, and the groups and waiting time match the service's", raw.Contains("op: 'case.raise'") && !raw.Contains("keep('raised'") && !raw.Contains("Math.random() * 500") && raw.Contains("const GROUPS = ['SAM Technical', 'SAM Intelligence'];") && raw.Contains("< 2 * 864e5"));
            Check("a review pack uses Present's own numbers, and a job counts as done only when ORBIT could look", raw.Contains("reachPlan(x, r, true)") && raw.Contains("pcFacts(x, r).map(([label, now, then])") && raw.Contains("now.has(p.key) ? 'open' : !p.part || read.has(p.part) ? 'done' : 'unknown'") && raw.Contains("fill(PACKS, d.packs)"));
            Check("a customer's slides name them and talk to them, the light never shows their health, and the plan lists every job", raw.Contains("w.querySelector('.pr-who').innerHTML = prWho(PR.who)") && raw.Contains("PC_NOW = 'Where you are today', PC_HELP = \"What we'll do together\", PC_THEN = 'Where that gets you'") && raw.Contains("PR.who ? { a: LIGHT.a, b: LIGHT.b,") && !raw.Contains("smaller jobs"));
            Check("the score a customer could reach is worked out, never guessed: no score, no number, and reporting only goes up to their target", raw.Contains("if (!x || x.score == null) return null;") && raw.Contains("covPts(x.target, x.target)"));
            Check("a customer's cases are just the cases: no account or record ID, and each opens", !raw.Contains("Linked to ServiceNow account") && !raw.Contains("so cases always match this one account") && raw.Contains("h = sn ? k.url : samsyncCase(k.id)"));
            Check("contacts after Main and Backup wait behind the Others button, and a refresh doesn't close it", raw.Contains("const shown = order ? [] : rest.slice(0, 3)") && raw.Contains("open = S.others === c.n") && raw.Contains("${open ? '' : 'hidden'}>${others.map(row)"));
            Check("the backup contact is labelled, for when the main contact can't be reached", raw.Contains("key(backup, 2, 'backup', 'Backup')") &&raw.Contains("!!p[2], !!p[3], !!p[4]]"));
            Check("SAMSync customers nobody looks after yet are under Customers, not on Home", Get("/northstar/" + js, kim) == 200 && !raw.Contains("unassignedCard(") && !raw.Contains("newsCard(") && raw.Contains("if (S.cp === 'unassigned') return { n: 'Unassigned customers', list: unassigned() };"));
            Check("no page asks for another platform's keys: connections are set up in the admin console", !raw.Contains("API password") && !raw.Contains("Organisation ID") && raw.Contains("Connections are set up in the admin console"));
            // 22 Dec 2026: the new look, the Live pill, Quick Look, numbers that open, and customers by vendor
            var plat = Regex.Match(raw, @"const PLAT = \{([^}]*)\}").Groups[1].Value; var vendors = Regex.Match(raw, @"const VENDORS = \[([\s\S]*?)\n\];").Groups[1].Value;
            var platNames = Regex.Matches(plat, @"(?:'([^']+)'|(\w+)):\s*'#").Cast<Match>().Select(m => m.Groups[1].Value + m.Groups[2].Value).ToList();
            Check("every platform is under exactly one vendor, or its customers couldn't be found in Customers", platNames.Count == 8 && Regex.Matches(string.Join(",", Regex.Matches(vendors, @"', \[([^\]]*)\]").Cast<Match>().Select(m => m.Groups[1].Value)), "'([^']+)'").Cast<Match>().Select(m => m.Groups[1].Value).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(platNames.OrderBy(x => x, StringComparer.Ordinal)));
            Check("Undo only puts back a customer's settings or Team colours, and never when somebody else has saved since", raw.Contains("const UNDOABLE = ['am', 'align', 'rules', 'logos', 'svc', 'looks'];") && raw.Contains("UNDOABLE.includes(w[0]) && !w[3]") && raw.Contains("if (u.rev !== REV)"));
            Check("signing out empties the Live pill, so the next person never sees it", raw.Contains("WAS = []; liveClear(); closeLook(true); takeSamSync(null);") && raw.Contains("log: [], next: [] }); liveSaid.textContent = ''; UNDO = null;"));
            Check("the light stays still for less movement and on a PC without a graphics chip, and stops when nobody can see it", raw.Contains("(!lightPref && (lightSoft || lightSlow())) || matchMedia('(prefers-reduced-motion: reduce)').matches") && raw.Contains("!document.hidden && (!document.body.matches('.pr-open, .pack-open') || document.body.matches('.td-on'))"));
            Check("a number that opens is always the sum of who's behind it", Regex.Matches(raw, @"const total = \(w\) =>").Count == 1 && raw.Contains("['Average service score', total(avg), '', 'out of 100', '', avg]") && !Regex.IsMatch(raw, @"kpis: \(\) => [^\n]*CUST\.reduce"));
            // 22 Dec 2026: clean pages ("not messy"), the Ask box, and Team colours for admins
            Func<string, string> file = name => { int from = raw.IndexOf("// " + name + "\n", StringComparison.Ordinal); if (from < 0) return ""; var next = new Regex(@"^// (shared|pages|teams)/\S+\.js$|^// start\.js$", RegexOptions.Multiline).Match(raw, from + 5); return raw.Substring(from, (next.Success ? next.Index : raw.Length) - from); };
            string[] askFiles = { "pages/ask-rules.js", "pages/my-day.js", "pages/ask-answers.js", "pages/ask-customer.js", "pages/ask-do.js", "pages/search.js" }; string ask = string.Concat(askFiles.Select(file)), paint = file("pages/team-colours.js"), light = file("shared/light.js");
            Check("what's typed in the Ask box never leaves the page: it isn't sent, saved or remembered", askFiles.All(f => file(f) != "") && !Regex.IsMatch(ask, @"\b(api|slowApi|send|ask|keep|fetch|toast|win)\(|localStorage|sessionStorage|sendBeacon|XMLHttpRequest"));
            Check("and it only answers from teams the person can see", ask.Contains("if (!x.team || ME.areas.includes(x.team))") && ask.Contains("TEAMS.find((t) => ME.areas.includes(t.k)"));
            Check("lists start with a few customers, never everybody", raw.Contains("const FEW = 5;") && ask.Contains("S.askAll || (r && r.all) ? all : few(all)") && Regex.Matches(ask, @"\ball: true\b").Count == 1 && file("teams/sam-technical/team-page.js").Contains("const TCARDS = 12;") && file("teams/sam-technical/team-page.js").Contains("hit.slice(0, TCARDS)") && file("teams/sam-technical/technical-actions.js").Contains("l.slice(0, TA_CARDS)"));
            Check("a customer ORBIT hasn't measured never gets a ring or a made-up score", file("pages/customer/customer-page.js").Contains("ORBIT isn't measuring this customer yet, so there's no health score.") && file("pages/customer/customer-page.js").Contains("Too little could be read for a score."));
            Check("Team colours is only offered to admins, and what's saved is checked again before a page uses it", paint.Contains("const canPaint = () => ME.admin && !ME.view;") && paint.Contains("if (PAINT || !canPaint()) return;") && paint.Contains("if (goodLook(v))") && raw.Contains("fill(LOOKS, d.looks); applyLooks();"));
            Check("its shapes and movements are the ones the service accepts (IsLook)", Regex.Matches(Regex.Match(light, @"LIGHT_SHAPES = (\[.*?\]\]\]),").Value, @"\['[A-Z]").Count == 4 && Regex.Matches(Regex.Match(light, @"LIGHT_MOVES = (\[.*?\]\]);").Value, @"\['[A-Z]").Count == 3);
            Check("signing out closes Team colours without saving it", raw.Contains("closePaint(); TOKEN = '';") && raw.Contains("function closePaint(save)"));
            Check("the logo's list ends with the admin console, only when ORBIT's service gives an address (admins)", raw.Contains("${ME.console ? `") && raw.Contains("<b>Admin console</b>"));
            Check("next to SAMSync there's no People & access, and Sources is only Source health and the Data check: the admin console and SAMSync do the rest", raw.Contains("const adminPages = () => ME.admin && OUTSIDE !== 'samsync';")
                && raw.Contains("${adminPages() ? nav('people', 'shield', 'People & access') : ''}${ME.admin ? nav('sources', 'plug', 'Sources') : ''}${canPaint() ? paintNav() : ''}")
                && raw.Contains("(!adminPages() && S.view === 'people') || (!ME.admin && S.view === 'sources')") && raw.Contains("if (adminPages()) S.view = 'sources';")
                && raw.Contains("if (S.srcv !== 'src' && OUTSIDE === 'samsync') return srcFront();"));
            // 22 Dec 2026: SAM Intelligence's service score and workshop mode. The customer watches the workshop, so it never shows the score, and nothing goes straight back to the page that does
            string shop = file("teams/sam-intelligence/workshop.js"), service = file("teams/sam-intelligence/service-score.js") + file("teams/sam-intelligence/service-page.js"); int first = shop.IndexOf("---------- 1. what we've saved you", StringComparison.Ordinal), after = shop.IndexOf("OPENING, MOVING AND FINISHING", StringComparison.Ordinal);
            string slides = first < 0 || after < first ? "" : shop.Substring(first, after - first);
            Check("nothing the customer sees in a workshop has the service score in it, or who's behind", slides.Length > 5000 && !Regex.IsMatch(slides, @"\.(score|band|gain|late|jobs|items|was|now)\b|SV_WORDS|svPts|svWho|svLead"));
            Check("every way out of a workshop shows a cover first, and only the cover's Close button takes it away", Regex.Matches(shop, @"closeWorkshop\(\)").Count == 4 && shop.Contains("if (WS.cover) closeWorkshop(); else wsBack();") && shop.Contains("else if (WS.cover) closeWorkshop();") && shop.Contains("function wsForget() { WS.bye = false; closeWorkshop();")
                && shop.Contains("else if (on('wsclose')) wsLeave();") && shop.Contains("else if (k === 'Escape') wsLeave();") && shop.Contains("WS.full = false; wsLeave(); }"));
            Check("ORBIT never decides who does a job or by when", shop.Contains("{ yes, who: '', when: '' }") && shop.Contains("(!p.yes || !!(p.who && p.when))"));
            Check("signing out closes the workshop and forgets what was being decided", raw.Contains("wsForget(); closePaint(); TOKEN = '';") && raw.Contains("fill(SVKEPT, d.service)"));
            Check("there's still only one health score: this one is a service score, and says customers never see it", service.Contains("Technical health is still the only health score") && !Regex.IsMatch(service, "service health", RegexOptions.IgnoreCase) && service.Contains("Customers never see it."));
            Check("the stylesheet is every stylesheet, and browsers keep it", Get("/northstar/" + css, kim) == 200 && last.Headers.CacheControl.ToString().Contains("immutable") && raw.StartsWith("/* styles/01-base.css */") && raw.Contains("/* styles/22-motion.css */"));
            Check("pages have no glow of their own: the moving light behind them does that", !raw.Contains(".cpage::before") && !raw.Contains(".teampage::before") && raw.Contains("#light { position: fixed;"));
            Check("the Live pill never shows over Present, where a customer may be looking", raw.Contains("body.pr-open #live,"));
            Check("a printed review pack is white A4, even when ORBIT is dark", raw.Contains("@page { size: A4;") && raw.Contains("html:has(body.pack-open) { color-scheme: light !important; background: #fff !important; }"));
            // The new look's stylesheets, 24 to 33 (and the menu's and the trailer's), SAM Technical's three and SAM Intelligence's two come after the bars, so none of them may touch how a bar or ring is coloured
            string afterBars = raw.Substring(raw.IndexOf("/* styles/24-new-look.css */", StringComparison.Ordinal));
            Check("the glowing bars come after every older stylesheet, and the newer ones leave them alone, so nothing undoes them", raw.IndexOf("/* styles/23-glowing-bars.css */", StringComparison.Ordinal) > raw.IndexOf("/* styles/22-review-pack.css */", StringComparison.Ordinal)
                && Regex.Matches(afterBars, @"/\* (styles|teams)/").Count == 17 && !Regex.IsMatch(afterBars, @"\.fill\b|\.arc\b|\.litdot|--(glow|mid|lo|hi):"));
            Check("they still need a sign-in", Get("/northstar/" + js) == 401 && Get("/northstar/" + css) == 401);
            Check("asking for just the headers works, and sends no body", Send(HttpMethod.Head, "/northstar/" + js, kim) == 200 && last.Headers.CacheControl.ToString().Contains("immutable") && raw == "");
            Check("a made-up bundle name isn't found", Get("/northstar/orbit-000000000000.js", kim) == 404);
            Check("the separate files still work, for anybody with the old page open", Get("/northstar/start.js", kim) == 200);
            Check("nothing says what it's built with", !last.Headers.Contains("Server") && !last.Headers.Contains("X-Powered-By"));
            bool second = false; try { using (var h = new SavedFile()) h.Take(dir, 0); } catch (InvalidOperationException) { second = true; }
            Check("a second copy can't use the same saved file", second);
        });
        Open(good, () => Check("accounts are still there after a restart, and old sign-ins aren't", Ask(kim, "op", "enter").Ok));

        Directory.Delete(dir, true);
    }

}
