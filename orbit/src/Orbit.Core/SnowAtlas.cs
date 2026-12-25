// SNOW ATLAS CONNECTOR (read-only). Collects everything the technical health score needs for one customer.
// Works the same against real Snow Atlas (https://<region>.snowsoftware.io) and ORBIT's made-up one (MadeUpAtlas.cs).
// Every call is a GET except the sign-in. Counts, names of Extenders/connectors and agent versions only: no device names are kept.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// What went wrong with a call. Status 0 = no answer at all
public class AtlasException : Exception
{
    public readonly int Status;
    public AtlasException(string message, int status) : base(message) { Status = status; }
}

public class SnowAtlas : IDisposable
{
    // Our own words for two problems Snow Atlas doesn't give a number for. Reason() turns them into something readable
    const string BadClient = "BAD_CLIENT", NotJson = "NOT_JSON";
    // Kinds of "no answer" (status 0), so the message says which one happened
    const string TimedOut = "TIMED_OUT", NoDns = "NO_DNS", NoConnect = "NO_CONNECT", NoTls = "NO_TLS", Dropped = "DROPPED", Unreachable = "UNREACHABLE";
    readonly string baseUrl, tenant, client, secret, latestUrl;
    // Snow Atlas limits how fast it can be asked, so ORBIT leaves a gap between calls
    readonly int spacingMs;
    // How long one call to Snow Atlas may take
    const int CallSeconds = 30;
    readonly CancellationToken stop;
    readonly HttpClient http;
    string token;
    DateTime tokenUntil;

    // latestUrl: Flexera's public list that says which Extender release is newest. spacingMs: a pause after each call
    // madeUp: answers instead of the network, for the made-up customers. Leave it out for a real one
    public SnowAtlas(string baseUrl, string tenant, string client, string secret, string latestUrl, int spacingMs, CancellationToken stop, HttpMessageHandler madeUp = null)
    {
        this.baseUrl = baseUrl; this.tenant = tenant; this.client = client; this.secret = secret; this.latestUrl = latestUrl; this.spacingMs = spacingMs; this.stop = stop;
        // Redirects aren't followed, so a customer's key and token only ever go to the address ORBIT was given
        // and a website certificate that has been cancelled is refused
        http = madeUp != null ? new HttpClient(madeUp, false) { Timeout = Timeout.InfiniteTimeSpan } : new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() { http.Dispose(); }

    // ------------------------------------------------------------ calls

    // Snow Atlas rate-limits by IP as well as by client, so a "slow down" (429) is waited out, twice at most.
    // No answer at all (a slow read, a dropped connection) is tried once more: one blip shouldn't lose a whole reading
    // Every call goes through here. make builds the request again for each try, because .NET can't send the same one twice
    string Send(Func<HttpRequestMessage> make, int seconds)
    {
        bool retried = false;
        for (int attempt = 0; ; attempt++)
        {
            int wait = 0;
            AtlasException none;
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(seconds));
                try
                {
                    using (var ask = make())
                    using (var answer = http.SendAsync(ask, limit.Token).GetAwaiter().GetResult())
                    {
                        int code = (int)answer.StatusCode;
                        if (answer.IsSuccessStatusCode) return answer.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        if (code != 429 || attempt >= 2) throw new AtlasException("HTTP " + code, code);
                        wait = 10;
                        IEnumerable<string> after; int n;
                        if (answer.Headers.TryGetValues("Retry-After", out after) && int.TryParse(after.First(), out n) && n > 0) wait = n;
                        if (wait > 60) throw new AtlasException("HTTP " + code, code);
                        none = null;
                    }
                }
                catch (HttpRequestException e) { none = new AtlasException(Kind(e), 0); }
                catch (OperationCanceledException) { stop.ThrowIfCancellationRequested(); none = new AtlasException(TimedOut, 0); }
            }
            if (none != null)
            {
                // A wrong address or a refused certificate won't fix itself in two seconds
                if (retried || none.Message == NoDns || none.Message == NoTls) throw none;
                retried = true; wait = 2;
            }
            Pause(wait * 1000);
        }
    }

    // Which kind of "no answer" it was. Only the kind is kept: the exception text can hold the address
    static string Kind(HttpRequestException e)
    {
        switch (e.HttpRequestError)
        {
            case HttpRequestError.NameResolutionError: return NoDns;
            case HttpRequestError.ConnectionError: return NoConnect;
            case HttpRequestError.SecureConnectionError: return NoTls;
            case HttpRequestError.ResponseEnded: return Dropped;
            default: return Unreachable;
        }
    }

    void Pause(int ms) { if (ms > 0 && stop.WaitHandle.WaitOne(ms)) stop.ThrowIfCancellationRequested(); }

    // Sign in with the customer's application registration (OAuth2 client credentials). The token is reused until 2 minutes before it ends
    string Token()
    {
        if (token != null && tokenUntil > DateTime.UtcNow.AddMinutes(2)) return token;
        string body = "grant_type=client_credentials&client_id=" + Uri.EscapeDataString(client) + "&client_secret=" + Uri.EscapeDataString(secret), text;
        try
        {
            text = Send(() => new HttpRequestMessage(HttpMethod.Post, baseUrl + "/idp/api/connect/token") { Content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded") }, CallSeconds);
        }
        catch (AtlasException e) { if (e.Status == 400 || e.Status == 401) throw new AtlasException(BadClient, e.Status); throw; }
        var r = Parse(text) as Dictionary<string, object>;
        if (r == null || Json.Str(r, "access_token") == "") throw new AtlasException(BadClient, 0);
        int life;
        if (!int.TryParse(Json.Str(r, "expires_in"), out life) || life <= 0) life = 3600;
        token = Json.Str(r, "access_token"); tokenUntil = DateTime.UtcNow.AddSeconds(life);
        return token;
    }

    // Asks for one thing. TO READ SOMETHING NEW: add a call like the ones below, use it in Snapshot in its own Part(...), add a Step to Test if it needs a new permission, then use it in TechHealth.cs
    object Get(string pathQuery)
    {
        string t = Token();
        object r = Parse(Send(() =>
        {
            var ask = new HttpRequestMessage(HttpMethod.Get, baseUrl + pathQuery);
            ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t);
            ask.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return ask;
        }, CallSeconds));
        Pause(spacingMs);
        return r;
    }

    static object Parse(string text)
    {
        object r;
        try { r = Json.Read(text); } catch (Exception) { r = null; }
        if (!(r is Dictionary<string, object>) && !(r is object[])) throw new AtlasException(NotJson, 0);
        return r;
    }

    // Snow Atlas's APIs wrap their lists differently: a bare list, "items" or "value"
    static List<Dictionary<string, object>> Items(object r)
    {
        var d = r as Dictionary<string, object>;
        object list = r;
        if (d != null && !d.TryGetValue("items", out list)) d.TryGetValue("value", out list);
        return Json.List(list);
    }

    // How many devices match. It asks for one device and reads the total, so it's quick however many there are
    int? Count(string filter)
    {
        var r = Get("/api/sam/estate/v1/computers?page_size=1&filter=" + Uri.EscapeDataString(filter)) as Dictionary<string, object>;
        return r == null ? null : Json.Int(Json.Dict(r, "pagination"), "total_items");
    }

    // The addresses ORBIT reads. If Snow Atlas changes one, this is the place to fix it
    string TenantPath { get { return Uri.EscapeDataString(tenant); } }
    List<Dictionary<string, object>> Apps() { return Items(Get("/idp/api/tenants/" + TenantPath + "/applications")); }
    List<Dictionary<string, object>> Extenders()
    {
        return Items(Get("/api/appmanagement/tenants/" + TenantPath + "/clients")).Where(x => { string t = Json.Str(x, "applicationType"); return t == "" || t == "0" || Same(t, "extender"); }).ToList();
    }
    List<Dictionary<string, object>> Connectors() { return Items(Get("/api/saas/system-management/v1/connectors")); }
    // Licences, for SAMSync's account products (issue #435). Flexera's "SAM: Licenses" API v1.8.0, scope sam.license.r:
    // https://github.com/SnowSoftware/snowatlas-integrations/blob/main/api_specifications/licenses.yaml
    // CAREFUL: these are every licence record the customer manages in SAM, not only their Snow Atlas platform subscription,
    // which Flexera documents no API for. So it's only read when ReadLicences is on
    public const string LicencesPath = "/api/sam/v1/licenses";
    List<Dictionary<string, object>> Licences()
    {
        var all = new List<Dictionary<string, object>>();
        for (int page = 1; page <= ListPages; page++)
        {
            var r = Get(LicencesPath + "?page_size=" + ListSize + "&page_number=" + page);
            var list = Items(r); all.AddRange(list);
            int? pages = Json.Int(Json.Dict(r as Dictionary<string, object>, "pagination"), "total_pages");
            if (list.Count == 0 || (pages != null ? page >= pages : list.Count < ListSize)) break;
        }
        return all;
    }
    // Issue #548: each licensed application's compliance summary (same API and scope), for Sync's licence positions:
    // licensesPurchased and licenseRequirement summed over the application's metrics.
    // shortcut: only the first ComplianceApps applications are read, to bound the calls; page through them if a customer ever has more
    public const string CompliancePath = "/api/sam/v1/compliance/summary/";
    const int ComplianceApps = 50;
    List<Dictionary<string, object>> Compliance(IEnumerable<Dictionary<string, object>> licences)
    {
        Func<List<Dictionary<string, object>>, string, int?> sum = (items, k) => items.Any(i => Json.Int(i, k) != null) ? items.Sum(i => Json.Int(i, k) ?? 0) : (int?)null;
        return licences.Select(l => Json.Str(l, "application")).Where(a => a != "").Distinct().Take(ComplianceApps).Select(a =>
        {
            var items = Items(Get(CompliancePath + Uri.EscapeDataString(a)));
            return new Dictionary<string, object> { { "application", a }, { "purchased", sum(items, "licensesPurchased") }, { "required", sum(items, "licenseRequirement") } };
        }).ToList();
    }
    // Off unless the caller turns it on: SAMSync's connector does for the made-up Snow Atlas, and for real tenants only with SNOW_ATLAS_LICENCES_ENABLED
    public bool ReadLicences;
    string ContainerHealth(Dictionary<string, object> app) { return Json.Str(Get("/api/sam/containers/health/v1/connectors/" + Uri.EscapeDataString(Json.Str(app, "clientId"))) as Dictionary<string, object>, "status"); }
    static bool IsContainer(Dictionary<string, object> app) { return Same(Json.Str(app, "applicationType"), "containeragent"); }
    // The first of these fields that has a value, or null
    static string First(Dictionary<string, object> x, params string[] keys) { foreach (var k in keys) { string v = Json.Str(x, k); if (v != "") return v; } return null; }
    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    static string Iso(DateTime d) { return d.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture); }

    // Problems in words people can act on. These show in Sources, so never add the address, the key or Snow Atlas's own reply
    static string Reason(AtlasException e)
    {
        if (e.Message == BadClient) return "Client ID or secret not accepted.";
        if (e.Message == NotJson) return "That address answered, but it isn't Snow Atlas.";
        if (e.Status == 401 || e.Status == 403) return "Not allowed: add this read permission to ORBIT's app registration.";
        if (e.Status == 404) return "Not found at this address.";
        if (e.Status == 429) return "Snow Atlas asked ORBIT to slow down; tried again next time.";
        if (e.Status > 0) return "Snow Atlas answered HTTP " + e.Status + ".";
        switch (e.Message)
        {
            case TimedOut: return "Couldn't reach Snow Atlas: it didn't answer within " + CallSeconds + " seconds, twice.";
            case NoDns: return "Couldn't reach Snow Atlas: its address couldn't be looked up (DNS).";
            case NoConnect: return "Couldn't reach Snow Atlas: the connection was refused or failed, twice.";
            case NoTls: return "Couldn't reach Snow Atlas: the secure connection failed (certificate check).";
            case Dropped: return "Couldn't reach Snow Atlas: it closed the connection without answering, twice.";
            default: return "Couldn't reach Snow Atlas.";
        }
    }

    // ------------------------------------------------------------ the connection test

    // Signs in, then reads one page from each API ORBIT uses. Each step says what it found, or what to fix.
    // state: ok | bad | skip (nothing there to read). must = ORBIT can't work without it
    public List<Dictionary<string, object>> Test()
    {
        var steps = new List<Dictionary<string, object>>();
        token = null;   // always a fresh sign-in, never a remembered one
        if (!Step(steps, "Sign in", "", true, () => { Token(); return "Client ID and secret accepted"; })) return steps;
        Step(steps, "Devices and scans", "sam.computer.r", true, () => Words.Number(Count("status -eq \"Active\"") ?? 0) + " active devices");
        var apps = new List<Dictionary<string, object>>();
        Step(steps, "Extender names", "id.applications.r", false, () => { apps = Apps(); return apps.Count + " application registrations"; });
        Step(steps, "Extenders", "appmanagement.clients.r", false, () =>
        {
            var x = Extenders();
            return Found(x.Count, "Extender", x.Select(e => NameOf(apps, Json.Str(e, "identityId"))));
        });
        Step(steps, "SaaS and cloud connectors", "saas.connectors.r", false, () => { var x = Connectors(); return Found(x.Count, "connector", x.Select(c => Json.Str(c, "name"))); });
        Step(steps, "Container connectors", "sam.containers.health.r", false, () =>
        {
            var x = apps.Where(IsContainer).ToList();
            if (x.Count > 0) ContainerHealth(x[0]);
            return Found(x.Count, "connector", x.Select(a => Json.Str(a, "displayName")));
        });
        return steps;
    }

    // Runs one step of the test. A problem is written down and the rest still runs, so they see everything to fix in one go
    static bool Step(List<Dictionary<string, object>> steps, string name, string perm, bool must, Func<string> work)
    {
        string state = "ok", text;
        try
        {
            text = work();
            if (text == null) { state = "skip"; text = "None to read"; }
        }
        catch (AtlasException e)
        {
            state = "bad";
            if (e.Message == BadClient) text = Reason(e);
            else if (e.Status == 401 || e.Status == 403) text = "Not allowed. Add this read permission to the application registration in Snow Atlas.";
            else if (e.Status == 404 && (perm.Contains("clients") || perm.Contains("applications"))) text = "Snow Atlas doesn't recognise this tenant ID.";
            else if (e.Status == 0 && e.Message != NotJson) text = Reason(e) + " Check the region and this PC's connection.";
            else text = Reason(e);
        }
        steps.Add(new Dictionary<string, object> { { "name", name }, { "perm", perm }, { "must", must }, { "state", state }, { "text", text } });
        return state == "ok";
    }

    static string Found(int n, string one, IEnumerable<string> names)
    {
        if (n == 0) return null;
        return n + " " + one + (n == 1 ? "" : "s") + ": " + string.Join(", ", names.Where(x => !string.IsNullOrEmpty(x)).Take(4)) + (n > 4 ? "…" : "");
    }

    static string NameOf(List<Dictionary<string, object>> apps, string id)
    {
        var a = apps.FirstOrDefault(x => Json.Str(x, "id") == id);
        return a == null ? "" : Json.Str(a, "displayName");
    }

    // ------------------------------------------------------------ the reading

    // Everything the score needs, for one customer. A part that can't be read is left out, with its reason in "errors"
    public Dictionary<string, object> Snapshot(string id, string name, int days)
    {
        DateTime now = DateTime.UtcNow;
        var errors = new Dictionary<string, object>();
        var s = new Dictionary<string, object> { { "id", id }, { "name", name }, { "platform", "Snow Atlas" }, { "checkedAt", Iso(now) }, { "errors", errors } };

        // 1 + 2. Inventory: active devices, how many scanned lately, devices unseen for 90+ days, and the newest scan
        Part(errors, "inventory", () =>
        {
            s["total"] = Count("status -eq \"Active\"");
            // Counted for every window a customer can be set to, so changing the window never needs a new read
            // KEEP IN STEP: WINDOWS in technical-health.js, the choices people get
            var seen = new Dictionary<string, object>(); s["reportingDays"] = days; s["seen"] = seen;
            // CAREFUL: Snow Atlas's filter syntax: "-and" between brackets, and dates unquoted (a quoted date is a string, and it answers 400)
            foreach (int d in new[] { 7, 14, 30, days }.Distinct().OrderBy(d => d)) seen[d.ToString()] = Count("(status -eq \"Active\") -and (lastScanDate -ge " + Iso(now.AddDays(-d)) + ")");
            s["reporting"] = seen[days.ToString()];
            s["old90"] = Count("lastScanDate -lt " + Iso(now.AddDays(-90)));
            // Not every field can be sorted on. If Snow Atlas refuses this sort, the newest scan is left unknown rather than losing the counts
            s["newestScan"] = null;
            try
            {
                var newest = Items(Get("/api/sam/estate/v1/computers?page_size=1&sort=lastScanDate:desc")).FirstOrDefault();
                s["newestScan"] = newest == null ? null : Json.Str(newest, "lastScanDate");
            }
            catch (AtlasException e) when (e.Status == 400) { }
        });

        // 3. Extenders (the console's own API, undocumented): status, release and last heartbeat; named from the application registrations
        var apps = new List<Dictionary<string, object>>();
        Part(errors, "names", () => { apps = Apps(); });
        Part(errors, "extenders", () =>
        {
            s["extenders"] = Extenders().Select(x =>
            {
                var beat = Json.Dict(x, "lastHeartbeat"); string at = Json.Str(beat, "timestamp"), title = NameOf(apps, Json.Str(x, "identityId"));
                var release = Regex.Match(Json.Str(beat, "version").Trim(), @"^\d+\.\d+(\.\d+)?"); DateTime when;
                if (DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.None, out when) && when.Year < 2000) at = null;   // "never" comes back as year 1
                return new Dictionary<string, object> { { "name", title == "" ? "Extender" : title }, { "disabled", Json.Bool(x, "disabled") }, { "status", Json.Str(beat, "status") }, { "release", release.Success ? release.Value : null }, { "lastHeartbeat", at },
                    { "state", TechHealth.ExtenderState(Json.Str(beat, "status"), at, Json.Bool(x, "disabled"), now) } };
            }).ToList();
        });
        s["latestExtender"] = null;
        try { s["latestExtender"] = Json.Str(Parse(Send(() => new HttpRequestMessage(HttpMethod.Get, latestUrl), 15)) as Dictionary<string, object>, "version"); } catch (AtlasException) { }

        // 4. Connectors: SaaS/cloud (settings check + last sync), and container agents (health)
        Part(errors, "connectors", () =>
        {
            var all = Connectors().Select(x =>
            {
                var st = Json.Dict(x, "status"); string message = Json.Str(st, "aggregationStatusMessage");
                return new Dictionary<string, object> { { "name", Json.Str(x, "name") }, { "type", Json.Str(x, "connectorType") }, { "kind", "SaaS / cloud" },
                    { "settings", Word(Json.Str(st, "settingsStatus"), SettingsWords) }, { "sync", Word(Json.Str(st, "aggregationStatus"), SyncWords) }, { "lastSync", Json.Str(st, "lastAggregation") },
                    { "message", message == "" ? null : message.Substring(0, Math.Min(150, message.Length)) }, { "archived", Json.Bool(st, "archived") || Json.Bool(st, "deleted") } };
            }).ToList();
            foreach (var a in apps.Where(IsContainer))
            {
                string health; try { health = ContainerHealth(a); } catch (AtlasException) { health = "Not readable"; }
                all.Add(new Dictionary<string, object> { { "name", Json.Str(a, "displayName") }, { "type", "Container agent" }, { "kind", "Container" }, { "settings", null }, { "sync", health }, { "lastSync", null }, { "message", null }, { "archived", false } });
            }
            s["connectors"] = all;
        });

        // 5. Platform licences: reference, product, quantity and dates only. SAMSync turns each into a product on the account
        if (ReadLicences) Part(errors, "licences", () =>
        {
            s["licences"] = Licences().Select(x => new Dictionary<string, object> { { "ref", First(x, "id") }, { "product", First(x, "productDescription", "sku") },
                { "quantity", Json.Int(x, "quantity") }, { "start", First(x, "subscriptionValidFrom", "purchaseDate") }, { "end", First(x, "subscriptionValidTo") },
                { "vendor", First(x, "vendor") }, { "application", First(x, "applicationId") } }).ToList();
        });
        // 5b. What each licensed application needs against what was bought (issue #548). Only once the licences were read
        if (ReadLicences && s.ContainsKey("licences")) Part(errors, "compliance", () => { s["compliance"] = Compliance((List<Dictionary<string, object>>)s["licences"]); });

        // 6. Agent versions. Last, because it can take the most calls
        Part(errors, "agents", () => ReadAgents(s));
        return s;
    }

    // ------------------------------------------------------------ agent versions

    const int ListPages = 10, ListSize = 500, Lookups = 100, LookupSeconds = 60;

    // Counts per major.minor. Snow Atlas's published computer list has no agent version, only a device's own record does
    // (GET computers/{id}), so unless the list sends one, up to 100 devices spread across it are looked up one by one.
    // agentsNote says in words how complete the result is; agentsSampled that the counts are not the whole estate
    void ReadAgents(Dictionary<string, object> s)
    {
        var devices = ActiveDevices();
        var versions = new Dictionary<string, object>(); int found = 0, missing = 0;
        var systems = new Dictionary<string, object>();   // the same devices again, by operating system (AgentSystems.cs)
        Action<Dictionary<string, object>, string> add = (device, version) =>
        {
            var m = Regex.Match(version, @"^\s*(\d+)\.(\d+)");
            if (!m.Success) { missing++; return; }
            // Unix agents have their own support dates, so they're counted apart (key "unix 7.3")
            string key = (Regex.IsMatch(Json.Str(device, "operatingSystem"), @"\b(aix|solaris|hp-?ux|unix)\b", RegexOptions.IgnoreCase) ? "unix " : "") + m.Groups[1].Value + "." + m.Groups[2].Value;
            versions[key] = (versions.ContainsKey(key) ? (int)versions[key] : 0) + 1; found++;
            string system = AgentSystems.Name(Json.Str(device, "operatingSystem")); object had;
            var on = systems.TryGetValue(system, out had) ? (Dictionary<string, object>)had : new Dictionary<string, object>(); systems[system] = on;
            on[key] = (on.ContainsKey(key) ? (int)on[key] : 0) + 1;
        };

        if (devices.Any(x => VersionOf(x) != "")) foreach (var x in devices) add(x, VersionOf(x));
        else
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int step = Math.Max(1, (devices.Count + Lookups - 1) / Lookups);
            for (int i = 0; i < devices.Count && clock.Elapsed.TotalSeconds < LookupSeconds; i += step)
            {
                string id = Json.Str(devices[i], "id");
                if (id == "") { missing++; continue; }
                try
                {
                    var one = Get("/api/sam/estate/v1/computers/" + Uri.EscapeDataString(id)) as Dictionary<string, object>;
                    add(one, VersionOf(one));
                }
                catch (AtlasException e) when (e.Status == 404) { }                    // removed since it was listed
                catch (AtlasException) when (found + missing > 0) { break; }          // keep what has been read
            }
        }

        int looked = found + missing, total = Math.Max(Json.Int(s, "total") ?? 0, devices.Count);
        bool sampled = looked < total;
        var note = new List<string>();
        if (found == 0 && looked > 0) note.Add("Agent versions unknown: Snow Atlas gave none for the " + Words.Number(looked) + " devices checked.");
        else
        {
            if (sampled) note.Add("Agent versions come from a sample of " + Words.Number(looked) + " of " + Words.Number(total) + " active devices.");
            if (missing > 0) note.Add(Words.Number(missing) + " of the devices checked had no agent version.");
        }
        s["agents"] = versions; s["agentSystems"] = systems; s["agentsChecked"] = found; s["agentsSampled"] = sampled;
        s["agentsNote"] = note.Count == 0 ? null : string.Join(" ", note);
    }

    // The most recently scanned active devices, up to 5,000
    List<Dictionary<string, object>> ActiveDevices()
    {
        var all = new List<Dictionary<string, object>>(); string sort = "&sort=lastScanDate:desc";
        for (int page = 1; page <= ListPages; page++)
        {
            Func<object> read = () => Get("/api/sam/estate/v1/computers?page_size=" + ListSize + "&page_number=" + page + sort + "&filter=" + Uri.EscapeDataString("status -eq \"Active\""));
            object r;
            // Sorting isn't in the published API, so if it's refused the list is read in Snow Atlas's own order
            try { r = read(); } catch (AtlasException e) when (e.Status == 400 && sort != "") { sort = ""; r = read(); }
            var list = Items(r); all.AddRange(list);
            // Snow Atlas may give smaller pages than asked for, so its own page count comes first
            int? pages = Json.Int(Json.Dict(r as Dictionary<string, object>, "pagination"), "total_pages");
            if (list.Count == 0 || (pages != null ? page >= pages : list.Count < ListSize)) break;
        }
        return all;
    }

    static string VersionOf(Dictionary<string, object> device)
    {
        string v = Json.Str(device, "clientVersion");
        if (v == "") v = Json.Str(device, "agentVersion");
        return v != "" ? v : Json.Str(Json.Dict(device, "client"), "clientVersion");
    }

    // Snow Atlas sends these as numbers, counted from 0. CAREFUL: the order is the meaning, so never sort them
    static readonly string[] SettingsWords = { "Verified", "Verification failed", "Testing", "Verification internal failure", "Unknown" };
    static readonly string[] SyncWords = { "Running", "Finished", "Connection failure", "Internal failure", "Unknown" };
    static string Word(string v, string[] words) { int n; return int.TryParse(v, out n) && n >= 0 && n < words.Length ? words[n] : v; }
    // Runs one part of the reading. If Snow Atlas refuses it, the reason is kept and the other parts still count
    static void Part(Dictionary<string, object> errors, string name, Action work) { try { work(); } catch (AtlasException e) { errors[name] = Reason(e); } }
}
