using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Models;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Creating an account from the Accounts page's "New account" form.</summary>
public sealed class AccountCreateTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> f)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");
        return client;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    // What the New account form sends: empty people fields, and no location for a platform without one.
    [Theory]
    [InlineData("SPE", "")]
    [InlineData("Snow Atlas", "UK South")]
    public async Task New_account_form_payload_is_accepted(string platform, string location)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var body = $$"""
        {
          "id": "acc-1765836000000",
          "name": "Brand New Co",
          "customerType": "Platform",
          "platform": "{{platform}}",
          "platformLocation": "{{location}}",
          "isManagedService": false,
          "deviceCount": 1000,
          "isHotCustomer": false,
          "samSupportOwner": "",
          "intelligenceAnalyst": "",
          "l3Escalation": "",
          "itxmSpecialist": "",
          "accountManager": "",
          "billingSchedule": "1 Year",
          "vendors": "",
          "includeAmsInReports": false,
          "enableTier2Uploads": false,
          "archiveMachines": false,
          "saasReporting": false
        }
        """;
        var res = await Client(isolated).PostAsync("/api/accounts", Json(body));
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        var created = await res.Content.ReadFromJsonAsync<Account>();
        Assert.Equal("Brand New Co", created!.Name);
        Assert.Equal(platform, created.Platform);
        Assert.Equal(location, created.PlatformLocation);
    }

    // db/163: the tick follows the SAM Intelligence product, so it can't be set or changed here
    [Fact]
    public async Task The_managed_service_tick_cant_be_set_or_changed_directly()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated);
        var created = await client.PostAsJsonAsync("/api/accounts", new Account { Name = "Brand New Co", Platform = "SPE", IsManagedService = true });
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        Assert.Contains("SAM Intelligence product", await created.Content.ReadAsStringAsync());

        var existing = (await client.GetFromJsonAsync<List<Account>>("/api/accounts"))![0];
        existing.IsManagedService = !existing.IsManagedService;
        var changed = await client.PutAsJsonAsync($"/api/accounts/{existing.Id}", existing);
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Contains(nameof(Account.IsManagedService), await changed.Content.ReadAsStringAsync());
    }

    // The old form filled the people fields with "Unassigned" and the signed-in user's name, which
    // aren't on the Intelligence Analyst / ITXM Specialist lists. The API rejects those and says which field.
    [Fact]
    public async Task People_who_are_not_assignable_users_are_rejected_with_the_field_named()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PostAsJsonAsync("/api/accounts",
            new Account { Name = "Brand New Co", Platform = "SPE", IntelligenceAnalystUserId = "not-a-user" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains(nameof(Account.IntelligenceAnalystUserId), await res.Content.ReadAsStringAsync());
    }

    // Issue #435: no default number. Left out, the device count stays empty; given, it's kept.
    [Theory]
    [InlineData("", null)]
    [InlineData(""", "deviceCount": null""", null)]
    [InlineData(""", "deviceCount": 250""", 250)]
    public async Task Device_count_starts_empty_unless_filled_in(string extra, int? expected)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PostAsync("/api/accounts", Json($$"""{ "name": "Empty Devices Co", "platform": "SPE"{{extra}} }"""));
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        var created = await res.Content.ReadFromJsonAsync<Account>();
        Assert.Equal(expected, created!.DeviceCount);
    }

    [Fact]
    public async Task Account_needs_a_name()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated).PostAsync("/api/accounts", Json("""{ "name": "  ", "platform": "SPE" }"""));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
