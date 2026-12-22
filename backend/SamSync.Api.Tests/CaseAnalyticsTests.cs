using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Data;
using SamSync.Api.Models;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #174: the Case analytics figures.</summary>
public sealed class CaseAnalyticsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly DateOnly Today = new(2026, 6, 30);

    private static SupportCase Case(string opened, string closed = "", string priority = "P3", string? category = null,
        string accountId = "acc-1", string account = "Contoso", string source = "ServiceNow", string owner = "Sam")
        => new()
        {
            OpenedAt = opened, ClosedAt = closed, IsActive = closed == "", Priority = priority, Category = category,
            AccountId = accountId, AccountName = account, CaseSource = source, AssignedUser = owner,
        };

    private static CaseAnalytics.Result Run(IEnumerable<SupportCase> cases, string from = "2026-04-01", string to = "2026-06-30",
        string? owner = null, string? source = null, string? category = null)
        => CaseAnalytics.Compute(cases, new CaseAnalytics.Filters(DateOnly.Parse(from), DateOnly.Parse(to), null, owner, source, category), Today);

    [Fact]
    public void Opened_and_closed_count_in_their_own_calendar_month_and_only_inside_the_range()
    {
        var r = Run([
            Case("2026-03-31", "2026-04-01"), // opened before the range: only its close counts, in April
            Case("2026-04-30", "2026-05-01"),
            Case("2026-05-01"),
            Case("2026-06-30", "2026-07-01"), // closed after the range
        ]);

        Assert.Equal(["2026-04", "2026-05", "2026-06"], r.Months.Select(m => m.Month));
        Assert.Equal([1, 1, 1], r.Months.Select(m => m.Opened));
        Assert.Equal([1, 1, 0], r.Months.Select(m => m.Closed));
    }

    [Fact]
    public void A_range_starting_mid_month_buckets_from_that_day()
    {
        var r = Run([Case("2026-04-10"), Case("2026-04-20")], from: "2026-04-15", to: "2026-05-15");
        Assert.Equal(["2026-04", "2026-05"], r.Months.Select(m => m.Month));
        Assert.Equal(1, r.Months[0].Opened);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, 0)]
    [InlineData(8, 1)]
    [InlineData(30, 1)]
    [InlineData(31, 2)]
    [InlineData(90, 2)]
    [InlineData(91, 3)]
    public void Ageing_bands_split_at_7_30_and_90_days(int ageDays, int band) => Assert.Equal(band, CaseAnalytics.Band(ageDays));

    [Fact]
    public void Ageing_counts_open_cases_by_priority_whatever_the_range()
    {
        var r = Run([
            Case(Today.AddDays(-7).ToString("yyyy-MM-dd"), priority: "P1"),
            Case(Today.AddDays(-8).ToString("yyyy-MM-dd"), priority: "P1"),
            Case(Today.AddDays(-91).ToString("yyyy-MM-dd"), priority: "P2"), // opened before the range, still open
            Case("2026-06-01", "2026-06-02", priority: "P2"), // closed: not ageing
        ]);

        var p1 = r.Ageing.Single(a => a.Name == "P1");
        Assert.Equal((1, 1, 0, 0, 2), (p1.Days0To7, p1.Days8To30, p1.Days31To90, p1.Over90, p1.Total));
        var p2 = r.Ageing.Single(a => a.Name == "P2");
        Assert.Equal((0, 0, 0, 1, 1), (p2.Days0To7, p2.Days8To30, p2.Days31To90, p2.Over90, p2.Total));
    }

    [Fact]
    public void Median_of_an_even_count_is_the_mean_of_the_middle_two()
    {
        Assert.Equal(2.5, CaseAnalytics.Median([4, 1, 2, 3]));
        Assert.Equal(3, CaseAnalytics.Median([5, 1, 3]));
        Assert.Equal(0, CaseAnalytics.Median([]));
    }

    [Fact]
    public void Median_days_to_close_by_priority_and_category_uses_cases_closed_in_the_range()
    {
        var r = Run([
            Case("2026-04-01", "2026-04-02", "P1", "Licensing"), // 1 day
            Case("2026-04-01", "2026-04-05", "P1", "Licensing"), // 4 days
            Case("2026-04-01", "2026-04-11", "P2"), // 10 days, no category
            Case("2026-01-01", "2026-03-31", "P1", "Licensing"), // closed before the range
        ]);

        Assert.Equal(2.5, r.CloseByPriority.Single(x => x.Name == "P1").MedianDays);
        Assert.Equal(2, r.CloseByPriority.Single(x => x.Name == "P1").Closed);
        Assert.Equal(10, r.CloseByPriority.Single(x => x.Name == "P2").MedianDays);
        Assert.Equal(2.5, r.CloseByCategory.Single(x => x.Name == "Licensing").MedianDays);
        Assert.Equal(10, r.CloseByCategory.Single(x => x.Name == CaseAnalytics.Uncategorised).MedianDays);
    }

    [Fact]
    public void Top_customers_compare_with_the_previous_period_of_equal_length_and_skip_unmapped_ServiceNow_cases()
    {
        // Range 2026-04-01..2026-06-30 is 91 days, so the previous period is 2025-12-31..2026-03-31
        var r = Run([
            Case("2026-04-01"), Case("2026-06-30"),
            Case("2026-03-31"), Case("2025-12-31"), Case("2025-12-30"), // the last is before the previous period
            Case("2026-05-01", accountId: "acc-2", account: "Fabrikam"),
            Case("2026-05-01", accountId: "", account: ""), Case("2026-05-02", accountId: "", account: ""), // unmapped ServiceNow
        ]);

        Assert.Equal(("2025-12-31", "2026-03-31"), (r.PreviousFrom, r.PreviousTo));
        Assert.Equal(
            [new CaseAnalytics.CustomerRow("acc-1", "Contoso", 2, 2), new CaseAnalytics.CustomerRow("acc-2", "Fabrikam", 1, 0)],
            r.TopCustomers);
        // Unmapped cases still count in the overall figures
        Assert.Equal(3, r.Months[1].Opened);
    }

    [Fact]
    public void Filters_narrow_every_figure()
    {
        var cases = new[]
        {
            Case("2026-04-01", owner: "Sam", source: "ServiceNow", category: "Licensing"),
            Case("2026-04-02", owner: "Alex", source: "Flexera", category: null),
        };
        Assert.Equal(1, Run(cases, owner: "sam").Months[0].Opened);
        Assert.Equal(1, Run(cases, source: "Flexera").Months[0].Opened);
        Assert.Equal(1, Run(cases, category: CaseAnalytics.Uncategorised).Months[0].Opened);
    }

    [Fact]
    public void Ageing_by_owner_puts_the_busiest_first_and_names_the_unassigned()
    {
        var r = Run([Case("2026-06-30", owner: ""), Case("2026-06-30", owner: "Sam"), Case("2026-01-01", owner: "sam")]);

        Assert.Equal([("Sam", 2), (CaseAnalytics.Unassigned, 1)], r.AgeingByOwner.Select(a => (a.Name, a.Total)));
        Assert.Equal(1, r.AgeingByOwner[0].Over90);
    }

    [Fact]
    public void Vendor_turnaround_uses_only_vendor_cases()
    {
        SupportCase Vendor(string opened, string closed = "")
        {
            var c = Case(opened, closed, source: "Flexera");
            c.IsVendorCase = true;
            return c;
        }
        var r = Run([Vendor("2026-04-01", "2026-04-03"), Vendor("2026-04-01", "2026-04-07"), Vendor("2026-06-20"), Case("2026-04-01", "2026-05-30")]);

        Assert.Equal([new CaseAnalytics.VendorRow("Flexera", 2, 4, 1, 10)], r.Vendor);
    }

    [Fact]
    public void Monthly_trends_count_cases_opened_per_category_and_customer()
    {
        var r = Run([
            Case("2026-04-01", category: "Licensing"), Case("2026-06-01", category: "Licensing"),
            Case("2026-05-01", accountId: "", account: ""), // no customer: in the category trend only
            Case("2026-03-31"), // before the range
        ]);

        Assert.Equal(["Licensing", CaseAnalytics.Uncategorised], r.CategoryTrend.Select(t => t.Name));
        Assert.Equal([1, 0, 1], r.CategoryTrend[0].Counts);
        var contoso = Assert.Single(r.CustomerMonthly);
        Assert.Equal(("Contoso", 2), (contoso.Name, contoso.Total));
        Assert.Equal([1, 0, 1], contoso.Counts);
    }

    [Fact]
    public async Task Endpoint_returns_figures_and_rejects_bad_dates()
    {
        var client = factory.CreateClient();
        var ok = await client.GetFromJsonAsync<JsonObject>("/api/reports/case-analytics?from=2026-01-01&to=2026-12-31");
        Assert.Equal(12, ok!["months"]!.AsArray().Count);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/reports/case-analytics?from=31/12/2026")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/reports/case-analytics?from=2026-12-31&to=2026-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/reports/case-analytics?from=2010-01-01&to=2026-01-01")).StatusCode);
    }
}
