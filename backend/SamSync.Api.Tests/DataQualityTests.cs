using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Data;
using SamSync.Api.Models;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #177: each data quality check flags the bad record and leaves the clean one alone.</summary>
public sealed class DataQualityTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly DateOnly Today = new(2026, 6, 1);

    private static Account Acc(string id, string name, string owner = "Sam", string manager = "Alex", bool retired = false) =>
        new() { Id = id, Name = name, SamSupportOwner = owner, AccountManager = manager, IsRetired = retired };

    private static AccountRenewal Ren(string id, string accountId, string end, params string[] products) =>
        new() { Id = id, AccountId = accountId, StartDate = "2020-01-01", EndDate = end, ApplicableProductIds = [.. products] };

    private static AccountContact Con(string id, string accountId, string email, string role = "") =>
        new() { Id = id, AccountId = accountId, FullName = id, Email = email, ContactRole = role };

    private static string[] Flagged(string check,
        Account[]? accounts = null, AccountRenewal[]? renewals = null, AccountContact[]? contacts = null,
        SupportCase[]? cases = null, ServiceNowAccountMapping[]? mappings = null) =>
        DataQuality.Run(accounts ?? [], renewals ?? [], contacts ?? [], cases ?? [], mappings ?? [], Today)
            .Checks.Single(c => c.Key == check).Items.Select(i => i.Id).ToArray();

    [Fact]
    public void Missing_support_owner_or_account_manager()
    {
        Account[] accounts = [Acc("clean", "A"), Acc("bad", "B", owner: " ", manager: ""), Acc("gone", "C", "", "", retired: true)];
        Assert.Equal(["bad"], Flagged("no-support-owner", accounts));
        Assert.Equal(["bad"], Flagged("no-account-manager", accounts));
    }

    [Fact]
    public void No_main_contact()
        => Assert.Equal(["bad"], Flagged("no-main-contact",
            [Acc("clean", "A"), Acc("bad", "B")],
            contacts: [Con("c1", "clean", "a@x.test", ContactRoles.Main), Con("c2", "bad", "b@x.test")]));

    [Fact]
    public void No_renewal_or_latest_renewal_ended()
    {
        Account[] accounts = [Acc("renewed", "A"), Acc("ended", "B"), Acc("none", "C"), Acc("today", "D")];
        AccountRenewal[] renewals =
        [
            Ren("r1", "renewed", "2025-01-01"), Ren("r2", "renewed", "2027-01-01"),
            Ren("r3", "ended", "2026-05-31"), Ren("r4", "today", "2026-06-01"),
        ];
        Assert.Equal(["none"], Flagged("no-renewal", accounts, renewals));
        Assert.Equal(["ended"], Flagged("renewal-ended", accounts, renewals));
    }

    [Fact]
    public void Renewal_with_no_products()
        => Assert.Equal(["bad"], Flagged("renewal-no-products", [Acc("a", "A")],
            [Ren("clean", "a", "2027-01-01", "p1"), Ren("bad", "a", "2027-01-01")]));

    [Fact]
    public void Contact_email_missing_or_repeated_on_one_account()
    {
        Account[] accounts = [Acc("a", "A"), Acc("b", "B")];
        AccountContact[] contacts =
        [
            Con("clean", "a", "one@x.test"), Con("blank", "a", ""),
            Con("dup1", "a", "two@x.test"), Con("dup2", "a", " TWO@x.test "),
            Con("elsewhere", "b", "one@x.test"),
        ];
        Assert.Equal(["blank"], Flagged("contact-no-email", accounts, contacts: contacts));
        Assert.Equal(["dup1", "dup2"], Flagged("contact-duplicate-email", accounts, contacts: contacts));
    }

    [Fact]
    public void Similar_account_names()
        => Assert.Equal(["a", "b", "c"], Flagged("duplicate-accounts",
            [Acc("a", "Contoso Ltd"), Acc("b", "CONTOSO Limited."), Acc("c", "Contoso PLC"), Acc("clean", "Contoso Foods Ltd"),
             Acc("gone", "Contoso", retired: true)]));

    [Fact]
    public void Pending_mappings()
        => Assert.Equal(["bad"], Flagged("mapping-pending", mappings:
            [new() { Id = "clean", Status = "Mapped" }, new() { Id = "bad", Status = "Pending" }]));

    [Fact]
    public void Active_case_on_a_retired_account()
        => Assert.Equal(["bad"], Flagged("retired-active-case",
            [Acc("live", "A"), Acc("gone", "B", retired: true)],
            cases:
            [
                new() { Id = "clean", AccountId = "live", IsActive = true },
                new() { Id = "closed", AccountId = "gone", IsActive = false },
                new() { Id = "bad", AccountId = "gone", IsActive = true },
            ]));

    // Issue #486: names typed before people came from the users, that db/098 matched to nobody
    [Fact]
    public void People_and_follow_up_owners_who_are_not_users()
    {
        Account[] accounts =
        [
            new() { Id = "clean", Name = "A", SamSupportOwner = "Ann", SamSupportOwnerUserId = "u1" },
            new() { Id = "bad", Name = "B", ItxmSpecialist = "Typed Name" },
            new() { Id = "gone", Name = "C", L3Escalation = "Typed Name", IsRetired = true },
        ];
        AccountActivity[] activities =
        [
            new() { Id = "linked", AccountId = "clean", FollowUpOwner = "Ann", FollowUpOwnerUserId = "u1" },
            new() { Id = "typed", AccountId = "clean", FollowUpOwner = "Someone" },
            new() { Id = "done", AccountId = "clean", FollowUpOwner = "Someone", FollowUpDone = true },
            new() { Id = "none", AccountId = "bad" },
        ];
        var report = DataQuality.Run(accounts, [], [], [], [], Today, activities);
        Assert.Equal(["bad"], report.Checks.Single(c => c.Key == "person-not-a-user").Items.Select(i => i.Id));
        Assert.Equal(["typed"], report.Checks.Single(c => c.Key == "follow-up-owner-not-a-user").Items.Select(i => i.Id));
    }

    [Theory]
    [InlineData("Admin", HttpStatusCode.OK)]
    [InlineData("Lead", HttpStatusCode.OK)]
    [InlineData("Consultant", HttpStatusCode.Forbidden)]
    [InlineData("Support", HttpStatusCode.Forbidden)]
    [InlineData("CJT", HttpStatusCode.Forbidden)]
    [InlineData("ReadOnly", HttpStatusCode.Forbidden)]
    public async Task Only_admins_and_leads_can_read_the_report(string role, HttpStatusCode expected)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);

        var res = await client.GetAsync("/api/data-quality");

        Assert.Equal(expected, res.StatusCode);
        if (expected == HttpStatusCode.OK)
            Assert.Contains("\"total\":", await res.Content.ReadAsStringAsync());
    }
}
