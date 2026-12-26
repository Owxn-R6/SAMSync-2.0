using SamSyncOrbit.SharedData;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// The account screen shows ORBIT's technical health and engagement. They must come from what ORBIT saved,
/// copied as they are: SAMSync never scores, bands or makes up a value.
/// </summary>
public sealed class OrbitIndicatorsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> f, string? role)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        if (role is not null) client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static OrbitIndicatorRow Row(string id, int? score = 68, string? band = "amber", int? target = 70, int? ownTarget = null,
        int? engagement = null, string? engagementBand = null, string? topFix = "Only 64% of devices are reporting.") =>
        new("Any name", score, band, score is null && band is null ? null : "2026-12-15T08:00:00Z", -3, true, target, 64.2m, topFix, ownTarget,
            engagement, engagementBand, engagement is null ? null : "2026-12-14", id);

    private static (WebApplicationFactory<Program> App, InMemoryStore Store, string Id, string Name) Isolated(WebApplicationFactory<Program> factory)
    {
        var app = factory.WithWebHostBuilder(_ => { });
        var store = app.Services.GetRequiredService<InMemoryStore>();
        var account = store.Accounts[0];
        return (app, store, account.Id, account.Name);
    }

    [Fact]
    public async Task Shows_orbits_saved_health_as_it_is()
    {
        var (app, store, id, _) = Isolated(factory);
        await using var __ = app;
        store.OrbitIndicatorRows = [Row(id)];

        var got = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/orbit"))!;

        Assert.Equal("ok", (string?)got["status"]);
        var h = got["technicalHealth"]!;
        Assert.Equal(68, (int?)h["score"]);
        Assert.Equal("amber", (string?)h["band"]);
        Assert.Equal(-3, (int?)h["trend"]);
        Assert.True((bool)h["capped"]!);
        Assert.Equal(70, (int?)h["target"]);
        Assert.Equal("Only 64% of devices are reporting.", (string?)h["topFix"]);
        Assert.Null(h["ownTarget"]);
        // ORBIT has no engagement reading, so none is shown
        Assert.Null(got["engagement"]);
    }

    [Fact]
    public async Task Matches_orbits_reading_by_account_id_not_name()
    {
        var (app, store, id, name) = Isolated(factory);
        await using var _ = app;
        store.OrbitIndicatorRows = [Row("someone-else", score: 10, band: "red") with { CustomerName = name }, Row(id.ToUpperInvariant(), score: 81, band: "green")];

        var got = (await Client(app, "Consultant").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/orbit"))!;

        Assert.Equal(81, (int?)got["technicalHealth"]!["score"]);
    }

    [Fact]
    public async Task A_customer_orbit_has_no_reading_for_says_so()
    {
        var (app, store, id, _) = Isolated(factory);
        await using var __ = app;
        store.OrbitIndicatorRows = [Row("not-this-account")];

        var got = (await Client(app, "Consultant").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/orbit"))!;

        Assert.Equal("not-in-orbit", (string?)got["status"]);
        Assert.Null(got["technicalHealth"]);
        Assert.Null(got["engagement"]);
    }

    [Fact]
    public async Task Without_orbits_data_it_is_unavailable_not_made_up()
    {
        var (app, store, id, _) = Isolated(factory);
        await using var __ = app;
        store.OrbitIndicatorRows = null;

        var got = (await Client(app, "Admin").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/orbit"))!;

        Assert.Equal("unavailable", (string?)got["status"]);
        Assert.Null(got["technicalHealth"]);
        Assert.Null(got["engagement"]);
    }

    [Fact]
    public async Task Unknown_account_is_404()
    {
        var (app, store, _, _) = Isolated(factory);
        await using var __ = app;
        store.OrbitIndicatorRows = [];

        var res = await Client(app, "Admin").GetAsync("/api/accounts/no-such-account/orbit");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public void Needs_the_same_permission_as_reading_accounts()
    {
        // The dev sign-in used in tests always signs somebody in, so check the policy on the endpoint itself
        var method = typeof(SamSync.Api.Controllers.AccountsController).GetMethod(nameof(SamSync.Api.Controllers.AccountsController.GetOrbit))!;
        var policy = method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Policy;
        Assert.Equal(SamSync.Api.Auth.AuthorizationPolicies.AccountsRead, policy);
    }

    [Fact]
    public void A_custom_target_in_orbit_is_passed_on_only_when_it_differs()
    {
        Assert.Equal(80, OrbitIndicatorReader.Map(Row("A", target: 70, ownTarget: 80)).TechnicalHealth!.OwnTarget);
        Assert.Null(OrbitIndicatorReader.Map(Row("A", target: 70, ownTarget: 70)).TechnicalHealth!.OwnTarget);
    }

    [Fact]
    public void Engagement_is_copied_when_orbit_has_saved_one()
    {
        var got = OrbitIndicatorReader.Map(Row("A", score: null, band: null, engagement: 55, engagementBand: "amber"));

        Assert.Equal("ok", got.Status);
        Assert.Null(got.TechnicalHealth);
        Assert.Equal(55, got.Engagement!.Score);
        Assert.Equal("amber", got.Engagement.Band);
    }

    [Fact]
    public void No_score_stays_no_score_and_is_never_worked_out()
    {
        // ORBIT couldn't measure enough to score: SAMSync must not invent a number or a colour from the other fields
        var got = OrbitIndicatorReader.Map(Row("A", score: null, band: "unknown"));

        Assert.Equal("ok", got.Status);
        Assert.Null(got.TechnicalHealth!.Score);
        Assert.Equal("unknown", got.TechnicalHealth.Band);

        // A score without a band isn't given one either
        Assert.Equal("unknown", OrbitIndicatorReader.Map(Row("A", score: 90, band: null)).TechnicalHealth!.Band);
    }

    [Fact]
    public void Adversarial_values_from_the_saved_document_are_not_passed_on()
    {
        // Anyone who can save ORBIT's document controls these values, so only ORBIT's own bands and sane numbers get through
        var got = OrbitIndicatorReader.Map(new OrbitIndicatorRow("A", 250, "green\" onmouseover=\"alert(1)", "2026-12-15", 9999, false, -5, 101m,
            new string('x', 5000), 1000, -1, "<script>", new string('y', 500)));

        var h = got.TechnicalHealth!;
        Assert.Null(h.Score);
        Assert.Equal("unknown", h.Band);
        Assert.Null(h.Trend);
        Assert.Null(h.Target);
        Assert.Null(h.ReportingPct);
        Assert.Equal(300, h.TopFix!.Length);
        Assert.Null(h.OwnTarget);
        Assert.Null(got.Engagement!.Score);
        Assert.Equal("unknown", got.Engagement.Band);
        Assert.Equal(40, got.Engagement.CheckedAt!.Length);
    }

    [Theory]
    [InlineData("42P01", true)]
    [InlineData("42501", true)]
    [InlineData("08006", false)]
    public void Only_a_missing_view_or_grant_counts_as_not_set_up(string state, bool expected)
        => Assert.Equal(expected, OrbitIndicatorReader.NotSetUp(state));

    [Theory]
    [InlineData("Implementation", false, "set", "Being set up")]
    [InlineData("Migration", false, "set", "Being set up")]
    [InlineData("Healthcheck", false, "on", "Settled")]
    [InlineData("Scoping", false, "on", "Settled")]
    [InlineData("Upgrade", false, "on", "Settled")]
    [InlineData("Implementation", true, "on", "Settled")]
    public void Open_project_puts_unscored_non_setup_exempt_accounts_into_being_set_up(string workType, bool hasHealth, string expectedCode, string expectedLabel)
    {
        var today = new DateOnly(2026, 12, 26);
        var stage = CustomerJourneyStage.Compute(
            hasHealth,
            [new CustomerJourneyStage.ProjectInput("In Progress", workType, null)],
            [],
            null,
            today);

        Assert.Equal(expectedCode, stage.Code);
        Assert.Equal(expectedLabel, stage.Label);
    }

    [Theory]
    [InlineData(0, "Implementation", "new", "First 90 days")]
    [InlineData(89, "Implementation", "new", "First 90 days")]
    [InlineData(90, "Implementation", "on", "Settled")]
    [InlineData(10, "Healthcheck", "on", "Settled")]
    public void Recently_completed_implementation_follows_the_90_day_boundary(int daysAgo, string workType, string expectedCode, string expectedLabel)
    {
        var today = new DateOnly(2026, 12, 26);
        var stage = CustomerJourneyStage.Compute(
            hasHealth: true,
            [new CustomerJourneyStage.ProjectInput("Completed", workType, today.AddDays(-daysAgo))],
            [],
            null,
            today);

        Assert.Equal(expectedCode, stage.Code);
        Assert.Equal(expectedLabel, stage.Label);
    }

    [Theory]
    [InlineData(120, null, null, null, "ren", "Renewing")]
    [InlineData(121, null, null, null, "on", "Settled")]
    [InlineData(120, null, null, "Staying", "on", "Settled")]
    [InlineData(120, "Renews", "2026-12-20", null, "on", "Settled")]
    [InlineData(120, "Renews", "2026-12-20", "Leaving", "ren", "Renewing")]
    [InlineData(120, "Renews", "2026-12-20", "Not sure", "ren", "Renewing")]
    [InlineData(120, "Stops", "2026-12-20", null, "ren", "Renewing")]
    public void Renewal_stage_follows_the_120_day_boundary_and_customer_answer(
        int daysToEnd, string? ifSilent, string? toldOn, string? answer, string expectedCode, string expectedLabel)
    {
        var today = new DateOnly(2026, 12, 26);
        var stage = CustomerJourneyStage.Compute(
            hasHealth: true,
            [],
            [new CustomerJourneyStage.DealInput(
                "d1",
                today.AddDays(daysToEnd),
                ifSilent is null ? null : "s1",
                ifSilent,
                null,
                toldOn is null ? null : DateOnly.Parse(toldOn),
                answer)],
            null,
            today);

        Assert.Equal(expectedCode, stage.Code);
        Assert.Equal(expectedLabel, stage.Label);
    }

    [Fact]
    public void Service_notice_moves_decide_by_inside_120_days_and_stage_precedence_holds()
    {
        var today = new DateOnly(2026, 12, 26);
        var end = today.AddDays(135);
        var decideBy = CustomerJourneyStage.DecideBy(end, 30, "days");

        // 135 days to end, 30 days notice => 105 days to decide => Renewing
        Assert.Equal("ren", CustomerJourneyStage.Compute(
            true,
            [],
            [new CustomerJourneyStage.DealInput("d1", end, "s1", "Ask", decideBy, null, null)],
            null,
            today).Code);

        // First 90 days takes precedence over Renewing
        Assert.Equal("new", CustomerJourneyStage.Compute(
            true,
            [new CustomerJourneyStage.ProjectInput("Completed", "Implementation", today.AddDays(-10))],
            [new CustomerJourneyStage.DealInput("d1", end, "s1", "Ask", decideBy, null, null)],
            null,
            today).Code);

        // Being set up takes precedence over First 90 days and Renewing
        Assert.Equal("set", CustomerJourneyStage.Compute(
            false,
            [
                new CustomerJourneyStage.ProjectInput("In Progress", "Implementation", null),
                new CustomerJourneyStage.ProjectInput("Completed", "Implementation", today.AddDays(-10)),
            ],
            [new CustomerJourneyStage.DealInput("d1", end, "s1", "Ask", decideBy, null, null)],
            null,
            today).Code);
    }

    [Fact]
    public async Task Endpoint_returns_customer_journey_stage_for_active_accounts_and_null_when_retired_or_unavailable()
    {
        var (app, store, id, _) = Isolated(factory);
        await using var __ = app;
        store.OrbitIndicatorRows = [Row(id)];

        var active = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/orbit"))!;
        Assert.Equal("ren", (string?)active["customerJourneyStage"]?["code"]);
        Assert.Equal("Renewing", (string?)active["customerJourneyStage"]?["label"]);

        // Not in ORBIT yet with an open Implementation => Being set up
        store.OrbitIndicatorRows = [Row("other")];
        store.Projects.Add(new SamSync.Api.Models.ConsultancyProject
        {
            Id = "prj-setup",
            AccountId = id,
            ProjectName = "Onboarding",
            Status = "In Progress",
            WorkType = "Implementation",
        });
        var setup = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/orbit"))!;
        Assert.Equal("not-in-orbit", (string?)setup["status"]);
        Assert.Equal("set", (string?)setup["customerJourneyStage"]?["code"]);
        Assert.Equal("Being set up", (string?)setup["customerJourneyStage"]?["label"]);

        // Retired account => null
        store.OrbitIndicatorRows = [Row(id)];
        store.Accounts[0].IsRetired = true;
        var retired = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/orbit"))!;
        Assert.Null(retired["customerJourneyStage"]);

        // Unavailable => null
        store.Accounts[0].IsRetired = false;
        store.OrbitIndicatorRows = null;
        var unavailable = (await Client(app, "ReadOnly").GetFromJsonAsync<JsonObject>($"/api/accounts/{id}/orbit"))!;
        Assert.Equal("unavailable", (string?)unavailable["status"]);
        Assert.Null(unavailable["customerJourneyStage"]);
    }
}
