using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #682: the renewal risk factors. KEEP IN STEP with orbit/tests/risk-signals.test.js: the same facts give the same words.</summary>
public sealed class RiskSignalsTests
{
    private static readonly DateOnly Today = new(2026, 3, 20);
    private static string Ago(int days) => Today.AddDays(-days).ToString("yyyy-MM-dd");

    private static List<SupportCase> Cases(int thisMonth, int before) =>
    [
        .. Enumerable.Range(0, thisMonth).Select(i => new SupportCase { Id = $"n{i}", CaseNumber = $"CS{i}", OpenedAt = "2026-03-02T09:00:00Z" }),
        .. Enumerable.Range(0, before).Select(i => new SupportCase { Id = $"o{i}", CaseNumber = $"CSO{i}", OpenedAt = "2026-01-15T09:00:00Z" }),
    ];

    private static List<AccountContact> Champions(params string[] lastActive) =>
        [.. lastActive.Select(d => new AccountContact { StakeholderRole = "Champion", LastActivityDate = d })];

    private static SharedLicenceDrift Drift(string publisher, int shortfall, int was) => new() { Publisher = publisher, Shortfall = shortfall, WasShortfall = was };

    private static OrbitTechnicalHealth Orbit(int score, int trend) => new() { Score = score, Trend = trend };

    private static List<RiskFactor> Compute(int thisMonth, int before, string? lastTouch, List<AccountContact> contacts,
        List<SharedLicenceDrift> drift, ContactSurveysController.Summary? survey, OrbitTechnicalHealth? orbit)
        => RiskSignals.Compute(Cases(thisMonth, before), lastTouch, contacts, drift, survey, orbit, new HealthScoreSettings(), Today);

    [Fact]
    public void Every_factor_shows_in_words_with_its_facts_and_records()
    {
        var factors = Compute(4, 4, Ago(70), Champions(Ago(95), Ago(200)), [Drift("Adobe", 3, 1), Drift("Microsoft", 12, 7)],
            new(2, 0, 1, -50, 1, 2m, new DateOnly(2026, 3, 1)), Orbit(62, -8));

        Assert.Equal(
        [
            "Cases up 200% on the 90-day average", "No activity for 70 days", "Champion quiet for 95 days",
            "Licence shortfall growing: Microsoft +5, Adobe +2", "Low survey score: NPS -50, CSAT 2.0 of 5", "ORBIT score down 8 since last week",
        ], factors.Select(f => f.Label));
        Assert.Equal(["2026-03:4", Ago(70), Ago(95), "Adobe:3,Microsoft:12", "2026-03-01|-50|2.0", "62"], factors.Select(f => f.Facts));
        Assert.Equal(["cases", "timeline", "summary", "snowatlas", "summary", "summary"], factors.Select(f => f.Tab));
        Assert.Equal(4, factors[0].Cases!.Count);
    }

    [Fact]
    public void Nothing_shows_just_inside_every_threshold()
        => Assert.Empty(Compute(2, 6, Ago(59), Champions(Ago(89)), [], new(1, 0, 0, 0, 1, 3m, Today), Orbit(90, -4)));

    [Fact]
    public void Missing_readings_are_not_risks_except_that_nothing_was_ever_logged()
    {
        // A champion with no activity date might not be quiet; no champion, survey or score says nothing
        var factors = Compute(0, 0, null, Champions(Ago(95), ""), [], null, null);
        Assert.Equal(("No activity logged", "never"), (Assert.Single(factors).Label, factors[0].Facts));
    }

    [Fact]
    public async Task A_factor_marked_as_known_is_audited_and_hidden_until_the_facts_change()
    {
        var repo = new InMemorySamSyncRepository(new InMemoryStore());
        // The database keeps marks by the account's id, a GUID
        var accountId = Guid.NewGuid();
        (await repo.GetAccountsAsync())[0].Id = accountId.ToString();

        await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"risk-{Guid.NewGuid():N}").Options);
        db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Ada Admin", Email = "admin@example.test" });
        await db.SaveChangesAsync();
        var api = new RiskSignalsController(repo, new ServiceCollection().AddSingleton(db).BuildServiceProvider())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, "admin@example.test"), new Claim(ClaimTypes.Role, Roles.Admin)], "test")) },
            },
        };
        async Task<List<RiskFactor>> Shown() => ((IEnumerable<RiskFactor>)Assert.IsType<OkObjectResult>((await api.Get(accountId.ToString(), default)).Result).Value!).ToList();

        var before = await Shown();
        Assert.NotEmpty(before);
        var key = before[0].Key;
        Assert.IsType<BadRequestObjectResult>(await api.MarkKnown(new(accountId, key, "  "), default));
        Assert.IsType<ConflictObjectResult>(await api.MarkKnown(new(accountId, "nonsense", "x"), default));
        Assert.IsType<NotFoundResult>(await api.MarkKnown(new(Guid.NewGuid(), key, "x"), default));
        Assert.IsType<NoContentResult>(await api.MarkKnown(new(accountId, key, "Planned outage"), default));

        Assert.DoesNotContain(await Shown(), f => f.Key == key);
        var audit = Assert.Single(db.AuditLogs);
        Assert.Equal(("RenewalRiskFactorKnown", (Guid?)accountId), (audit.Action, audit.EntityId));
        Assert.Contains("Planned outage", audit.DiffJson);

        // The facts it was marked on no longer hold: it shows again
        (await db.RiskFactorsKnown.SingleAsync()).Facts = "something else";
        await db.SaveChangesAsync();
        Assert.Contains(await Shown(), f => f.Key == key);
    }
}
