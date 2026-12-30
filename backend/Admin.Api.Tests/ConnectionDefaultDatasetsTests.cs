using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #420: "Create the default data sets" when a connection is added.</summary>
public sealed class ConnectionDefaultDatasetsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Demo_store_makes_the_catalog_sets_read_only_audited_and_skips_ones_the_customer_has()
    {
        var client = factory.CreateBrowserClient();
        var accountId = await NewCustomer(client);

        var first = await Create(client, accountId, createDefaults: true);
        Assert.Equal(["accounts", "contacts", "cases"], Keys(first["defaultDatasets"]!["created"]));
        Assert.Empty(first["defaultDatasets"]!["skipped"]!.AsArray());

        var listed = await client.GetFromJsonAsync<JsonObject>($"/api/connections/{first["id"]}/datasets");
        var sets = listed!["datasets"]!.AsArray();
        Assert.Equal(3, sets.Count);
        // ServiceNow cases is two-way in the catalog, but a default set must never start writing to ServiceNow
        Assert.Equal("Inbound", (string?)sets.Single(d => (string?)d!["datasetKey"] == "cases")!["direction"]);

        var audit = await client.GetFromJsonAsync<JsonObject>("/api/audit?sourceApp=admin&action=ConnectionDatasetCreated&limit=200");
        var ids = sets.Select(d => (string?)d!["id"]).ToHashSet();
        Assert.Equal(3, audit!["items"]!.AsArray().Count(a => ids.Contains((string?)a!["entityId"])));

        var second = await Create(client, accountId, createDefaults: true);
        Assert.Empty(second["defaultDatasets"]!["created"]!.AsArray());
        Assert.Equal(["accounts", "contacts", "cases"], Keys(second["defaultDatasets"]!["skipped"]));

        var without = await Create(client, await NewCustomer(client), createDefaults: false);
        Assert.Null(without["defaultDatasets"]);
        var none = await client.GetFromJsonAsync<JsonObject>($"/api/connections/{without["id"]}/datasets");
        Assert.Empty(none!["datasets"]!.AsArray());
    }

    [Fact]
    public async Task Database_saves_connection_sets_and_audits_together()
    {
        var dbName = $"defaults-{Guid.NewGuid():N}";
        await using var app = factory.WithWebHostBuilder(b =>
            b.ConfigureServices(s => s.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(dbName)))).Unlocked();
        var client = app.CreateBrowserClient();
        var accountId = await NewCustomer(client);

        var first = await Create(client, accountId, createDefaults: true);
        var connId = Guid.Parse((string)first["id"]!);
        var second = await Create(client, accountId, createDefaults: true);
        // Another customer's sets don't count
        var other = await Create(client, await NewCustomer(client), createDefaults: true);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var sets = await db.ConnectionDatasets.Where(d => d.ConnectionId == connId).ToListAsync();
        Assert.Equal(3, sets.Count);
        Assert.All(sets, d => Assert.Equal(60, d.PollingIntervalMinutes));
        Assert.Equal(3, await db.AuditLogs.CountAsync(a => a.Action == "ConnectionDatasetCreated" && a.DiffJson.Contains(connId.ToString())));
        Assert.Equal(3, second["defaultDatasets"]!["skipped"]!.AsArray().Count);
        Assert.Equal(3, other["defaultDatasets"]!["created"]!.AsArray().Count);
    }

    private static string[] Keys(JsonNode? arr) => arr!.AsArray().Select(k => (string)k!).ToArray();

    private static async Task<string> NewCustomer(HttpClient client)
    {
        var res = await client.PostAsJsonAsync("/api/connections/customers", new { name = $"Contoso {Guid.NewGuid():N}" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
    }

    private static async Task<JsonObject> Create(HttpClient client, string accountId, bool createDefaults)
    {
        var res = await client.PostAsJsonAsync("/api/connections", new
        {
            accountId,
            platformType = "ServiceNow",
            displayName = $"ServiceNow {Guid.NewGuid():N}",
            baseUrl = "https://example.service-now.com",
            authMode = "OAuthClientCredentials",
            createDefaultDatasets = createDefaults,
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonObject>())!;
    }
}
