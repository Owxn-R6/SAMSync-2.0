using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Orbit.Api.Controllers;
using Orbit.Api.Data;
using Xunit;

namespace Orbit.Api.Tests;

/// <summary>Runs Orbit.Api in local demo mode (no connection string): sample data in, edits kept in memory.</summary>
public sealed class OrbitApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    /// <summary>The only customers allowed in DemoData: fictional names. A real customer name here fails the build.</summary>
    private static readonly HashSet<string> FictionalCustomers = new(StringComparer.Ordinal)
    {
        "Contoso Pharma", "Fabrikam Bank", "Adatum Borough Council", "Proseware University", "Alpine Ski House", "Blue Yonder Airlines",
        "Margies Travel", "Tailwind Traders", "Contoso Motors Ltd", "University of Northwind", "Fabrikam Water Services",
        "Woodgrove Building Society", "Wide World University", "Litware Cleaning UK", "Contoso Retail", "Fabrikam Health",
        "Tailspin Councils", "Northwind Logistics",
    };

    private HttpClient Client()
    {
        var c = factory.CreateClient();
        c.DefaultRequestHeaders.Add("X-Dashboard", "1");
        return c;
    }

    [Fact]
    public async Task Health_reports_demo_mode_without_a_database()
    {
        var h = await Client().GetFromJsonAsync<JsonObject>("/api/health");
        Assert.Equal("ok", (string?)h!["status"]);
        Assert.Equal("memory", (string?)h["mode"]);
        Assert.Equal("not-configured", (string?)h["database"]);
    }

    [Fact]
    public async Task Every_screen_route_answers()
    {
        var c = Client();
        foreach (var route in new[] { "state", "settings", "tech", "engagement", "commercial", "trends", "analysts", "diagnostics",
                     "engagement/config", "engagement/setup", "suggestions", "case-stats?days=7", "elp/book?keys=atlas%3Acontoso-pharma",
                     "tech/detail?key=atlas%3Acontoso-pharma", "engagement/customer?id=contoso-pharma", "customer-cases?name=Contoso%20Pharma" })
        {
            var r = await c.GetAsync("/api/" + route);
            Assert.True(r.StatusCode == HttpStatusCode.OK, $"{route}: {(int)r.StatusCode}");
            Assert.NotNull(await r.Content.ReadFromJsonAsync<JsonNode>());
        }
    }

    [Fact]
    public async Task Sample_data_has_only_fictional_customers()
    {
        var tech = await Client().GetFromJsonAsync<JsonObject>("/api/tech");
        var scores = tech!["scores"]!.AsObject();
        Assert.Equal(18, scores.Count);
        foreach (var (key, _) in scores)
        {
            var name = key.StartsWith("spe:") ? key.Split(':', 3)[2] : null;
            if (name is not null) Assert.True(FictionalCustomers.Contains(name), $"Not a fictional customer: {name}");
        }

        var eng = await Client().GetFromJsonAsync<JsonObject>("/api/engagement");
        foreach (var c in eng!["customers"]!.AsArray()) { var n = (string?)c?["name"] ?? string.Empty; Assert.True(FictionalCustomers.Contains(n), $"Not a fictional customer: {n}"); }
    }

    [Fact]
    public async Task Post_without_dashboard_header_is_refused()
    {
        var c = factory.CreateClient();
        var r = await c.PostAsJsonAsync("/api/mute", new { name = "Contoso Pharma", days = 7 });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Mute_shows_in_state_then_clears()
    {
        var c = Client();
        var r = await (await c.PostAsJsonAsync("/api/mute", new { name = "Fabrikam Bank", days = 7 })).Content.ReadFromJsonAsync<JsonObject>();
        Assert.NotNull(r!["muted"]!["fabrikam bank"]);

        var s = await c.GetFromJsonAsync<JsonObject>("/api/state");
        Assert.NotNull(s!["muted"]!["fabrikam bank"]);

        await c.PostAsJsonAsync("/api/mute", new { name = "Fabrikam Bank", days = 0 });
        s = await c.GetFromJsonAsync<JsonObject>("/api/state");
        Assert.Null(s!["muted"]!["fabrikam bank"]);
    }

    [Fact]
    public async Task Settings_never_keep_connections_or_secrets()
    {
        var c = Client();
        var body = new JsonObject
        {
            ["qbrEmailTo"] = "team@example.com",
            ["atlas"] = new JsonObject { ["tenants"] = new JsonArray(new JsonObject { ["id"] = "x", ["clientSecret"] = "should-not-be-kept" }) },
            ["serviceNow"] = new JsonObject { ["password"] = "should-not-be-kept" },
        };
        var r = await c.PostAsJsonAsync("/api/settings", body);
        r.EnsureSuccessStatusCode();
        var raw = await c.GetStringAsync("/api/settings");
        Assert.Contains("team@example.com", raw);
        Assert.DoesNotContain("should-not-be-kept", raw);
    }

    [Fact]
    public async Task Engagement_plan_round_trip()
    {
        var c = Client();
        var add = await (await c.PostAsJsonAsync("/api/engagement/plan", new { id = "tailwind-traders", text = "Ran a reports session", kind = "action" }))
            .Content.ReadFromJsonAsync<JsonObject>();
        var entryId = (string)add!["added"]!["id"]!;

        var detail = await c.GetFromJsonAsync<JsonObject>("/api/engagement/customer?id=tailwind-traders");
        Assert.True(detail!["plan"]!.AsArray().Any(p => (string?)p?["id"] == entryId));
    }

    [Fact]
    public async Task Desktop_only_features_are_gone()
    {
        var r = await Client().PostAsJsonAsync("/api/backup/secrets-export", new { passphrase = "x" });
        Assert.Equal(HttpStatusCode.Gone, r.StatusCode);
    }

    [Fact]
    public void Query_order_and_escaping_do_not_matter()
    {
        Assert.Equal(DemoReadModel.NormaliseQuery("key=atlas%3Ax&period=month"), DemoReadModel.NormaliseQuery("period=month&key=atlas:x"));
        Assert.Equal("_", DemoReadModel.NormaliseQuery(""));
    }

    [Fact]
    public void Sample_dates_move_with_time()
    {
        var node = JsonNode.Parse("""{"at":"2026-12-10T10:00:00.0000000Z","day":"2026-12-10","name":"2026 plan","n":[ "2026-12-11" ]}""");
        DemoReadModel.ShiftDates(node, TimeSpan.FromDays(3));
        Assert.Equal("2026-12-13T10:00:00.0000000Z", (string?)node!["at"]);
        Assert.Equal("2026-12-13", (string?)node["day"]);
        Assert.Equal("2026 plan", (string?)node["name"]);
        Assert.Equal("2026-12-14", (string?)node["n"]![0]);
    }

    [Fact]
    public void Name_keys_match_the_PowerShell_build()
    {
        Assert.Equal("contoso retail", OrbitController.NameKey("  Contoso   Retail "));
    }

    [Fact]
    public void Read_model_without_a_folder_is_empty_not_broken()
    {
        var m = new DemoReadModel(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), new FakeTimeProvider(), NullLogger.Instance);
        Assert.Null(m.Get("tech", new Microsoft.AspNetCore.Http.QueryCollection()));
    }
}
