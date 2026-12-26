// SAMPLE: the made-up Snow Atlas. It answers the same requests as the real one, with the fictional customers in demo/fake-atlas/scenarios.json.
// It lives inside ORBIT: nothing is started and nothing listens on the network, so it works the same on a PC, in Azure and in the tests.
// Leave scenarios.json out (build.ps1 -NoDemo) and it answers nothing.
// KEEP IN STEP: demo/fake-atlas/FakeAtlas.ps1, which the scripts that make the demo data still use
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

public class MadeUpAtlas : HttpMessageHandler
{
    // Names ending in .invalid can never exist on the internet, so nothing meant for the made-up one can end up anywhere real
    public const string Address = "https://made-up-atlas.invalid";
    // A made-up customer's key is worked out from their client ID, so no file has anything in it that looks like a key
    public static string KeyFor(string client) { return client.Replace("demo-", "demo-secret-"); }

    class Device { public double Hours; public string Status, Version, System; }
    class Customer { public Dictionary<string, object> About; public List<Device> Devices; }

    readonly Dictionary<string, Customer> customers = new Dictionary<string, Customer>();
    readonly string latestExtender;

    public MadeUpAtlas(string scenariosFile) : this((Dictionary<string, object>)Json.Read(File.ReadAllText(scenariosFile, Encoding.UTF8))) { }

    // all: scenarios.json's shape. Sync's demo feed (issue #561) makes one for the demo customers instead of reading the file
    public MadeUpAtlas(Dictionary<string, object> all)
    {
        latestExtender = Json.Str(all, "latestExtender");
        foreach (var t in Json.List(all, "tenants")) customers[Json.Str(t, "tenant")] = new Customer { About = t, Devices = Devices(t) };
    }

    static double Number(Dictionary<string, object> d, string k) { return d.ContainsKey(k) ? Convert.ToDouble(d[k], CultureInfo.InvariantCulture) : 0; }

    // The same devices every time, because the random numbers start from the customer's name. Only the dates move, so a reading never looks old
    // CAREFUL: the order the random numbers are taken in decides the result. Change it and every made-up score changes
#pragma warning disable CA5394 // these random numbers only make sample data. They protect nothing
    static List<Device> Devices(Dictionary<string, object> t)
    {
        long seed = 0; foreach (char c in Json.Str(t, "tenant")) seed = (seed * 31 + c) % 2147483647;
        var random = new Random((int)seed); var list = new List<Device>();
        var mix = Json.Dict(t, "agents").Select(x => new KeyValuePair<string, double>(x.Key, Convert.ToDouble(x.Value, CultureInfo.InvariantCulture))).ToList();
        double newest = Number(t, "newestScanHours"), unix = Number(t, "unixPct"); int devices = (int)Number(t, "devices"), reporting = (int)Math.Round(devices * Number(t, "reportingPct") / 100.0);
        for (int i = 0; i < devices + (int)Number(t, "old90"); i++)
        {
            var d = new Device { Status = "Active", System = "Windows 11 Enterprise" };
            if (i < reporting) d.Hours = i == 0 ? newest : newest + random.NextDouble() * (168 - newest - 1);   // seen in the last 7 days
            else if (i < devices) d.Hours = 24 * (8 + random.NextDouble() * 70);                                // not seen for 8 to 78 days
            else { d.Hours = 24 * (95 + random.NextDouble() * 150); if (random.NextDouble() < 0.5) d.Status = "Quarantined"; }   // over 90 days: should be cleaned up
            double pick = random.NextDouble(), sum = 0; string version = mix[mix.Count - 1].Key;
            foreach (var m in mix) { sum += m.Value; if (pick <= sum) { version = m.Key; break; } }
            if (unix > 0 && random.NextDouble() < unix) { version = Json.Str(t, "unixAgent"); d.System = "IBM AIX 7.3"; }
            else d.System = SystemFor(i, version);
            d.Version = version + "." + random.Next(0, 4); list.Add(d);
        }
        return list;
    }
#pragma warning restore CA5394

    // A system that really can run that agent, so an old server never has a new one. It comes from where the device is in the list, not a random number, so the made-up scores stay as they were
    // KEEP IN STEP: Get-MadeUpSystem in demo/fake-atlas/FakeAtlas.ps1
    static string SystemFor(int i, string version)
    {
        int at = i * 37 % 100;
        if (at < 58) return "Microsoft Windows 11 Enterprise";
        if (at < 74) return "Microsoft Windows Server 2022 Standard";
        if (at < 82) return version.StartsWith("26.", StringComparison.Ordinal) ? "Microsoft Windows Server 2019 Standard" : "Microsoft Windows Server 2012 R2 Standard";
        return at < 91 ? "macOS 15.2" : "Red Hat Enterprise Linux 9.4";
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage ask, CancellationToken stop)
    {
        string body = ask.Content == null ? "" : await ask.Content.ReadAsStringAsync(stop).ConfigureAwait(false); int code = 200; object answer;
        try { answer = Answer(ask, body, ref code); } catch (FormatException) { code = 400; answer = Error("invalid filter"); }
        return new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(Json.Write(answer), Encoding.UTF8, "application/json") };
    }

    static Dictionary<string, object> Make(params object[] pairs) { var d = new Dictionary<string, object>(); for (int i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1]; return d; }
    static Dictionary<string, object> Error(string what) { return Make("error", what); }

    object Answer(HttpRequestMessage ask, string body, ref int code)
    {
        string path = ask.RequestUri.AbsolutePath;
        if (path == "/idp/api/connect/token")
        {
            var form = HttpUtility.ParseQueryString(body); string client = form["client_id"] ?? "";
            var who = customers.Values.FirstOrDefault(x => Json.Str(x.About, "clientId") == client);
            if (form["grant_type"] != "client_credentials" || who == null || form["client_secret"] != KeyFor(client)) { code = 400; return Error("invalid_client"); }
            // The token says who it's for and when it was given, so every page of one reading agrees on the dates
            return Make("access_token", Json.Str(who.About, "tenant") + "|" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture), "token_type", "Bearer", "expires_in", 3600);
        }
        if (path == "/extender/Extender_version.json") return Make("version", latestExtender);

        var token = (ask.Headers.Authorization == null ? "" : ask.Headers.Authorization.Parameter ?? "").Split('|'); Customer c; long given;
        if (token.Length != 2 || !customers.TryGetValue(token[0], out c) || !long.TryParse(token[1], NumberStyles.None, CultureInfo.InvariantCulture, out given)) { code = 401; return Error("unauthorized"); }
        var now = new DateTime(given, DateTimeKind.Utc); var t = c.About;
        Func<double, string> ago = hours => now.AddHours(-hours).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        // Like the real one: an application registration can be missing a permission, and only answers for its own tenant
        string need = path.StartsWith("/api/sam/estate/") ? "sam.computer.r" : path.StartsWith(SnowAtlas.LicencesPath) || path.StartsWith(SnowAtlas.CompliancePath) ? "sam.license.r" : path.StartsWith("/idp/api/tenants/") ? "id.applications.r" : path.StartsWith("/api/appmanagement/") ? "appmanagement.clients.r"
            : path.StartsWith("/api/saas/") ? "saas.connectors.r" : path.StartsWith("/api/sam/containers/") ? "sam.containers.health.r" : "";
        if (t.ContainsKey("missing") && ((object[])t["missing"]).Contains(need)) { code = 403; return Error("forbidden"); }
        var m = Regex.Match(path, "/tenants/([^/]+)/");
        if (m.Success && Uri.UnescapeDataString(m.Groups[1].Value) != Json.Str(t, "tenant")) { code = 404; return Error("not found"); }

        if (path == "/api/sam/estate/v1/computers") return Computers(c, HttpUtility.ParseQueryString(ask.RequestUri.Query), now, ago);
        if (path.StartsWith("/idp/api/tenants/") && path.EndsWith("/applications"))
            return Make("items", Json.List(t, "extenders").Select(x => App(x, "extender")).Concat(Json.List(t, "containers").Select(x => App(x, "containeragent"))).ToList());
        if (path.StartsWith("/api/appmanagement/tenants/") && path.EndsWith("/clients"))
            return Make("items", Json.List(t, "extenders").Select(x => Make("identityId", "app-" + Json.Str(x, "name"), "applicationType", "extender", "disabled", Json.Bool(x, "disabled"),
                "lastHeartbeat", Make("status", Json.Str(x, "status"), "version", Json.Str(x, "release") + "+build-113", "timestamp", ago(Number(x, "heartbeatHours"))),
                "moduleHeartbeats", new[] { Make("moduleName", "Inventory", "heartbeat", Make("status", Json.Str(x, "status"), "version", Json.Str(x, "release"), "timestamp", ago(Number(x, "heartbeatHours")))) })).ToList());
        if (path == "/api/saas/system-management/v1/connectors")
            return Make("items", Json.List(t, "connectors").Select(x => Make("id", "con-" + Json.Str(x, "name"), "name", Json.Str(x, "name"), "connectorType", Json.Str(x, "type"),
                "status", Make("settingsStatus", (int)Number(x, "settings"), "aggregationStatus", (int)Number(x, "sync"), "lastAggregation", ago(Number(x, "lastSyncHours")),
                    "lastSettingsTest", ago(Number(x, "lastSyncHours")), "aggregationStatusMessage", Json.Str(x, "message")))).ToList());
        // Each licence's dates are counted from now, so the made-up ones never all run out
        if (path == SnowAtlas.LicencesPath)
            return Make("items", Json.List(t, "licences").Select(x => Make("id", Json.Str(x, "ref"), "productDescription", Json.Str(x, "product"), "sku", Json.Str(x, "ref"), "quantity", (int)Number(x, "quantity"), "isSubscription", true,
                "subscriptionValidFrom", ago(24 * Number(x, "startedDaysAgo")), "subscriptionValidTo", ago(-24 * Number(x, "endsInDays")), "status", "Active",
                "vendor", Json.Str(x, "vendor"), "applicationId", Json.Str(x, "application"))).ToList(),
                "pagination", Make("page_number", 1, "total_pages", 1));
        // Issue #548: an application's compliance summary from its licences: bought is their quantity, needed is their inUse
        if (path.StartsWith(SnowAtlas.CompliancePath))
        {
            var app = Uri.UnescapeDataString(path.Substring(SnowAtlas.CompliancePath.Length));
            var mine = Json.List(t, "licences").Where(x => Json.Str(x, "application") == app && app != "").ToList();
            return Make("items", mine.Count == 0 ? new List<Dictionary<string, object>>() : new List<Dictionary<string, object>>
                { Make("applicationId", app, "licensesPurchased", (int)mine.Sum(x => Number(x, "quantity")), "licenseRequirement", (int)mine.Sum(x => Number(x, "inUse"))) });
        }
        const string container = "/api/sam/containers/health/v1/connectors/";
        var one = path.StartsWith(container) ? Json.List(t, "containers").FirstOrDefault(x => "cid-" + Json.Str(x, "name") == Uri.UnescapeDataString(path.Substring(container.Length))) : null;
        if (one != null) return Make("status", Json.Str(one, "status"));
        code = 404; return Error("not found");
    }

    static Dictionary<string, object> App(Dictionary<string, object> x, string kind) { string n = Json.Str(x, "name"); return Make("id", "app-" + n, "clientId", "cid-" + n, "displayName", n, "applicationType", kind); }

    // Devices, with the same filtering, sorting and paging as the real one
    static object Computers(Customer c, System.Collections.Specialized.NameValueCollection q, DateTime now, Func<double, string> ago)
    {
        int size, page;
        if (!int.TryParse(q["page_size"], out size)) size = 25;
        if (!int.TryParse(q["page_number"], out page)) page = 1;
        size = Math.Clamp(size, 1, 1000); page = Math.Max(1, page);
        IEnumerable<Device> found = c.Devices;
        var clauses = Regex.Split(q["filter"] ?? "", @"\s+-and\s+").Where(x => x != "").ToList();
        foreach (string clause in clauses) { var keep = Filter(clause, now, clauses.Count > 1); found = found.Where(keep); }
        if (q["sort"] == "lastScanDate:desc") found = found.OrderBy(d => d.Hours);
        var all = found.ToList();
        return Make("items", all.Skip((page - 1) * size).Take(size).Select(d => Make("status", d.Status, "lastScanDate", ago(d.Hours), "clientVersion", d.Version, "operatingSystem", d.System)).ToList(),
            "pagination", Make("page_number", page, "page_size", size, "total_items", all.Count, "total_pages", (all.Count + size - 1) / size));
    }

    // Snow Atlas filters look like: (status -eq "Active") -and (lastScanDate -ge 2026-12-04T10:00:00Z)
    // Like the real one it answers 400 when the syntax is off: brackets are needed once there's -and, and a date in quotes is a string
    static Func<Device, bool> Filter(string clause, DateTime now, bool bracketed)
    {
        var m = Regex.Match(clause, bracketed
            ? "^\\s*\\(\\s*(\\w+)\\s+-(eq|ne|ge|gt|le|lt)\\s+(\"[^\"]*\"|[^\\s\"()]+)\\s*\\)\\s*$"
            : "^\\s*(\\w+)\\s+-(eq|ne|ge|gt|le|lt)\\s+(\"[^\"]*\"|[^\\s\"()]+)\\s*$");
        if (!m.Success) throw new FormatException();
        string field = m.Groups[1].Value, op = m.Groups[2].Value, raw = m.Groups[3].Value;
        bool quoted = raw.StartsWith("\"");
        string value = quoted ? raw.Substring(1, raw.Length - 2) : raw;
        Func<Device, int> compare;
        if (field == "lastScanDate")
        {
            if (quoted) throw new FormatException();
            var when = DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal); compare = d => now.AddHours(-d.Hours).CompareTo(when);
        }
        else if (field == "status") compare = d => string.Compare(d.Status, value, StringComparison.OrdinalIgnoreCase);
        else throw new FormatException();
        return d => { int x = compare(d); return op == "eq" ? x == 0 : op == "ne" ? x != 0 : op == "ge" ? x >= 0 : op == "gt" ? x > 0 : op == "le" ? x <= 0 : x < 0; };
    }
}
