using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #402: a new customer from the connection form, and customer-only connections need a customer.</summary>
public sealed class ConnectionCustomerTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Demo_store_creates_lists_refuses_duplicates_and_audits()
    {
        var client = factory.CreateBrowserClient();
        var name = $"Fabrikam {Guid.NewGuid():N}";

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/connections/customers", new { name = "  " })).StatusCode);

        var res = await client.PostAsJsonAsync("/api/connections/customers", new { name = $"  {name} " });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = (string?)(await res.Content.ReadFromJsonAsync<JsonObject>())!["id"];

        var listed = await client.GetFromJsonAsync<JsonObject>("/api/connections");
        Assert.Contains(listed!["accounts"]!.AsArray(), a => (string?)a!["id"] == id && (string?)a["name"] == name);

        var again = await client.PostAsJsonAsync("/api/connections/customers", new { name = name.ToUpperInvariant() });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(id, (string?)(await again.Content.ReadFromJsonAsync<JsonObject>())!["account"]!["id"]);

        var audit = await client.GetFromJsonAsync<JsonObject>("/api/audit?sourceApp=admin&action=AccountCreated&limit=50");
        Assert.Contains(audit!["items"]!.AsArray(), a => (string?)a!["entityId"] == id);
    }

    [Fact]
    public async Task Only_admins_can_create_a_customer()
    {
        var client = factory.CreateBrowserClient();
        client.DefaultRequestHeaders.Add("X-Demo-Role", "Consultant");
        var res = await client.PostAsJsonAsync("/api/connections/customers", new { name = $"Nope {Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Database_gets_the_account_and_audit_and_refuses_a_second_ServiceNow_id()
    {
        var dbName = $"customers-{Guid.NewGuid():N}";
        await using var app = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(dbName)))).Unlocked();
        var client = app.CreateBrowserClient();

        var res = await client.PostAsJsonAsync("/api/connections/customers", new { name = "Tailspin Toys", serviceNowAccountId = "sn-0042" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = Guid.Parse((string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);

        var sameSn = await client.PostAsJsonAsync("/api/connections/customers", new { name = "Tailspin Toys Ltd", serviceNowAccountId = " sn-0042 " });
        Assert.Equal(HttpStatusCode.Conflict, sameSn.StatusCode);
        Assert.Contains("ServiceNow", (string?)(await sameSn.Content.ReadFromJsonAsync<JsonObject>())!["error"]);
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync("/api/connections/customers", new { name = "tailspin toys" })).StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var account = await db.Accounts.SingleAsync();
        Assert.Equal((id, "Tailspin Toys", "sn-0042", true), (account.Id, account.Name, account.ServicenowAccountId, account.IsActive));
        var log = await db.AuditLogs.SingleAsync(a => a.EntityId == id);
        Assert.Equal(("AccountCreated", "admin", "accounts"), (log.Action, log.SourceApp, log.EntityTable));

        // The new customer can own a customer-only connection straight away
        var conn = await client.PostAsJsonAsync("/api/connections", Atlas(id));
        Assert.Equal(HttpStatusCode.Created, conn.StatusCode);
    }

    [Theory]
    [InlineData("SnowAtlas", false, HttpStatusCode.BadRequest)]
    [InlineData("Xensam", false, HttpStatusCode.BadRequest)]
    [InlineData("FlexeraOne", false, HttpStatusCode.BadRequest)]
    [InlineData("FlexeraCCO", false, HttpStatusCode.BadRequest)]
    [InlineData("SnowSLM", false, HttpStatusCode.BadRequest)]
    [InlineData("SnowSLM", true, HttpStatusCode.Created)]
    [InlineData("Aternity", false, HttpStatusCode.Created)]
    public async Task Customer_only_connections_need_a_customer(string type, bool spe, HttpStatusCode expected)
    {
        var client = factory.CreateBrowserClient();
        var body = new
        {
            platformType = type,
            displayName = $"{type} no customer",
            baseUrl = type == "SnowAtlas" ? "https://westeurope.snowsoftware.io" : "https://api.example.test",
            tenantOrSiteKey = "tenant-1",
            authMode = "BasicApiKey",
            isSpeShared = spe,
        };
        var res = await client.PostAsJsonAsync("/api/connections", body);
        Assert.Equal(expected, res.StatusCode);
        if (expected == HttpStatusCode.BadRequest) Assert.Contains("customer", await res.Content.ReadAsStringAsync());
    }

    private static object Atlas(Guid accountId) => new
    {
        accountId,
        platformType = "SnowAtlas",
        displayName = "Atlas for Tailspin",
        baseUrl = "https://westeurope.snowsoftware.io",
        tenantOrSiteKey = "tailspin",
        authMode = "OAuthClientCredentials",
    };
}
