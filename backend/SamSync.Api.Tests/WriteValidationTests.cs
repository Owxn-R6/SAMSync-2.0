using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Models;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #410: account update, consultancy and renewal writes are checked like the create paths, and a missing or
/// unknown account is rejected instead of the record being attached to the first account.
/// </summary>
public sealed class WriteValidationTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> f)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        return client;
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Account_update_requires_a_name(string name)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var account = (await client.GetFromJsonAsync<List<Account>>("/api/accounts"))!.First(a => a.Id == "acc-001");
        account.Name = name;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
    }

    public static TheoryData<string, string, string, string> BadNewProjects => new()
    {
        { "", "acc-001", "New", "Healthcheck" },
        { "P", "acc-001", "Bogus", "Healthcheck" },
        { "P", "acc-001", "New", "Bogus" },
        { "P", "", "New", "Healthcheck" },
        { "P", "not-a-guid", "New", "Healthcheck" },
        { "P", "00000000-0000-0000-0000-000000000001", "New", "Healthcheck" },
    };

    [Theory]
    [MemberData(nameof(BadNewProjects))]
    public async Task Project_create_rejects_bad_fields(string name, string accountId, string status, string workType)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PostAsJsonAsync("/api/consultancy",
            new ConsultancyProject { ProjectName = name, AccountId = accountId, Status = status, WorkType = workType });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Project_create_accepts_good_fields()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PostAsJsonAsync("/api/consultancy",
            new ConsultancyProject { ProjectName = "P", AccountId = "acc-001", CjtUserId = "usr-004", Status = "Awaiting Sign-Off", WorkType = "Upgrade" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
    }

    [Theory]
    [InlineData("", "In Progress", "Healthcheck")]
    [InlineData("P", "Bogus", "Healthcheck")]
    [InlineData("P", "In Progress", "Bogus")]
    [InlineData("P", "", "Healthcheck")]
    [InlineData("P", "In Progress", "")]
    public async Task Project_update_rejects_bad_fields(string name, string status, string workType)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PutAsJsonAsync("/api/consultancy/prj-001",
            new ConsultancyProject { ProjectName = name, AccountId = "acc-001", Status = status, WorkType = workType });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public void Project_update_keeps_an_older_status_sent_back_unchanged()
    {
        var existing = new ConsultancyProject { ProjectName = "P", Status = "InProgress", WorkType = "Healthcheck" };
        Assert.Empty(AccountFieldOptions.ValidateProject(new ConsultancyProject { ProjectName = "P", Status = "InProgress", WorkType = "Healthcheck" }, existing));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000001")]
    public async Task Renewal_create_rejects_a_missing_or_unknown_account(string accountId)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PostAsJsonAsync("/api/renewals", new AccountRenewal
        {
            AccountId = accountId, BillingSchedule = "1 Year", StartDate = "2027-01-01", EndDate = "2027-12-31", LicenseCount = 1
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Theory]
    [InlineData(1001, "2027-01-04", HttpStatusCode.BadRequest)]
    [InlineData(-1, "2027-01-04", HttpStatusCode.BadRequest)]
    [InlineData(8, "04/01/2027", HttpStatusCode.BadRequest)]
    [InlineData(8, "0002-01-04", HttpStatusCode.BadRequest)]
    [InlineData(1000, "2027-01-04", HttpStatusCode.OK)]
    [InlineData(0, "", HttpStatusCode.OK)]
    public async Task Task_update_checks_hours_and_booked_date(int hours, string bookedDate, HttpStatusCode expected)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var task = (await client.GetFromJsonAsync<List<ConsultancyTask>>("/api/tasks"))!.Single(t => t.Id == "tsk-001");
        task.EstimatedHours = hours;
        task.BookedDate = bookedDate;
        Assert.Equal(expected, (await client.PutAsJsonAsync("/api/tasks/tsk-001", task)).StatusCode);
    }

    [Theory]
    [InlineData("acc-missing", "")]
    [InlineData("", "No Such Customer")]
    public async Task Document_create_rejects_an_unknown_account(string accountId, string accountName)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PostAsJsonAsync("/api/documents", new
        {
            documentName = "Doc", accountId, accountName, documentDate = "2026-12-14", status = "Draft", format = "Classic Snow Healthcheck",
        });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
