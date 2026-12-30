using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Revenue and gross profit are consultancy:finance data (Admin, Lead, CJT). The site hid them from other roles,
/// but the API used to send them to everyone and let a Consultant overwrite them.
/// </summary>
public sealed class ConsultancyFinanceTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> f, string role)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static async Task<JsonArray> Projects(HttpClient client)
        => (await client.GetFromJsonAsync<JsonArray>("/api/consultancy"))!;

    [Theory]
    [InlineData("Consultant")]
    [InlineData("Support")]
    [InlineData("ReadOnly")]
    public async Task Roles_without_finance_get_zero_revenue_and_profit(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        Assert.Contains(await Projects(Client(isolated, "Admin")), p => (decimal)p!["revenue"]! > 0);

        var projects = await Projects(Client(isolated, role));
        Assert.NotEmpty(projects);
        Assert.All(projects, p =>
        {
            Assert.Equal(0m, (decimal)p!["revenue"]!);
            Assert.Equal(0m, (decimal)p["grossProfit"]!);
        });
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Lead")]
    [InlineData("CJT")]
    public async Task Finance_roles_see_revenue(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        Assert.Contains(await Projects(Client(isolated, role)), p => (decimal)p!["revenue"]! > 0);
    }

    [Fact]
    public async Task Consultant_edit_keeps_the_saved_finance_figures()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var admin = Client(isolated, "Admin");
        var original = (await Projects(admin)).First(p => (decimal)p!["revenue"]! > 0)!.AsObject();
        var id = (string)original["id"]!;

        var consultant = Client(isolated, "Consultant");
        var edit = (await Projects(consultant)).First(p => (string)p!["id"]! == id)!.AsObject();
        edit["description"] = "Edited by a consultant";
        edit["revenue"] = 1m;
        edit["grossProfit"] = 1m;
        var res = await consultant.PutAsJsonAsync($"/api/consultancy/{id}", edit);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(0m, (decimal)(await res.Content.ReadFromJsonAsync<JsonObject>())!["revenue"]!);

        var saved = (await Projects(admin)).First(p => (string)p!["id"]! == id)!;
        Assert.Equal("Edited by a consultant", (string)saved["description"]!);
        Assert.Equal((decimal)original["revenue"]!, (decimal)saved["revenue"]!);
        Assert.Equal((decimal)original["grossProfit"]!, (decimal)saved["grossProfit"]!);
    }

    [Fact]
    public async Task Consultant_cannot_set_finance_on_a_new_project()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated, "Consultant").PostAsJsonAsync("/api/consultancy", new
        {
            projectName = "New project", accountId = "acc-001", accountName = "Example", cjtUserId = "usr-004", revenue = 5000m, grossProfit = 2000m,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = (string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        var saved = (await Projects(Client(isolated, "Admin"))).First(p => (string)p!["id"]! == id)!;
        Assert.Equal(0m, (decimal)saved["revenue"]!);
    }
}
