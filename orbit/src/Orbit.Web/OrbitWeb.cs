// ORBIT for Azure: shows the pages, and passes their requests to the same service the desktop app uses (OrbitStore.cs).
//
// WHO GETS IN. Set by ORBIT_SIGNIN. If what it needs is missing, ORBIT refuses everybody.
//   samsync    ORBIT's own sign-in page, with the same email and password as SAMSync (SamSyncLogin.cs). What we use now.
//              People, roles and teams all come from the admin console they share
//   microsoft  Azure's sign-in stands in front of this app. It sends people to Microsoft, then adds headers saying who they are, and throws away any
//              an outsider tried to add. Those headers mean nothing without it, so ORBIT checks it's on, and that they're from the right company
//
// Settings. The ones marked * are secrets, and belong in Azure's secrets:
//   ORBIT_SIGNIN         samsync or microsoft
//   ORBIT_ADMIN_SITE     for samsync: the https address of the admin console, so ORBIT's menu can open it
//   ORBIT_SAMSYNC_SITE   for samsync: the https address of SAMSync, for the switcher on ORBIT's logo
//   ORBIT_FIRST_ADMIN    for microsoft, needed the first time: the email that may set ORBIT up
//   ConnectionStrings__Default *  the PostgreSQL database shared with SAMSync. Needed for samsync. Without it, ORBIT saves to a file
//   ConnectionStrings__Demo *     the separate demo database (made-up customers only). The admin console's live/demo switch picks which one ORBIT shows (DataMode.cs)
//   AUTH_SIGNING_KEY *   needed for samsync: the same one SAMSync has
//   AUTH_ACCEPT_LEGACY_SIGNATURES  set to true to still accept cookies signed the old way (see TokenKeys in SAMSync). Refused otherwise
//   ORBIT_TENANT         needed for microsoft: Softcat's Microsoft tenant ID
//   ORBIT_DATA           the folder for the saved file, when there's no database. CAREFUL: only one copy can use a file, so run one instance
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

public static class OrbitWeb
{
    // The biggest request: one save (600 KB) with room to spare
    const int MaxRequest = 1024 * 1024;
    // Issue #140: tells the pages which data they're showing, for the demo banner (shared/saving.js)
    public const string DataModeHeader = "X-Orbit-Data-Mode";
    const string DataModeUnavailable = "{\"ok\":false,\"code\":\"offline\",\"error\":\"ORBIT can't tell whether to show live or demo data, so it's showing neither. Try again in a minute, or ask an admin.\"}";

    const string DataModeSwitched = "{\"ok\":false,\"code\":\"offline\",\"error\":\"The data ORBIT shows has just changed. Nothing was saved. Refresh this page.\"}";

    public static void Main() { using (var held = new SavedFile()) Make(Environment.GetEnvironmentVariable, held).Run(); }

    // Everything the app is, ready to run. The tests make one too, with their own settings
    public static WebApplication Make(Func<string, string> setting, SavedFile held)
    {
        string here = AppContext.BaseDirectory, web = Path.Combine(here, "web"), engineFolder = Path.Combine(here, "engine");
        string home = setting("HOME"), data = setting("ORBIT_DATA");
        if (string.IsNullOrWhiteSpace(data)) data = string.IsNullOrWhiteSpace(home) ? null : Path.Combine(home, "data", "orbit");
        string tenant = (setting("ORBIT_TENANT") ?? "").Trim(), signIn = (setting("ORBIT_SIGNIN") ?? "").Trim().ToLowerInvariant();
        string database = setting("ConnectionStrings__Default"), demoDatabase = setting("ConnectionStrings__Demo"), signingKey = setting("AUTH_SIGNING_KEY"); bool samsync = signIn == "samsync", saved = !string.IsNullOrWhiteSpace(database);

        // Anything here means ORBIT stays shut. The reason goes in Azure's log, not on the page
        string shut = !samsync && signIn != "microsoft" ? "ORBIT_SIGNIN should be samsync or microsoft"
            : !saved && data == null ? "ConnectionStrings__Default or ORBIT_DATA is missing"
            : samsync ? (!saved ? "samsync sign-in needs ConnectionStrings__Default" : (signingKey ?? "").Length < 32 ? "AUTH_SIGNING_KEY is missing, or shorter than 32 characters" : null)
            : !string.Equals(setting("WEBSITE_AUTH_ENABLED"), "true", StringComparison.OrdinalIgnoreCase) ? "Azure's sign-in is not turned on for this app (Authentication in the portal)"
            : !Guid.TryParse(tenant, out _) ? "ORBIT_TENANT is missing, or isn't a tenant ID" : null;

        // Always Production, even in Azure's development setup: Development shows the code behind an error to whoever is looking
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = here, EnvironmentName = "Production" });
        builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Limits.MaxRequestBodySize = MaxRequest; });
        string port = setting("PORT"); if (!string.IsNullOrEmpty(port)) builder.WebHost.UseUrls("http://+:" + port);
        builder.WebHost.UseIIS();   // Azure's Windows plans. Does nothing on Linux or a PC
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);

        OrbitStore store = null, demoStore = null; SamSyncLogin login = null; Npgsql.NpgsqlDataSource open = null, demoOpen = null; DataMode modes = null;
        var feeds = new List<SamSyncCustomers>(); ILogger log = null;
        if (shut == null)
        {
            ISavedWork work;
            if (saved) work = new PostgresWork(open = PostgresWork.Open(database)); else { held.Take(data); work = new FileWork(data); }
            if (samsync) login = new SamSyncLogin(open, signingKey, string.Equals(setting("AUTH_ACCEPT_LEGACY_SIGNATURES")?.Trim(), "true", StringComparison.OrdinalIgnoreCase));
            Func<ISavedWork, Npgsql.NpgsqlDataSource, OrbitStore> make = (saving, from) =>
            {
                var made = new OrbitStore(saving, signIn, setting("ORBIT_FIRST_ADMIN")) { AdminSite = Https(setting("ORBIT_ADMIN_SITE")), SamSyncSite = Https(setting("ORBIT_SAMSYNC_SITE")) };
                if (from != null) { var feed = new SamSyncCustomers(from); feeds.Add(feed); made.SamSync = feed; made.Calls = new JourneyWork(from); }   // SAMSync's customers, read every 5 minutes. Only reads. JourneyWork saves Customer Journey's calls and renewals there
                // CAREFUL: practice cases are never raised next to SAMSync's real customers. There a case is only saved for review, never sent (issue #21)
                if (from != null) { made.NotSent = new NotSentList(from).Add; made.Automatic = () => AutoRaiseRules.Read(from, why => log?.LogWarning("Automatic raising is off, because ORBIT couldn't read its settings: {Why}", why)); }   // by itself only when an admin has switched it on (db/069)
                else made.Cases = MadeUpServiceNow.Practice(engineFolder);
                return made;
            };
            store = make(work, open);
            // Issue #140: a second ORBIT over the demo database. Each keeps its own saved work, so nothing made up reaches live
            if (open != null) modes = new DataMode(open);
            if (open != null && !string.IsNullOrWhiteSpace(demoDatabase)) { demoOpen = PostgresWork.Open(demoDatabase); demoStore = make(new PostgresWork(demoOpen), demoOpen); }
        }
        var app = builder.Build(); log = app.Logger;
        if (shut != null) app.Logger.LogError("ORBIT is shut: {Reason}", shut);
        else
        {
            // How the cases ORBIT raised are getting on. Turn on Always On in Azure, or the app may be asleep
            var stores = demoStore == null ? new[] { store } : new[] { store, demoStore };
            var following = new Timer(_ => { foreach (var one in stores) { try { one.FollowCases(DateTime.UtcNow); } catch (Exception e) { log.LogWarning("ORBIT couldn't follow the cases it raised: {Kind}", e.GetType().Name); } } }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
            app.Lifetime.ApplicationStopping.Register(() => following.Dispose());
            // Issue #91: scores the Snow Atlas readings the connector platform stored, every 15 minutes. Only once per reading. Then raises cases for new problems, if that's switched on
            if (open != null)
            {
                var scorer = new OrbitEngine(engineFolder);
                Func<OrbitStore, Npgsql.NpgsqlDataSource, bool> take = (one, from) => { try { one.TakeStored(StoredReadings.Read(from), scorer.ScoreStored, DateTime.UtcNow); one.RaiseNew(DateTime.UtcNow); return true; } catch (Exception e) { log.LogWarning("ORBIT couldn't finish taking in the stored readings: {Kind}", e.GetType().Name); return false; } };   // never its message, which could name a customer
                // Issue #565: each pass is recorded for the admin console, whose Run now starts the same pass within a minute. Never two at once
                var job = new ScheduledJob(open, ScheduledJob.StoredReadingsKey);
                Action pass = () => job.Run(() => take(store, open) & (demoStore == null || take(demoStore, demoOpen)));
                var stored = new Timer(_ => pass(), null, TimeSpan.FromMinutes(2), StoredReadings.Every);
                var asked = new Timer(_ => { if (job.Asked()) pass(); }, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
                app.Lifetime.ApplicationStopping.Register(() => { stored.Dispose(); asked.Dispose(); });
            }
            foreach (var feed in feeds) app.Lifetime.ApplicationStopping.Register(feed.Dispose);
            if (open != null) app.Lifetime.ApplicationStopped.Register(open.Dispose);
            if (demoOpen != null) app.Lifetime.ApplicationStopped.Register(demoOpen.Dispose);
        }

        // Runs for every request, before anything else. The order is the protection
        app.Use(async (c, next) =>
        {
            var h = c.Response.Headers;
            h["Content-Security-Policy"] = "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; media-src 'self'; font-src 'self'; connect-src 'self'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";
            h["Strict-Transport-Security"] = "max-age=31536000"; h["X-Content-Type-Options"] = "nosniff"; h["X-Frame-Options"] = "DENY"; h["Referrer-Policy"] = "no-referrer";
            h["Cache-Control"] = "no-cache";   // keep a copy, but ask each time whether it has changed, so an update never mixes old and new pages
            // Issue #38: Azure's probes. Live never touches the database, so a database blip doesn't restart ORBIT; ready checks it can be reached
            if (c.Request.Path == "/health/live") { await Say(c, 200, "up"); return; }
            if (c.Request.Path == "/health/ready") { bool up = await Reachable(open); c.Response.Headers["Cache-Control"] = "no-store"; await Say(c, up ? 200 : 503, up ? "up" : "down"); return; }
            if (c.Request.Path == "/health" || c.Request.Path == "/healthz") { await Say(c, 200, "ok"); return; }   // for Azure to see it's running. Says nothing else
            if (shut != null) { await Say(c, 503, "ORBIT isn't ready yet. Ask whoever looks after it."); return; }
            // SAMSync sign-in has ORBIT's own sign-in page, so the pages open first. They hold nothing but made-up customers: everything saved comes from /api, which checks
            if (samsync) { await next(c); return; }
            var visitor = Read(c.Request.Headers, tenant);
            if (visitor == null) { await Say(c, 401, "Sign in with your Softcat Microsoft account to open ORBIT."); return; }
            c.Items["visitor"] = visitor;
            await next(c);
        });

        // ORBIT's pages as one script and one stylesheet that browsers keep (PageBundle.cs). If that can't be made, the separate files still work, just slower
        PageBundle pages = null;
        if (shut == null) try { pages = PageBundle.Make(Path.Combine(web, "northstar"), signIn); } catch (Exception e) { app.Logger.LogError("ORBIT's pages couldn't be bundled, so they're sent separately: {Reason}", e.Message); }
        app.Use(async (c, next) =>
        {
            string path = c.Request.Path.Value;
            if (pages == null || !(HttpMethods.IsGet(c.Request.Method) || HttpMethods.IsHead(c.Request.Method)) || path == null || !path.StartsWith("/northstar/", StringComparison.Ordinal)) { await next(c); return; }
            string body = null, kind = null;
            if (path == "/northstar/index.html")
            {
                // Checked every time (no-cache, from above), but a browser that already has this one just hears "not changed".
                // ORBIT's front door compresses the page and so marks the tag weak (W/"..."), which is what browsers send back: both forms count
                c.Response.Headers.ETag = pages.Tag;
                if (c.Request.Headers.IfNoneMatch.ToString().Split(',').Any(t => { t = t.Trim(); return t == "*" || (t.StartsWith("W/", StringComparison.Ordinal) ? t.Substring(2) : t) == pages.Tag; })) { c.Response.StatusCode = 304; return; }
                body = pages.Html; kind = "text/html; charset=utf-8";
            }
            else if (path == "/northstar/" + pages.ScriptName) { body = pages.Script; kind = "text/javascript; charset=utf-8"; }
            else if (path == "/northstar/" + pages.StyleName) { body = pages.Style; kind = "text/css; charset=utf-8"; }
            if (body == null) { await next(c); return; }
            if (kind != "text/html; charset=utf-8") c.Response.Headers.CacheControl = "public, max-age=31536000, immutable";   // its name changes whenever what's in it does
            c.Response.ContentType = kind; if (HttpMethods.IsGet(c.Request.Method)) await c.Response.WriteAsync(body);   // HEAD: the headers only
        });

        var tries = SignInLimit.Make();
        app.Lifetime.ApplicationStopped.Register(tries.Dispose);
        app.MapGet("/", () => Results.Redirect("/northstar/index.html"));
        app.MapPost("/api", async (HttpContext c) =>
        {
            c.Response.Headers["Cache-Control"] = "no-store";
            // Only ORBIT's own pages can send this kind of request. Another website's page is stopped by the browser
            if (!(c.Request.ContentType ?? "").StartsWith("application/json", StringComparison.OrdinalIgnoreCase)) { await Say(c, 415, "That request wasn't understood."); return; }
            string body = await Body(c); if (body == null) { await Say(c, 413, "That's too big to save."); return; }
            // Before anything that costs a slow password check
            if (samsync && IsPasswordTry(body))
            {
                using (var lease = tries.AttemptAcquire(SignInLimit.CallerAddress(c)))
                    if (!lease.IsAcquired)
                    {
                        c.Response.StatusCode = 429; c.Response.Headers.RetryAfter = "60"; c.Response.ContentType = "application/json; charset=utf-8";
                        await c.Response.WriteAsync("{\"ok\":false,\"code\":\"rate_limited\",\"error\":\"Too many attempts from here. Wait a minute and try again.\"}"); return;
                    }
            }
            // Issue #140: live or demo, as the admin console says. Not knowing, or demo without a demo database, shows neither
            var mode = modes == null ? DataMode.Live : modes.Now();
            var chosen = mode == DataMode.Live ? store : mode == DataMode.Demo ? demoStore : null;
            if (modes != null) c.Response.Headers[DataModeHeader] = mode ?? "unknown";
            // Issue #784: a page still showing the other database must not save into this one. The header above makes it reload
            string shows = c.Request.Headers[DataModeHeader];
            string answer = chosen == null ? DataModeUnavailable
                : modes != null && !string.IsNullOrEmpty(shows) && shows != mode ? DataModeSwitched
                : await Task.Run(() => samsync ? WithSamSync(c, body, chosen, login, chosen == demoStore ? demoOpen : open) : chosen.Handle(body, (Visitor)c.Items["visitor"]));
            c.Response.ContentType = "application/json; charset=utf-8"; await c.Response.WriteAsync(answer);
        });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(web) });
        return app;
    }

    static bool IsPasswordTry(string body)
    {
        try { string op = Json.Str(Json.Read(body) as Dictionary<string, object>, "op"); return op == "signin" || op == "samsync.password"; }
        catch (Exception) { return false; }
    }

    // The same requests, with who's asking taken from SAMSync's cookie. Signing in and out are the two it handles itself, and Source health (from, the database it reads)
    static string WithSamSync(HttpContext c, string body, OrbitStore store, SamSyncLogin login, Npgsql.NpgsqlDataSource from)
    {
        try
        {
            Dictionary<string, object> q; try { q = Json.Read(body) as Dictionary<string, object>; } catch (Exception) { q = null; }
            string op = Json.Str(q, "op");
            // Out of reach of the page's own code, never sent to another site, and never over an unprotected connection (except on this PC, for testing)
            var rules = new CookieOptions { HttpOnly = true, Secure = c.Request.Host.Host != "localhost", SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true };
            if (op == "signout") { c.Response.Cookies.Delete(SamSyncLogin.Cookie, rules); login.SignOut(c.Request.Cookies[SamSyncLogin.Cookie]); return "{\"ok\":true}"; }
            // Changing your own password from the menu. It's SAMSync's password, so ORBIT's service never sees it
            if (op == "samsync.password")
            {
                string why, kind, fresh; bool done = login.ChangePassword(c.Request.Cookies[SamSyncLogin.Cookie], Json.Str(q, "old"), Json.Str(q, "pass"), out why, out kind, out fresh);
                if (done) c.Response.Cookies.Append(SamSyncLogin.Cookie, fresh, rules);
                return done ? "{\"ok\":true}" : Json.Write(new Dictionary<string, object> { { "ok", false }, { "code", kind }, { "error", why } });
            }
            // Source health: admins only, as everywhere else in ORBIT (role Admin, see Follow in OrbitStore.cs)
            if (op == "sources")
            {
                var asking = login.Who(c.Request.Cookies[SamSyncLogin.Cookie]);
                return asking == null ? "{\"ok\":false,\"code\":\"signin\",\"error\":\"You've been signed out. Sign in again.\"}"
                    : asking.Role != "Admin" ? "{\"ok\":false,\"code\":\"denied\",\"error\":\"Only an ORBIT admin can do that.\"}" : SourceHealth.Read(from, DateTime.UtcNow);
            }
            if (op != "signin") return store.Handle(body, op == "status" ? null : login.Who(c.Request.Cookies[SamSyncLogin.Cookie]));
            // newPass is only sent when they're swapping a temporary password for their own (code "change" asks the page for it)
            string cookie, error, code; var who = login.SignIn(Json.Str(q, "email"), Json.Str(q, "pass"), out cookie, out error, out code, Json.Str(q, "newPass"));
            if (who == null) return Json.Write(new Dictionary<string, object> { { "ok", false }, { "code", code }, { "error", error ?? "" } });
            c.Response.Cookies.Append(SamSyncLogin.Cookie, cookie, rules);
            return store.Handle("{\"op\":\"enter\"}", who);
        }
        catch (Npgsql.NpgsqlException) { return "{\"ok\":false,\"code\":\"offline\",\"error\":\"ORBIT can't reach its database. Try again in a minute.\"}"; }
    }

    // An address a page may link to, or nothing. Only a whole https one will do
    static string Https(string s) { Uri at; return Uri.TryCreate((s ?? "").Trim(), UriKind.Absolute, out at) && at.Scheme == "https" ? at.AbsoluteUri : ""; }

    // Without a database (saved to files) there's nothing to wait for. Three seconds, so a stuck database fails the probe instead of hanging it
    static async Task<bool> Reachable(Npgsql.NpgsqlDataSource db)
    {
        if (db == null) return true;
        using var cut = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await using var connection = await db.OpenConnectionAsync(cut.Token); return true; } catch (Exception) { return false; }
    }
    static Task Say(HttpContext c, int code, string what) { c.Response.StatusCode = code; c.Response.ContentType = "text/plain; charset=utf-8"; return c.Response.WriteAsync(what); }

    // The whole request as text, or null if it's too big. Counted as it arrives, because the size it claims might not be true
    static async Task<string> Body(HttpContext c)
    {
        using (var all = new MemoryStream())
        {
            var some = new byte[16384]; int n;
            try { while ((n = await c.Request.Body.ReadAsync(some)) > 0) { if (all.Length + n > MaxRequest) return null; all.Write(some, 0, n); } }
            catch (BadHttpRequestException) { return null; }
            return Encoding.UTF8.GetString(all.ToArray());
        }
    }

    // Who Azure says this is, or null. Needs their Microsoft ID and the right company. CAREFUL: only safe behind Azure's sign-in, which is why Make checks it's on
    public static Visitor Read(IHeaderDictionary headers, string tenant)
    {
        var sent = headers["X-MS-CLIENT-PRINCIPAL"]; if (sent.Count != 1 || sent[0].Length > 100000) return null;
        Dictionary<string, object> who;
        try { who = Json.Read(Encoding.UTF8.GetString(Convert.FromBase64String(sent[0]))) as Dictionary<string, object>; } catch (Exception) { return null; }
        if (who == null || Json.Str(who, "auth_typ") != "aad") return null;
        var claims = Json.List(who, "claims");
        // Microsoft's claims come with a short name or a long one, depending on how the sign-in was set up
        Func<string[], string> claim = names => names.Select(n => claims.Where(x => Json.Str(x, "typ") == n).Select(x => Json.Str(x, "val")).FirstOrDefault()).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
        string id = claim(new[] { "http://schemas.microsoft.com/identity/claims/objectidentifier", "oid" }), from = claim(new[] { "http://schemas.microsoft.com/identity/claims/tenantid", "tid" });
        if (id == "" || !string.Equals(from, tenant, StringComparison.OrdinalIgnoreCase)) return null;
        return new Visitor { Id = id, Email = claim(new[] { "preferred_username", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/upn", "upn" }), Name = claim(new[] { "name" }) };
    }
}

// Makes sure only one ORBIT uses the saved file. Two at once would save over each other's work
public sealed class SavedFile : IDisposable
{
    FileStream held;
    // An update starts the new ORBIT while the old one is closing, so wait for it a while
    public void Take(string folder, int seconds = 60)
    {
        Directory.CreateDirectory(folder);
        for (int i = 0; ; i++)
        {
            try { held = new FileStream(Path.Combine(folder, "orbit.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return; }
            catch (IOException) { if (i >= seconds) throw new InvalidOperationException("Another ORBIT is using the saved file. Run one instance only, and set WEBSITE_DISABLE_OVERLAPPED_RECYCLING to 1"); }
            Thread.Sleep(1000);
        }
    }
    public void Dispose() { if (held != null) held.Dispose(); held = null; }
}
