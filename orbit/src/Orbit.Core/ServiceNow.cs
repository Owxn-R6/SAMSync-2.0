// SERVICENOW CASES: raises a case for a problem ORBIT found, and reads how it's getting on (Rob, 18 Dec 2026). OrbitStore decides who may, and keeps what comes back.
// Every case ORBIT raises has "ORBIT|<problem key>" in its correlation_id. That, with the customer's account, is how ORBIT finds its own cases again.
// It's built the way the real ServiceNow works (the Table API), but only talks to the practice one (MadeUpServiceNow.cs) until Softcat lets ORBIT write to the real one.
// TO MAKE IT REAL: RealCases, a way to sign in that keeps its key with IKeyLocker, the team's group and contacts by their ServiceNow IDs instead of names, and
// the customer's account ID from SAMSync (shared.accounts.servicenow_account_id). Agree all of it with Rob and Owen first: the customer gets an email for every case
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// What to put in a new case. Message is what the customer reads, Notes is only for Softcat
public class NewCase { public string Account, Issue, Title, Priority, Category, Group, AssignedTo, Contact, Message, Notes; }
// A case as ServiceNow has it now. Ended: when it was resolved or closed
public class SnCase { public string Id, Number, State, AssignedTo, Updated, Url; public bool Open; public DateTime? Ended; }
// Message is safe to show to people: it never has ServiceNow's own words in it, which could name a customer
public class ServiceNowException : Exception { public ServiceNowException(string message) : base(message) { } }

public class ServiceNow
{
    // CAREFUL: turning this on lets ORBIT write to Softcat's real ServiceNow. Only after Softcat has said yes
    const bool RealCases = false;
    const string Table = "sn_customerservice_case", Fields = "sys_id,number,state,active,assigned_to,account,correlation_id,sys_updated_on,resolved_at,closed_at", Mark = "ORBIT|";
    const int AtATime = 50, Seconds = 8;

    readonly string address; readonly HttpClient http; readonly Func<string> token; readonly MadeUpServiceNow practice;

    // The practice one, or null when its file isn't there (build.ps1 -NoDemo)
    public static ServiceNow Practice(string engineFolder)
    {
        string file = Path.Combine(engineFolder, "fake-servicenow", "cases.json");
        return File.Exists(file) ? new ServiceNow(MadeUpServiceNow.Address, () => MadeUpServiceNow.Token, new MadeUpServiceNow(file)) : null;
    }

    public ServiceNow(string address, Func<string> token, MadeUpServiceNow practice = null)
    {
        Uri at;
        if (practice == null && !RealCases) throw new InvalidOperationException("ORBIT only raises practice cases for now.");
        // A key can only ever go to a ServiceNow address
        if (practice == null ? !(Uri.TryCreate(address, UriKind.Absolute, out at) && at.Scheme == "https" && at.IsDefaultPort && at.UserInfo == "" && at.Host.EndsWith(".service-now.com", StringComparison.OrdinalIgnoreCase)) : address != MadeUpServiceNow.Address)
            throw new ArgumentException("That isn't a ServiceNow address.");
        this.address = address.TrimEnd('/'); this.token = token; this.practice = practice;
        // Redirects aren't followed, so the sign-in never goes anywhere else
        http = practice != null ? new HttpClient(practice, false) : new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true });
        http.Timeout = TimeSpan.FromSeconds(Seconds);
    }

    public MadeUpServiceNow IsPractice { get { return practice; } }

    // The open case ORBIT already has for this problem, or null. Asked before every new one, in case the last try got through but its answer didn't
    public SnCase Find(string account, string issue)
    {
        if (!IsId(account)) throw new ServiceNowException("ORBIT doesn't know this customer's ServiceNow account.");
        // correlation_id goes last, because a problem can have any name in it. ^ separates the parts, so one inside a name is doubled
        var rows = Rows(Ask(HttpMethod.Get, "?sysparm_query=" + Uri.EscapeDataString("account=" + account + "^active=true^correlation_id=" + (Mark + issue).Replace("^", "^^")) + Shape + "&sysparm_limit=10", null));
        // CAREFUL: ServiceNow ignores a part of a question it doesn't understand, and answers with everything. So the answer is checked too
        return rows.Where(r => Value(r, "account") == account && Value(r, "correlation_id") == Mark + issue).Select(Read).FirstOrDefault(c => c != null && c.Open);
    }

    public SnCase Raise(NewCase c)
    {
        if (!IsId(c.Account)) throw new ServiceNowException("ORBIT doesn't know this customer's ServiceNow account.");
        var made = Json.Dict(Ask(HttpMethod.Post, "?sysparm_input_display_value=true" + Shape, new Dictionary<string, object> { { "account", c.Account }, { "correlation_id", Mark + c.Issue }, { "short_description", c.Title }, { "priority", c.Priority }, { "category", c.Category },
            { "assignment_group", c.Group }, { "assigned_to", c.AssignedTo }, { "contact", c.Contact }, { "comments", c.Message }, { "work_notes", c.Notes } }), "result");
        var got = made == null ? null : Read(made);
        if (got == null) throw new ServiceNowException("ServiceNow's answer didn't make sense. Press Raise again: ORBIT looks for the case before making another.");
        return got;
    }

    // How these cases are now. One that isn't in the answer isn't in ServiceNow, or ORBIT can't see it
    public List<SnCase> Read(IEnumerable<string> ids)
    {
        var want = ids.Where(IsId).Distinct().ToList(); var all = new List<SnCase>();
        for (int i = 0; i < want.Count; i += AtATime)
            all.AddRange(Rows(Ask(HttpMethod.Get, "?sysparm_query=" + Uri.EscapeDataString("sys_idIN" + string.Join(",", want.Skip(i).Take(AtATime))) + Shape + "&sysparm_limit=" + AtATime, null)).Select(Read).Where(c => c != null && want.Contains(c.Id)));
        return all;
    }

    // Asks for each field's value and what people see for it, because a state is a number underneath
    const string Shape = "&sysparm_display_value=all&sysparm_exclude_reference_link=true&sysparm_fields=" + Fields;
    static bool IsId(string s) { return Regex.IsMatch(s ?? "", @"\A[0-9a-f]{32}\z"); }
    static List<Dictionary<string, object>> Rows(Dictionary<string, object> answer) { return Json.List(answer, "result"); }
    static string Value(Dictionary<string, object> row, string k) { return Json.Str(Json.Dict(row, k), "value"); }
    static string Seen(Dictionary<string, object> row, string k) { return Json.Str(Json.Dict(row, k), "display_value"); }

    SnCase Read(Dictionary<string, object> r)
    {
        string id = Value(r, "sys_id"), number = Value(r, "number"), state = Seen(r, "state");
        if (!IsId(id) || !Regex.IsMatch(number, @"\A[A-Z]{2,6}[0-9]{4,12}\z")) return null;
        // A resolved case still counts as active in ServiceNow, but the work is done
        bool over = Value(r, "active") == "false" || Regex.IsMatch(state, "^(Resolved|Closed|Cancell?ed)", RegexOptions.IgnoreCase);
        return new SnCase { Id = id, Number = number, State = state.Length > 60 ? state.Substring(0, 60) : state, AssignedTo = Seen(r, "assigned_to"), Updated = Value(r, "sys_updated_on"), Open = !over,
            Ended = over ? Time(Value(r, "resolved_at")) ?? Time(Value(r, "closed_at")) ?? Time(Value(r, "sys_updated_on")) : null, Url = practice != null ? "" : address + "/nav_to.do?uri=" + Table + ".do?sys_id=" + id };
    }

    // ServiceNow's times are UTC, like 2026-12-18 09:30:00
    static DateTime? Time(string s) { DateTime t; return DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t) ? t : (DateTime?)null; }

    Dictionary<string, object> Ask(HttpMethod how, string query, Dictionary<string, object> body)
    {
        try
        {
            using (var ask = new HttpRequestMessage(how, address + "/api/now/table/" + Table + query))
            {
                ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token()); ask.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                if (body != null) ask.Content = new StringContent(Json.Write(body), Encoding.UTF8, "application/json");
                using (var r = http.SendAsync(ask).GetAwaiter().GetResult())
                {
                    int code = (int)r.StatusCode;
                    if (code == 401) throw new ServiceNowException("ServiceNow didn't accept ORBIT's sign-in.");
                    if (code == 403) throw new ServiceNowException("ServiceNow won't let ORBIT do that.");
                    if (code == 429) throw new ServiceNowException("ServiceNow is busy. Try again in a minute.");
                    if (!r.IsSuccessStatusCode) throw new ServiceNowException("ServiceNow couldn't do that (HTTP " + code + ").");
                    var answer = Json.Read(r.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as Dictionary<string, object>;
                    if (answer == null || !answer.ContainsKey("result")) throw new ServiceNowException("ServiceNow's answer didn't make sense.");
                    return answer;
                }
            }
        }
        catch (ServiceNowException) { throw; }
        catch (HttpRequestException) { throw new ServiceNowException(NoAnswer); }
        catch (OperationCanceledException) { throw new ServiceNowException(NoAnswer); }
        catch (System.Text.Json.JsonException) { throw new ServiceNowException("ServiceNow's answer didn't make sense."); }
    }
    const string NoAnswer = "ServiceNow didn't answer. Try again: ORBIT looks for the case before making another.";
}
