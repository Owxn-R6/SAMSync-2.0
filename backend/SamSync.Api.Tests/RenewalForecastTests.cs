using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #549: a renewal's value, its value at risk by ORBIT's band, days to decide, and the forecast. Values are finance data.</summary>
public sealed class RenewalForecastTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly DateOnly Today = new(2027, 1, 10);

    private static AccountRenewal Renewal(string account, string end, decimal? value, string outcome = "Open", string? answer = null, string decideBy = "", bool expired = false)
        => new() { Id = $"r-{account}-{end}", AccountId = account, AccountName = account, EndDate = end, RenewalValue = value, Outcome = outcome, Answer = answer, DecideBy = decideBy, Expired = expired };

    private static OrbitIndicatorRow Orbit(string account, string band) => new(account, 50, band, "2027-01-09", null, false, null, null, null, null, null, null, null, account);

    [Fact]
    public void Forecast_weights_each_renewal_by_ORBITs_band_and_counts_what_customers_said()
    {
        string green = Guid.NewGuid().ToString(), amber = Guid.NewGuid().ToString(), red = Guid.NewGuid().ToString(), none = Guid.NewGuid().ToString();
        var renewals = new[]
        {
            Renewal(green, "2027-06-30", 10_000m, decideBy: "2027-03-31"),
            Renewal(amber, "2027-04-30", 10_000m),
            Renewal(red, "2027-05-31", 10_000m),
            Renewal(none, "2027-07-31", 10_000m),        // ORBIT hasn't banded them: unknown
            Renewal(red, "2027-08-31", 5_000m, answer: "Staying"),
            Renewal(green, "2027-09-30", 5_000m, outcome: "Lost"),
            Renewal(amber, "2027-10-31", null),          // nobody has said what it's worth
            Renewal(green, "2028-06-30", 99_000m),       // beyond 12 months
            Renewal(green, "2027-01-05", 99_000m),       // already ended
            Renewal(green, "2027-02-28", 99_000m, expired: true),
        };
        var orbit = new[] { Orbit(green, "green"), Orbit(amber, "amber"), Orbit(red, "red"), Orbit(none, "made-up") };

        var f = RenewalForecast.Compute(renewals, orbit, new HealthScoreSettings(), Today, 12);

        Assert.Equal((7, 1), (f.Count, f.WithoutValue));
        Assert.Equal(50_000m, f.Value);
        // 9,500 + 7,500 + 4,000 + 7,500 + 5,000 (staying) + 0 (lost)
        Assert.Equal(33_500m, f.Weighted);
        Assert.Equal(16_500m, f.AtRisk);
        Assert.Equal((45_000m, 5_000m), (f.Best, f.Worst));
        var first = f.Rows[0];
        // Days to decide come from the notice-based decide-by day, else the end date; soonest first
        Assert.Equal((green, "2027-03-31", 80, "green", 0.95m, 500m), (first.AccountId, first.DecideBy, first.DaysToDecide, first.Band, first.Weight, first.AtRisk));
        Assert.Equal(("unknown", "band"), (f.Rows.Single(r => r.AccountId == none).Band, f.Rows.Single(r => r.AccountId == none).Basis));
        Assert.Equal(110, f.Rows.Single(r => r.AccountId == amber && r.Value is not null).DaysToDecide);

        // An admin's weights are used
        var custom = RenewalForecast.Compute(renewals, orbit, new HealthScoreSettings { RenewalWeightRed = 0 }, Today, 12);
        Assert.Equal(29_500m, custom.Weighted);
    }

    [Fact]
    public void Weights_default_to_the_owners_numbers_and_must_be_percentages()
    {
        var saved = HealthScoreSettings.Parse("{\"agedCaseDays\":20}");   // saved before weights existed
        Assert.Equal((0.95m, 0.75m, 0.40m, 0.75m), (saved.RenewalWeight("green"), saved.RenewalWeight("amber"), saved.RenewalWeight("red"), saved.RenewalWeight(null)));
        Assert.NotNull(new HealthScoreSettings { RenewalWeightAmber = 101 }.Validate());
        Assert.NotNull(new HealthScoreSettings { RenewalWeightUnknown = -1 }.Validate());
        Assert.Null(new HealthScoreSettings { RenewalWeightRed = 0, RenewalWeightGreen = 100 }.Validate());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10_000_000_000)]
    [InlineData(10.001)]
    public void Bad_values_are_refused(decimal value)
        => Assert.True(AccountFieldOptions.ValidateRenewal(new AccountRenewal { RenewalValue = value }, existing: null).ContainsKey(nameof(AccountRenewal.RenewalValue)));

    [Fact]
    public async Task The_value_is_saved_and_its_change_audited()
    {
        await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"renewal-value-{Guid.NewGuid():N}").Options);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        db.AddRange(account, new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = account.Id, StartDate = new(2026, 1, 1), EndDate = new(2027, 1, 1) });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new NoBus(), null!);

        var renewal = (await repo.GetRenewalsAsync(null)).Single();
        Assert.Null(renewal.RenewalValue);
        Assert.False(renewal.FromConnector);
        renewal.RenewalValue = 12_345.67m;
        await repo.UpdateRenewalAsync(renewal.Id, renewal, "lead@example.test");

        Assert.Equal(12_345.67m, (await repo.GetRenewalsAsync(null)).Single().RenewalValue);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "RenewalFollowUpChanged" && a.DiffJson!.Contains("12345.67")));
    }

    [Fact]
    public async Task A_licence_read_by_a_connector_is_marked()
    {
        await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"renewal-source-{Guid.NewGuid():N}").Options);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        db.AddRange(account, new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = account.Id, StartDate = new(2026, 1, 1), EndDate = new(2027, 1, 1), Source = "connector" });
        await db.SaveChangesAsync();
        Assert.True((await new PostgresSamSyncRepository(db, new NoBus(), null!).GetRenewalsAsync(null)).Single().FromConnector);
    }

    private static HttpClient Client(WebApplicationFactory<Program> f, string role)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static async Task<JsonObject> First(HttpClient client) => (await client.GetFromJsonAsync<JsonArray>("/api/renewals"))!.First(r => (string)r!["id"]! == "ren-001")!.AsObject();

    [Theory]
    [InlineData("Consultant")]
    [InlineData("Support")]
    [InlineData("ReadOnly")]
    public async Task Roles_without_finance_see_no_value_and_no_forecast(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        Assert.Equal(42_000m, (decimal)(await First(Client(isolated, "Lead")))["renewalValue"]!);
        Assert.Equal(HttpStatusCode.OK, (await Client(isolated, "CJT").GetAsync("/api/renewals/forecast")).StatusCode);

        var client = Client(isolated, role);
        Assert.Null((await First(client))["renewalValue"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/renewals/forecast")).StatusCode);
    }

    [Fact]
    public async Task A_consultants_edit_keeps_the_saved_value()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var consultant = Client(isolated, "Consultant");
        var edit = await First(consultant);
        edit["note"] = "Edited by a consultant";
        edit["renewalValue"] = 1m;
        var res = await consultant.PutAsJsonAsync("/api/renewals/ren-001", edit);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Null((await res.Content.ReadFromJsonAsync<JsonObject>())!["renewalValue"]);

        var saved = await First(Client(isolated, "Admin"));
        Assert.Equal(("Edited by a consultant", 42_000m), ((string)saved["note"]!, (decimal)saved["renewalValue"]!));
    }

    [Fact]
    public async Task The_forecast_refuses_a_silly_horizon()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        Assert.Equal(HttpStatusCode.BadRequest, (await Client(isolated, "Admin").GetAsync("/api/renewals/forecast?months=37")).StatusCode);
    }

    private sealed class NoBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default) => Task.CompletedTask;
    }
}
