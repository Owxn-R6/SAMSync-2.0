using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Data;
using SamSync.Api.Models;
using Xunit;
using Q = SamSync.Api.Data.QuarterlyFigures;

namespace SamSync.Api.Tests;

public sealed class QuarterlyFiguresTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly DateOnly Today = new(2027, 1, 5); // day 66 of Q2 FY27
    private static readonly Q.Quarter Q2 = new(new DateOnly(2026, 11, 1));

    private static DateOnly D(string s) => DateOnly.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    private static DateTimeOffset At(string s) => DateTimeOffset.Parse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal);
    private static Guid Id(int n) => new($"00000000-0000-0000-0000-{n:000000000000}");
    private static Q.Customer C(int n, bool retired = false, Guid? cjt = null) => new(Id(n), $"Customer {n}", retired, Cjt: cjt);
    private static int contract = 1000;
    private static Q.Contract K(int customer, string from, string to, decimal? value = null) => new(Id(contract++), Id(customer), D(from), D(to), value);

    private static Q.Report Run(Q.Input data, Q.Quarter? q = null, DateOnly? today = null, Guid? mine = null) => Q.Compute(data, q ?? Q2, today ?? Today, mine);
    private static string Figure(Q.Report r, string section, string label) => r.Sections.Single(s => s.Id == section).Figures.Single(f => f.Label == label).Value;
    private static string Head(Q.Report r, string id) => r.Headlines.Single(h => h.Id == id).Value;

    private static void AddsUp(Q.Report r)
    {
        int F(string label) => int.Parse(Figure(r, "joining", label));
        Assert.Equal(F(r.Partial ? "Now" : "At the end"), F("At the start") + F("Joined") + F("Returned") - F("Left"));
    }

    [Theory]
    [InlineData("2026-08-01", "FY27Q1")]
    [InlineData("2026-10-31", "FY27Q1")]
    [InlineData("2026-12-31", "FY27Q2")]
    [InlineData("2027-01-31", "FY27Q2")] // the quarter runs across the year
    [InlineData("2027-05-01", "FY27Q4")]
    [InlineData("2027-07-31", "FY27Q4")]
    public void Softcat_quarters_start_in_August(string day, string key) => Assert.Equal(key, Q.Quarter.Of(D(day)).Key);

    [Fact]
    public void The_one_just_finished_opens_for_the_first_30_days()
    {
        Assert.Equal("FY27Q1", Q.Quarter.Default(D("2026-11-30")).Key);
        Assert.Equal("FY27Q2", Q.Quarter.Default(D("2026-12-01")).Key);
    }

    [Theory]
    [InlineData("2026-12-31", 0)] // 30 days on: the same customer
    [InlineData("2027-01-01", 1)] // 31: they left and came back
    public void A_gap_of_more_than_30_days_is_leaving(string restart, int left)
    {
        // Ends 1 Dec 2026, seen from the following July
        var data = Q.Input.Empty with { Customers = [C(1)], Contracts = [K(1, "2025-12-02", "2026-12-01"), K(1, restart, "2028-01-01")] };
        var r = Run(data, today: D("2027-07-01"));
        Assert.Equal(left.ToString(), Head(r, "left"));
        Assert.Equal(left.ToString(), Figure(r, "joining", "Returned"));
        Assert.Equal("0", Head(r, "joined"));
        AddsUp(r);
    }

    [Fact]
    public void Gaps_of_29_days_and_overlaps_are_one_spell()
    {
        var data = Q.Input.Empty with
        {
            Customers = [C(1), C(2)],
            Contracts = [K(1, "2025-11-01", "2026-11-09"), K(1, "2026-12-08", "2027-12-08"), K(2, "2025-01-01", "2026-12-15"), K(2, "2026-06-01", "2027-06-01")],
        };
        var r = Run(data);
        Assert.Equal(("0", "0", "2"), (Head(r, "left"), Head(r, "joined"), Head(r, "customers")));
        AddsUp(r);
    }

    [Fact]
    public void An_end_less_than_30_days_old_is_waiting_not_left_unless_retired()
    {
        var data = Q.Input.Empty with
        {
            Customers = [C(1), C(2, retired: true)],
            Contracts = [K(1, "2025-01-01", "2026-12-20"), K(2, "2025-01-01", "2026-12-20")],
        };
        var r = Run(data);
        Assert.Equal("1", Head(r, "left")); // the retired one only
        Assert.Equal("1", Head(r, "customers"));
        Assert.Contains(r.Sections.Single(s => s.Id == "joining").Tables[0].Rows, row => (string?)row[1].V == "Ended, waiting to see" && (string?)row[0].V == "Customer 1");
        AddsUp(r);
    }

    [Fact]
    public void Retired_with_no_contract_is_listed_but_never_counted()
    {
        var data = Q.Input.Empty with { Customers = [.. Enumerable.Range(1, 86).Select(n => C(n, retired: true))] };
        var r = Run(data);
        Assert.Equal(("0", "0", "-"), (Head(r, "left"), Head(r, "customers"), Head(r, "kept")));
        var joining = r.Sections.Single(s => s.Id == "joining");
        Assert.Equal(86, joining.Tables[0].Rows.Count);
        Assert.Contains(joining.Notes, n => n.StartsWith("86 retired customers"));
    }

    [Fact]
    public void Joined_left_kept_and_value_kept_add_up()
    {
        var data = Q.Input.Empty with
        {
            Customers = [C(1), C(2), C(3), C(4)],
            Contracts = [K(1, "2025-01-01", "2027-12-31", 300), K(2, "2025-01-01", "2026-11-15", 100), K(3, "2026-11-20", "2027-11-19"), K(4, "2025-01-01", "2027-12-31")],
        };
        var r = Run(data);
        Assert.Equal(("3", "1", "1", "3"), (Figure(r, "joining", "At the start"), Head(r, "joined"), Head(r, "left"), Head(r, "customers")));
        Assert.Equal("67%", Head(r, "kept"));
        Assert.Equal("75%", Figure(r, "joining", "Value kept"));
        Assert.Equal("Value known for 2 of 3 customers at the start", r.Sections[0].Figures.Single(f => f.Label == "Value kept").Note);
        Assert.StartsWith("1 customer left, up from 0.", r.Insights[0].Text);
        AddsUp(r);
    }

    [Fact]
    public void An_unfinished_quarter_is_held_against_the_same_days_of_the_last_one()
    {
        // Left late in Q1, after the 66th day: not in the comparison for Q2 so far
        var data = Q.Input.Empty with { Customers = [C(1), C(2)], Contracts = [K(1, "2025-01-01", "2026-10-20"), K(2, "2025-01-01", "2026-09-01")] };
        var r = Run(data);
        Assert.Equal((true, 66, 92), (r.Partial, r.Days, r.TotalDays));
        Assert.Equal("Down 1 on Q1 FY27", r.Headlines.Single(h => h.Id == "left").Change);
        Assert.Equal("better", r.Headlines.Single(h => h.Id == "left").Verdict);
        var finished = Run(data, new(D("2026-08-01")));
        Assert.Equal((false, "2"), (finished.Partial, Head(finished, "left")));
    }

    [Fact]
    public void A_timestamp_counts_on_its_London_day_when_the_clocks_change()
    {
        // 23:30 UTC on 31 July is 1 August in London (summer time), and so in Q1 FY27; in winter 23:30 UTC stays where it is
        var data = Q.Input.Empty with
        {
            Customers = [C(1)],
            Contracts = [K(1, "2025-01-01", "2028-01-01")],
            Hot = [new(Id(1), At("2026-07-31T23:30:00Z"), At("2026-10-31T23:30:00Z"))],
        };
        var r = Run(data, new(D("2026-08-01")));
        Assert.Equal(("1", "1"), (Figure(r, "hot", "Newly HOT"), Figure(r, "hot", "Cleared")));
        Assert.Equal("91", Figure(r, "hot", "Usual days to clear"));
    }

    [Fact]
    public void What_we_have_now_is_held_against_how_the_last_quarter_ended()
    {
        // HOT on the same day of the last quarter, but cleared before it ended: one more now, not the same
        var data = Q.Input.Empty with
        {
            Customers = [C(1), C(2)],
            Contracts = [K(1, "2025-01-01", "2028-01-01"), K(2, "2025-01-01", "2028-01-01")],
            Hot = [new(Id(1), At("2026-08-05T09:00:00Z"), At("2026-10-20T09:00:00Z")), new(Id(2), At("2026-11-05T09:00:00Z"), null)],
        };
        var r = Run(data);
        Assert.True(r.Partial);
        Assert.Equal("Up 1 on Q1 FY27", r.Headlines.Single(h => h.Id == "hot").Change);
        Assert.Contains(r.Insights, i => i.Text == "HOT customers: 1, up from 0.");
    }

    [Fact]
    public void Services_are_gained_and_lost_only_where_the_contracts_say_so()
    {
        Q.Contract first = K(1, "2025-01-01", "2026-11-10"), second = K(1, "2026-11-11", "2027-11-11"),
            silentOld = K(2, "2025-01-01", "2026-11-10"), silentNew = K(2, "2026-11-11", "2027-11-11"),
            joiner = K(3, "2026-11-15", "2027-11-15");
        var data = Q.Input.Empty with
        {
            Customers = [C(1), C(2), C(3)],
            Contracts = [first, second, silentOld, silentNew, joiner],
            Products =
            [
                new(Id(1), "Core", null, [first.Id, second.Id]), new(Id(1), "Dropped", null, [first.Id]), new(Id(1), "Extra", null, [second.Id]),
                new(Id(2), "Core", null, [silentOld.Id]),          // the new contract lists nothing: not a loss
                new(Id(2), "No contract", null, []),
                new(Id(3), "Core", null, [joiner.Id]),             // new customer, not an added service
            ],
        };
        var r = Run(data);
        Assert.Equal(("1", "1", "1", "0"), (Figure(r, "services", "Added by existing customers"), Figure(r, "services", "Dropped by existing customers"),
            Figure(r, "services", "Taken by new customers"), Figure(r, "services", "Lost with customers who left")));
        Assert.Equal("1.7", Head(r, "services")); // (Core, Extra) (Core, No contract) (Core)

        var ended = Run(data with { Products = [.. data.Products, new(Id(2), "Ended by hand", At("2026-12-01T12:00:00Z"), [])] });
        Assert.Equal("2", Figure(ended, "services", "Dropped by existing customers"));
    }

    [Fact]
    public void Money_work_and_hours_are_split_and_missing_is_a_dash()
    {
        var data = Q.Input.Empty with
        {
            Customers = [C(1)],
            Contracts = [K(1, "2025-01-01", "2028-01-01")],
            Projects =
            [
                new(Id(50), Id(1), Id(90), null, "Charged", "Completed", true, false, 2000, 800, 10, At("2026-11-02T00:00:00Z"), D("2026-12-01"), At("2026-11-30T17:00:00Z")),
                new(Id(51), Id(1), Id(90), null, "Free", "In Progress", false, false, 0, 0, 5, At("2026-12-02T00:00:00Z"), null, null),
            ],
            Tasks = [new(Id(50), Id(90), 10, 6, At("2026-11-05T00:00:00Z")), new(Id(51), Id(90), 5, 2, At("2026-12-03T00:00:00Z"))],
            People = [new(Id(90), "A Person", "SAM Technical")],
        };
        var r = Run(data);
        Assert.Equal(("2", "1", "1", "100%"), (Figure(r, "consultancy", "Started"), Figure(r, "consultancy", "Finished"), Figure(r, "consultancy", "Still open"), Figure(r, "consultancy", "Finished on time")));
        Assert.Equal(("6", "2", "25%"), (Figure(r, "charged", "Charged hours"), Figure(r, "charged", "Free hours"), Figure(r, "charged", "Free share of hours")));
        Assert.Equal(("1", "£2,000"), (Figure(r, "consultancy", "Finished, not invoiced"), Figure(r, "consultancy", "Revenue on finished work")));
        Assert.Equal("8", Figure(r, "workload", "Hours recorded"));
        Assert.Equal(("-", "-"), (Figure(r, "cases", "NPS"), Figure(Run(Q.Input.Empty), "charged", "Free share of hours")));
    }

    [Fact]
    public void My_customers_keeps_only_mine_and_the_pdf_never_names_people_workload()
    {
        var me = Id(90);
        var data = Q.Input.Empty with
        {
            Customers = [C(1, cjt: me), C(2)],
            Contracts = [K(1, "2025-01-01", "2028-01-01"), K(2, "2025-01-01", "2028-01-01")],
            People = [new(me, "Person Only Here", "Customer Journey")],
        };
        Assert.Equal("1", Head(Run(data, mine: me), "customers"));
        var html = SamSync.Api.Controllers.QuarterlyPdf.Html(Run(data), Q.AllSections.Select(s => s.Id).ToArray(), false, At("2027-01-05T09:00:00Z"));
        Assert.Contains("Quarter not finished: 66 of 92 days.", html);
        Assert.DoesNotContain("Person Only Here", html);
        Assert.DoesNotContain("<h2>Workload</h2>", SamSync.Api.Controllers.QuarterlyPdf.Html(Run(data), ["joining"], false, At("2027-01-05T09:00:00Z")));
    }

    [Theory]
    [InlineData(Roles.Admin, HttpStatusCode.OK)]
    [InlineData(Roles.Lead, HttpStatusCode.OK)]
    [InlineData(Roles.Cjt, HttpStatusCode.OK)]
    [InlineData(Roles.Consultant, HttpStatusCode.Forbidden)]
    [InlineData(Roles.Support, HttpStatusCode.Forbidden)]
    [InlineData(Roles.ReadOnly, HttpStatusCode.Forbidden)]
    public async Task Only_CJT_Leads_and_Admins_may_read_it(string role, HttpStatusCode expected)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        foreach (var path in new[] { "/api/reports/quarterly", "/api/reports/quarterly/sections" })
            Assert.Equal(expected, (await client.GetAsync(path)).StatusCode);
        if (expected == HttpStatusCode.OK) Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/reports/quarterly?quarter=FY11Q1")).StatusCode);
    }
}
