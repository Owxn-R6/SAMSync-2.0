using System.Text.Json;
using Microsoft.Playwright;
using SamSyncOrbit.Connectors.Adapters;
using Xunit;

namespace SamSync.FlexeraCases.Tests;

public sealed class FlexeraCaseJobTests
{
    private static Func<string, string?> Env(Dictionary<string, string?> values)
        => name => values.TryGetValue(name, out var v) ? v : null;

    private static Dictionary<string, string?> Good() => new()
    {
        ["FLEXERA_COMMUNITY_USERNAME"] = "bot@example.com",
        ["FLEXERA_COMMUNITY_PASSWORD"] = "pa55-word",
        ["AUTO_ENGINE_URL"] = "https://ca-auto-engine-dev.internal.example",
        ["INTERNAL_SERVICE_KEY"] = "k",
    };

    [Fact]
    public void Settings_RequireTheSignInAndTheEngine()
    {
        var noUser = Good();
        noUser.Remove("FLEXERA_COMMUNITY_USERNAME");
        Assert.Null(JobSettings.FromEnvironment(Env(noUser)).Settings);

        var noEngine = Good();
        noEngine["AUTO_ENGINE_URL"] = "not a url";
        Assert.Null(JobSettings.FromEnvironment(Env(noEngine)).Settings);

        var (s, err) = JobSettings.FromEnvironment(Env(Good()));
        Assert.Null(err);
        Assert.Equal(JobSettings.DefaultCasesUrl, s!.CasesUrl.ToString());
        Assert.Equal(TimeSpan.FromMinutes(10), s.Timeout);
    }

    [Fact]
    public void Settings_RefuseACasesUrlOffTheSignInHosts()
    {
        var other = Good();
        other["FLEXERA_CASES_URL"] = "https://evil.example/s/case/Case/Default";
        Assert.Null(JobSettings.FromEnvironment(Env(other)).Settings);

        var http = Good();
        http["FLEXERA_CASES_URL"] = "http://community.flexera.com/s/case/Case/Default";
        Assert.Null(JobSettings.FromEnvironment(Env(http)).Settings);
    }

    [Fact]
    public void Settings_OnlyTrustHttpsSignInHosts_AndNeverPrintTheSignIn()
    {
        var s = JobSettings.FromEnvironment(Env(Good())).Settings!;
        Assert.True(s.IsSignInHost("https://flexerasoftware.my.site.com/Community/s/login/"));
        Assert.True(s.IsSignInHost("https://community.flexera.com/s/"));
        Assert.False(s.IsSignInHost("http://community.flexera.com/s/"));
        Assert.False(s.IsSignInHost("https://community.flexera.com.evil.example/s/"));
        Assert.False(s.IsSignInHost("https://evil.example/?u=community.flexera.com"));

        Assert.DoesNotContain("pa55-word", s.ToString());
        Assert.DoesNotContain("bot@example.com", s.ToString());
        Assert.Equal("user <username> pw ***", s.Scrub("user BOT@example.com pw pa55-word"));
    }

    [Fact]
    public void LoginPages_AreRecognised()
    {
        Assert.True(CaseCollector.IsLoginPage("https://flexerasoftware.my.site.com/Community/s/login/?ec=302"));
        Assert.True(CaseCollector.IsLoginPage("https://community.flexera.com/s/login"));
        Assert.False(CaseCollector.IsLoginPage("https://community.flexera.com/s/case/Case/Default"));
        Assert.False(CaseCollector.IsLoginPage("https://community.flexera.com/s/article/login-help"));
    }

    [Fact]
    public void EngineRequest_CarriesCasesOnlyWhenTheRunSucceeded_AndIsScrubbed()
    {
        var s = JobSettings.FromEnvironment(Env(Good())).Settings!;
        var (cases, _) = FlexeraCaseExtractor.Extract([FakeSite.AuraPage1]);

        using var ok = JsonDocument.Parse(JsonSerializer.Serialize(EngineClient.BuildRequest(s, true, "fine", cases)));
        Assert.Equal("FlexeraCommunity", ok.RootElement.GetProperty("platformType").GetString());
        Assert.Equal("cases", ok.RootElement.GetProperty("datasetKey").GetString());
        Assert.Equal(2, ok.RootElement.GetProperty("records").GetArrayLength());
        var first = ok.RootElement.GetProperty("records")[0];
        Assert.Equal("01000001", first.GetProperty("externalId").GetString());
        using var payload = JsonDocument.Parse(first.GetProperty("payloadJson").GetString()!);
        Assert.Equal("Agent not reporting", payload.RootElement.GetProperty("subject").GetString());

        using var failed = JsonDocument.Parse(JsonSerializer.Serialize(EngineClient.BuildRequest(s, false, "bad pa55-word", cases)));
        Assert.Equal(0, failed.RootElement.GetProperty("records").GetArrayLength());
        Assert.Equal("bad ***", failed.RootElement.GetProperty("message").GetString());
    }

    /// <summary>
    /// Drives the real browser code against a fake Flexera site (every request is answered locally, nothing leaves the machine):
    /// redirect to sign-in, sign in, read the case list's JSON, press "Load more".
    /// Runs only where a Chromium is available: set FLEXERA_TEST_CHROMIUM to its executable (CI does). Fails without it.
    /// </summary>
    [Fact]
    public async Task Collector_SignsInAndReadsTheCaseListFromAFakeSite()
    {
        var chromium = TestEnvironment.Chromium;

        var env = Good();
        env["FLEXERA_MAX_SCROLLS"] = "5";
        var settings = JobSettings.FromEnvironment(Env(env)).Settings!;
        var site = new FakeSite("bot@example.com", "pa55-word");

        var result = await new CaseCollector(settings, chromium, site.ServeAsync).CollectAsync(CancellationToken.None);

        Assert.True(result.Succeeded, "collector: " + result.Message);
        Assert.True(site.SignedIn);
        Assert.False(site.PasswordSeenOffSite);
        var (cases, saw) = FlexeraCaseExtractor.Extract(result.AuraBodies);
        Assert.True(saw);
        Assert.Equal(["01000001", "01000002", "01000003"], cases.Select(c => c.CaseNumber));
    }

    /// <summary>
    /// Flexera's real table: opens on the user's own open cases; the team's cases need "All Cases" + "All Company Cases",
    /// then 10 rows a page behind a "Show [10/30/100] entries" box and a Next link.
    /// </summary>
    [Fact]
    public async Task Collector_ShowsTheMostEntries_SoEveryCaseIsRead()
    {
        var chromium = TestEnvironment.Chromium;

        var env = Good();
        env["FLEXERA_MAX_SCROLLS"] = "3";
        var settings = JobSettings.FromEnvironment(Env(env)).Settings!;
        var site = new FakeSite("bot@example.com", "pa55-word") { ApexTable = true };

        var result = await new CaseCollector(settings, chromium, site.ServeAsync).CollectAsync(CancellationToken.None);

        Assert.True(result.Succeeded, "collector: " + result.Message);
        var (cases, saw) = FlexeraCaseExtractor.Extract(result.AuraBodies);
        Assert.True(saw);
        // The 19 team cases (the default view's own case is read on the way, and is a real case too).
        Assert.Equal(19, cases.Count(c => c.CaseNumber != "05099999"));
        Assert.DoesNotContain("own cases", result.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// If clicking the tick box does nothing, a script click on the input still ticks it. If nothing ticks it, the run reads the
    /// account's own cases and says so in its message, so a partial read never looks like a full one.
    /// </summary>
    [Theory]
    [InlineData("script", 19)]
    [InlineData("never", 0)]
    public async Task Collector_TicksAllCompanyCasesByScript_OrSaysItReadOnlyItsOwn(string tickBox, int teamCases)
    {
        var chromium = TestEnvironment.Chromium;

        var env = Good();
        env["FLEXERA_MAX_SCROLLS"] = "3";
        var settings = JobSettings.FromEnvironment(Env(env)).Settings!;
        var site = new FakeSite("bot@example.com", "pa55-word") { ApexTable = true, TickBox = tickBox };

        var result = await new CaseCollector(settings, chromium, site.ServeAsync).CollectAsync(CancellationToken.None);

        Assert.True(result.Succeeded, "collector: " + result.Message);
        var (cases, _) = FlexeraCaseExtractor.Extract(result.AuraBodies);
        Assert.Equal(teamCases, cases.Count(c => c.CaseNumber != "05099999"));
        Assert.Equal(teamCases == 0, result.Message.Contains("Couldn't tick \"All Company Cases\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Collector_WaitsForATabThatRendersLate()
    {
        var chromium = TestEnvironment.Chromium;

        var env = Good();
        env["FLEXERA_MAX_SCROLLS"] = "3";
        var settings = JobSettings.FromEnvironment(Env(env)).Settings!;
        var site = new FakeSite("bot@example.com", "pa55-word") { ApexTable = true, LateTabs = true };

        var result = await new CaseCollector(settings, chromium, site.ServeAsync).CollectAsync(CancellationToken.None);

        Assert.DoesNotContain("tab", result.Message, StringComparison.Ordinal);
        var (cases, _) = FlexeraCaseExtractor.Extract(result.AuraBodies);
        Assert.Equal(19, cases.Count(c => c.CaseNumber != "05099999"));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)] // only retried once
    public async Task Collector_LoadsTheViewOnceMore_WhenNoCaseDataComes(int emptyViews, bool sawData)
    {
        var chromium = TestEnvironment.Chromium;

        var env = Good();
        env["FLEXERA_MAX_SCROLLS"] = "3";
        env["FLEXERA_CASE_TAB"] = "none";
        env["FLEXERA_ALL_COMPANY_CASES"] = "false";
        var settings = JobSettings.FromEnvironment(Env(env)).Settings!;
        var site = new FakeSite("bot@example.com", "pa55-word") { EmptyViews = emptyViews };

        var result = await new CaseCollector(settings, chromium, site.ServeAsync).CollectAsync(CancellationToken.None);

        Assert.True(result.Succeeded, "collector: " + result.Message);
        Assert.Equal(sawData, FlexeraCaseExtractor.Extract(result.AuraBodies).SawCaseData);
        Assert.Equal(2, site.CaseListViews);
    }

    [Fact]
    public void Settings_ReadAllCompanyCasesOnTheAllCasesTab_ByDefault()
    {
        var s = JobSettings.FromEnvironment(Env(Good())).Settings!;
        Assert.Equal("All Cases", s.CaseTab);
        Assert.True(s.AllCompanyCases);

        var own = Good();
        own["FLEXERA_CASE_TAB"] = "none";
        own["FLEXERA_ALL_COMPANY_CASES"] = "false";
        var o = JobSettings.FromEnvironment(Env(own)).Settings!;
        Assert.Null(o.CaseTab);
        Assert.False(o.AllCompanyCases);
    }

    [Fact]
    public async Task Collector_ReportsAWrongPasswordWithoutLeakingIt()
    {
        var chromium = TestEnvironment.Chromium;

        var env = Good();
        env["FLEXERA_COMMUNITY_PASSWORD"] = "wrong-pass";
        var settings = JobSettings.FromEnvironment(Env(env)).Settings!;
        var site = new FakeSite("bot@example.com", "pa55-word") { LoginWaitMs = 0 };

        var result = await new CaseCollector(settings, chromium, site.ServeAsync).CollectAsync(CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.True(result.Message.Contains("refused"), "collector: " + result.Message);
        Assert.DoesNotContain("wrong-pass", result.Message);
        Assert.False(site.SignedIn);
    }
}

/// <summary>A fake Flexera Community: the case list redirects to a Salesforce-style sign-in, then loads cases over /s/sfsites/aura.</summary>
internal sealed class FakeSite(string username, string password)
{
    public bool SignedIn { get; private set; }
    public bool PasswordSeenOffSite { get; private set; }
    public int LoginWaitMs { get; init; }
    public bool ApexTable { get; init; }

    /// <summary>The tabs appear a few seconds after the page has gone quiet.</summary>
    public bool LateTabs { get; init; }

    /// <summary>How many loads of the case list, from the first, send no case data.</summary>
    public int EmptyViews { get; init; }
    public int CaseListViews { get; private set; }

    /// <summary>"label": clicking the tick box ticks it (like Flexera); "script": only a script click on the input does;
    /// "never": the box can't be ticked at all.</summary>
    public string TickBox { get; init; } = "label";

    public const string OwnCase = """{"actions":[{"state":"SUCCESS","returnValue":[{"Id":"500AA00000ABCD9999","CaseNumber":"05099999","Status_for_Portal__c":"Waiting On Swarming"}]}]}""";

    /// <summary>Flexera's real case table response: untagged Apex records, <paramref name="size"/> of 19 cases.</summary>
    public static string ApexPage(int size)
        => "{\"actions\":[{\"state\":\"SUCCESS\",\"returnValue\":[" + string.Join(",", Enumerable.Range(1, Math.Min(size, 19)).Select(i =>
            $"{{\"Id\":\"500AA00000ABCD{i:D4}\",\"CaseNumber\":\"0510{i:D4}\",\"Subject\":\"Case {i}\",\"Status_for_Portal__c\":\"Waiting On Customer\"}}")) + "]}]}";

    public const string AuraPage1 = """
        while(1);
        {"actions":[{"state":"SUCCESS","returnValue":{"records":{"records":[
          {"apiName":"Case","id":"500A1","fields":{
            "CaseNumber":{"value":"01000001","displayValue":null},
            "Subject":{"value":"Agent not reporting","displayValue":null},
            "Status":{"value":"Open","displayValue":"Open"},
            "Priority":{"value":"P2","displayValue":"P2 - High"},
            "CreatedDate":{"value":"2026-12-01T09:00:00.000Z","displayValue":"01/12/2026"},
            "LastModifiedDate":{"value":"2026-12-15T10:00:00.000Z","displayValue":"15/12/2026"},
            "Account":{"value":{"apiName":"Account","fields":{"Name":{"value":"Example Ltd"}}},"displayValue":"Example Ltd"}}},
          {"apiName":"Case","id":"500A2","fields":{
            "CaseNumber":{"value":"01000002"},
            "Subject":{"value":"Licence import fails"},
            "Status":{"value":"Closed"},
            "IsClosed":{"value":true}}}
        ]}}}]}
        """;

    public const string AuraPage2 = """
        {"actions":[{"state":"SUCCESS","returnValue":{"result":[
          {"attributes":{"type":"Case"},"Id":"500A3","CaseNumber":"01000003","Subject":"Upgrade question","Status":"New",
           "LastModifiedDate":"2026-12-16T08:00:00.000Z","Account":{"Name":"Example Ltd"}}]}}]}
        """;

    private const string CasesUrl = "https://community.flexera.com/s/case/Case/Default";
    private const string LoginUrl = "https://flexerasoftware.my.site.com/Community/s/login/?ec=302";

    public async Task ServeAsync(IBrowserContext context)
    {
        await context.RouteAsync("**/*", async route =>
        {
            var req = route.Request;
            var url = new Uri(req.Url);
            var post = req.PostData ?? string.Empty;
            if (!url.Host.EndsWith("flexera.com", StringComparison.Ordinal) && !url.Host.EndsWith("my.site.com", StringComparison.Ordinal) &&
                post.Contains(password, StringComparison.Ordinal))
            {
                PasswordSeenOffSite = true;
            }

            if (url.Host == "community.flexera.com" && url.AbsolutePath == "/s/case/Case/Default")
            {
                if (!SignedIn)
                {
                    await Redirect(route, LoginUrl);
                    return;
                }
                CaseListViews++;
                await route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = ApexTable ? CasesPageHtml() : CasesHtml });
                return;
            }

            if (url.Host == "flexerasoftware.my.site.com" && url.AbsolutePath == "/Community/s/login/")
            {
                await route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = LoginHtml });
                return;
            }

            if (url.Host == "flexerasoftware.my.site.com" && url.AbsolutePath == "/Community/s/signin" && req.Method == "POST")
            {
                var form = System.Web.HttpUtility.ParseQueryString(post);
                if (form["u"] == username && form["p"] == password)
                {
                    SignedIn = true;
                    await Redirect(route, CasesUrl);
                }
                else
                {
                    await Redirect(route, LoginUrl + "&error=1");
                }
                return;
            }

            if (url.Host == "community.flexera.com" && url.AbsolutePath == "/s/sfsites/aura")
            {
                var size = System.Web.HttpUtility.ParseQueryString(url.Query)["size"];
                var body = size == "own" ? OwnCase : size is not null ? ApexPage(int.Parse(size)) : url.Query.Contains("page=2", StringComparison.Ordinal) ? AuraPage2 : AuraPage1;
                if (CaseListViews <= EmptyViews)
                {
                    body = """{"actions":[]}""";
                }
                await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = body });
                return;
            }

            await route.FulfillAsync(new() { Status = 404, Body = "not found" });
        });
    }

    private const string LateTabsScript = """
        <script>
          const tabs = document.querySelector('[role=tablist]'), tabsAt = tabs.nextSibling;
          tabs.remove();
          setTimeout(() => document.body.insertBefore(tabs, tabsAt), 4000);
        </script></body>
        """;

    private string CasesPageHtml() => LateTabs ? TickBoxHtml().Replace("</body>", LateTabsScript, StringComparison.Ordinal) : TickBoxHtml();

    private string TickBoxHtml() => TickBox switch
    {
        "script" => ApexCasesHtml.Replace(" for=\"cb\"", string.Empty, StringComparison.Ordinal),
        "never" => ApexCasesHtml.Replace("<input type=\"checkbox\"", "<input type=\"checkbox\" onclick=\"return false\"", StringComparison.Ordinal),
        _ => ApexCasesHtml,
    };

    // Salesforce moves between pages with script; an HTTP 302 from a routed request also trips up Chromium behind a proxy.
    private static Task Redirect(IRoute route, string to)
        => route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = $"<script>location.replace('{to}')</script>" });

    private const string LoginHtml = """
        <html><body><h1>Sign In</h1>
        <form method="post" action="/Community/s/signin">
          <label for="u">Username</label><input id="u" name="u">
          <label for="p">Password</label><input id="p" name="p" type="password">
          <button type="submit">Sign in</button>
        </form></body></html>
        """;

    // Like the real page: opens on "Open Cases" with only the user's own case; the 19 need "All Cases" + "Filter" + "All Company Cases" + Apply.
    private const string ApexCasesHtml = """
        <html><body><h1>My Cases</h1>
        <div role="tablist"><button role="tab" onclick="tab='open'">Open Cases</button><button role="tab" onclick="tab='all'">All Cases</button></div>
        <a href="javascript:void(0);" onclick="openFilter()">Filter</a>
        <div id="panel"></div>
        <template id="filters"><div class="slds-box defineFilterBorder">
        <div class="slds-grid"><div class="slds-size_4-of-12"><div><span class="labelClass"><b>Escalated</b></span></div></div>
          <div class="slds-size_8-of-12"><fake-input id="esc"></fake-input></div></div>
        <div class="slds-grid"><div class="slds-size_4-of-12"><div><span class="labelClass"><b>All Company Cases</b></span></div></div>
          <div class="slds-size_8-of-12"><fake-input id="co"></fake-input></div></div>
        <button onclick="load(document.getElementById('size').value)">Apply Filters</button>
        </div></template>
        <script>
          // Like lightning-input variant="label-hidden": the checkbox is in a shadow root, clipped out of sight, and the visible tick box
          // is its label's span.slds-checkbox_faux, so a click aimed at the input itself lands on nothing.
          customElements.define('fake-input', class extends HTMLElement {
            constructor() { super(); const r = this.attachShadow({ mode: 'open' });
              r.innerHTML = '<span style="position:relative;display:inline-block"><input type="checkbox" id="cb" style="position:absolute;width:1px;height:1px;margin:-1px;border:0;padding:0;overflow:hidden;clip:rect(0 0 0 0);left:-10000px"><label class="slds-checkbox__label" for="cb"><span class="slds-checkbox_faux" style="display:inline-block;width:16px;height:16px;border:1px solid #999"></span></label></span>'; }
            get checked() { return this.shadowRoot.querySelector('input').checked; }
          });
          // Like aura:if, the filter panel isn't in the page until "Filter" is clicked.
          function openFilter() { setTimeout(() => document.getElementById('panel').replaceChildren(document.getElementById('filters').content.cloneNode(true)), 300); }
        </script>
        <label>Show <select id="size" onchange="load(this.value)"><option>10</option><option>30</option><option>100</option></select> entries</label>
        <div id="list"></div><a href="#" class="disabled" aria-disabled="true">Next</a>
        <script>
          var tab = 'open';
          async function load(n) {
            const co = document.getElementById('co'), esc = document.getElementById('esc');
            const all = tab === 'all' && co !== null && co.checked && !esc.checked;
            const r = await fetch('/s/sfsites/aura?r=1&other.MyCaseFilter_Apex.getFilteredData_Apex=1&size=' + (all ? n : 'own'), { method: 'POST', body: 'message=x' });
            document.getElementById('list').innerText = (await r.text()).length;
          }
          load(10);
        </script></body></html>
        """;

    private const string CasesHtml = """
        <html><body><h1>My Cases</h1><div id="list"></div>
        <button id="more" style="display:none" onclick="load(2)">Load More</button>
        <script>
          async function load(n) {
            const r = await fetch('/s/sfsites/aura?r=' + n + '&page=' + n, { method: 'POST', body: 'message=x' });
            document.getElementById('list').innerText += (await r.text()).length + ' ';
            document.getElementById('more').style.display = n === 1 ? 'inline' : 'none';
          }
          load(1);
        </script></body></html>
        """;
}
