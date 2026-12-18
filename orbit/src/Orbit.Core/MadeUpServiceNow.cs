// SAMPLE: the practice ServiceNow. It answers the same requests as the real one, for the fictional accounts and cases in demo/fake-servicenow/cases.json.
// It lives inside ORBIT, like MadeUpAtlas: nothing listens on the network and nothing is ever sent anywhere.
// A case raised here moves along by itself: New, then Work in Progress after an hour, then Closed after two days. When it was raised is part of its ID, so ORBIT can be
// restarted and still follow it. Leave cases.json out (build.ps1 -NoDemo) and there's no practice ServiceNow at all
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

public class MadeUpServiceNow : HttpMessageHandler
{
    // Names ending in .invalid can never exist on the internet
    public const string Address = "https://made-up-servicenow.invalid", Token = "practice";
    static readonly TimeSpan Started = TimeSpan.FromHours(1), Done = TimeSpan.FromDays(2);

    readonly object gate = new object();
    readonly Dictionary<string, string> accounts = new Dictionary<string, string>();   // name, then its 32-letter ID
    readonly List<Dictionary<string, string>> cases = new List<Dictionary<string, string>>();
    // For tests and Orbit.DevServer: what time it is here, whether it's broken, whether it makes a case but its answer gets lost, and how many it has been asked to make
    public Func<DateTime> Clock = () => DateTime.UtcNow;
    public int Broken; public bool LoseAnswer; public int Made;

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

    // KEEP IN STEP: the same IDs as demo/fake-servicenow/FakeServiceNow.ps1
#pragma warning disable CA5351 // only makes a made-up ID. It protects nothing
    static string Id(string s) { return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant(); }
#pragma warning restore CA5351

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage ask, CancellationToken stop)
    {
        string body = ask.Content == null ? "" : await ask.Content.ReadAsStringAsync(stop).ConfigureAwait(false); int code = 200; object answer;
        if (Broken > 0) { code = Broken; answer = Error(); }
        else if (ask.Headers.Authorization == null || ask.Headers.Authorization.Parameter != Token) { code = 401; answer = Error(); }
        else if (ask.RequestUri.AbsolutePath != "/api/now/table/sn_customerservice_case") { code = 400; answer = Error(); }
        else lock (gate) answer = ask.Method == HttpMethod.Post ? Make(body, ref code) : new Dictionary<string, object> { { "result", Find(HttpUtility.ParseQueryString(ask.RequestUri.Query)["sysparm_query"] ?? "").Select(Show).ToList() } };
        if (LoseAnswer && ask.Method == HttpMethod.Post) throw new HttpRequestException("lost");
        return new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(Json.Write(answer), Encoding.UTF8, "application/json") };
    }
    static Dictionary<string, object> Error() { return new Dictionary<string, object> { { "error", new Dictionary<string, object> { { "message", "no" } } }, { "status", "failure" } }; }

    object Make(string body, ref int code)
    {
        var q = Json.Read(body) as Dictionary<string, object>; string account = Json.Str(q, "account");
        if (!accounts.ContainsValue(account) || Json.Str(q, "short_description") == "") { code = 400; return Error(); }
        Made++;
        string id = ((uint)new DateTimeOffset(Clock()).ToUnixTimeSeconds()).ToString("x8", CultureInfo.InvariantCulture) + Id(account + "|" + Json.Str(q, "correlation_id") + "|" + Made + "|" + Clock().Ticks).Substring(0, 24);   // with the time, so a number is never used twice, even after a restart
        var row = new Dictionary<string, string> { { "sys_id", id }, { "account", account }, { "correlation_id", Json.Str(q, "correlation_id") }, { "assigned_to", Json.Str(q, "assigned_to") } };
        cases.Add(row); code = 201; return new Dictionary<string, object> { { "result", Show(Now(row)) } };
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

    // Questions are field=value or fieldINa,b,c, joined by ^. Like the real one, a part it doesn't understand is ignored
    List<Dictionary<string, string>> Find(string query)
    {
        var rows = cases.ToList();
        // Cases raised before ORBIT was restarted: only their ID is left, which is enough to say how they're doing
        var ids = Regex.Match(query, @"\Asys_idIN([0-9a-f,]+)\z");
        if (ids.Success) foreach (string id in ids.Groups[1].Value.Split(',')) if (id.Length == 32 && rows.All(c => c["sys_id"] != id) && Likely(id)) rows.Add(new Dictionary<string, string> { { "sys_id", id } });
        var found = rows.Select(Now).ToList();
        foreach (string part in Regex.Split(query, @"(?<!\^)\^(?!\^)"))
        {
            var m = Regex.Match(part, @"\A([a-z_]+)(IN|=)(.*)\z", RegexOptions.Singleline); if (!m.Success) continue;
            string field = m.Groups[1].Value, value = m.Groups[3].Value.Replace("^^", "^"); var any = m.Groups[2].Value == "IN" ? value.Split(',') : new[] { value };
            found = found.Where(c => { string v; return any.Contains(c.TryGetValue(field, out v) ? v : ""); }).ToList();
        }
        return found;
    }
    // Was this ID made here, by its time? Anything before 2026 or in the future wasn't
    bool Likely(string id) { long t = uint.Parse(id.Substring(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture); return t > 1767225600 && t <= new DateTimeOffset(Clock()).ToUnixTimeSeconds(); }

    static object Show(Dictionary<string, string> c) { return c.ToDictionary(f => f.Key, f => (object)new Dictionary<string, object> { { "value", f.Value }, { "display_value", f.Value } }); }
}
