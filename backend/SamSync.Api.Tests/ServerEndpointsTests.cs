using System.Net;
using System.Net.Http.Json;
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

/// <summary>
/// The document Servers tab adds and edits samsync.master_servers through POST/PUT /api/servers.
/// </summary>
public sealed class ServerEndpointsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Actor = "consultant@example.test";

    private static HttpClient Client(WebApplicationFactory<Program> f, string? role)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        if (role is not null) client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    private static object NewServer(string name, string accountId = "acc-001", string specRag = "Green") => new
    {
        serverName = name,
        accountId,
        owner = "Softcat Owned",
        purpose = "SLM",
        applicationVersion = "9.34.1",
        operatingSystem = "Windows Server 2022",
        cpuSpec = "8 vCPU",
        ramGb = 32,
        backupMethod = "Druva",
        hardwareSpecStatus = specRag,
        applicationVersionStatus = "Green"
    };

    [Fact]
    public async Task Consultant_can_add_and_edit_a_server_and_it_comes_back_from_get()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Consultant");

        var created = await client.PostAsJsonAsync("/api/servers", NewServer("SC-SLM-TEST01"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var server = (await created.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("acc-001", (string?)server["accountId"]);

        server["applicationVersion"] = "10.2.0";
        server["hardwareSpecStatus"] = "Amber";
        server["hardwareSpecComment"] = "RAM below the 64 GB recommendation.";
        server["cpuUsagePercent"] = 99;

        var put = await client.PutAsJsonAsync($"/api/servers/{(string)server["id"]!}", server);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var all = await client.GetFromJsonAsync<JsonArray>("/api/servers");
        var saved = all!.Single(s => (string?)s!["serverName"] == "SC-SLM-TEST01")!;
        Assert.Equal("10.2.0", (string?)saved["applicationVersion"]);
        Assert.Equal("Amber", (string?)saved["hardwareSpecStatus"]);
        Assert.Equal("RAM below the 64 GB recommendation.", (string?)saved["hardwareSpecComment"]);
        // Telemetry can't be changed.
        Assert.Equal("acc-001", (string?)saved["accountId"]);
        Assert.Equal(0, (int?)saved["cpuUsagePercent"]);
    }

    [Fact]
    public async Task A_servers_customer_can_be_corrected_and_a_monitor_with_the_old_one_is_refused()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Consultant");
        var created = await client.PostAsJsonAsync("/api/servers", NewServer("SC-NOCUSTOMER", accountId: ""));
        var server = (await created.Content.ReadFromJsonAsync<JsonObject>())!;
        var url = $"/api/servers/{(string)server["id"]!}";

        foreach (var accountId in new[] { "acc-001", "acc-002" })
        {
            server["accountId"] = accountId;
            var put = await client.PutAsJsonAsync(url, server);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            server = (await put.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Equal(accountId, (string?)server["accountId"]);
            Assert.Equal(accountId, (string?)Assert.Single(server["linkedAccountIds"]!.AsArray()));
        }

        server["accountId"] = "acc-missing";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, server)).StatusCode);

        // Servers never change customer, so a correction stops the wrong one: a monitor still set up with it is refused
        var beat = await client.PostAsJsonAsync("/api/servers/heartbeat", new { serverName = "SC-NOCUSTOMER", accountId = "acc-001" });
        Assert.Equal(HttpStatusCode.Conflict, beat.StatusCode);
        beat = await client.PostAsJsonAsync("/api/servers/heartbeat", new { serverName = "SC-NOCUSTOMER", accountId = "acc-002" });
        Assert.Equal(HttpStatusCode.OK, beat.StatusCode);
        Assert.Equal("acc-002", (string?)(await beat.Content.ReadFromJsonAsync<JsonObject>())!["accountId"]);
    }

    [Fact]
    public async Task A_refused_heartbeat_is_noted_on_the_server_it_names()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Consultant");
        await client.PostAsJsonAsync("/api/servers", NewServer("SC-REFUSED"));

        var beat = await client.PostAsJsonAsync("/api/servers/heartbeat", new { serverName = "sc-refused", cpuUsagePercent = 500 });
        Assert.Equal(HttpStatusCode.BadRequest, beat.StatusCode);

        var saved = (await client.GetFromJsonAsync<JsonArray>("/api/servers"))!.Single(s => (string?)s!["serverName"] == "SC-REFUSED")!;
        Assert.Equal("CpuUsagePercent must be between 0 and 100.", (string?)saved["lastRejectedReason"]);
        Assert.NotNull((string?)saved["lastRejectedAt"]);
    }

    [Theory]
    [InlineData("Lead")]
    [InlineData("Consultant")]
    [InlineData("CJT")]
    [InlineData("Support")]
    [InlineData("ReadOnly")]
    public async Task Only_an_admin_can_delete_a_server(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(isolated, role).DeleteAsync("/api/servers/srv-001")).StatusCode);

        var admin = Client(isolated, "Admin");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/servers/srv-001")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync("/api/servers/srv-001")).StatusCode);
        Assert.DoesNotContain((await admin.GetFromJsonAsync<JsonArray>("/api/servers"))!, s => (string?)s!["id"] == "srv-001");
    }

    [Theory]
    [InlineData("ReadOnly")]
    [InlineData("Support")]
    public async Task Roles_without_document_write_cannot_add_or_edit_servers(string role)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, role);

        var post = await client.PostAsJsonAsync("/api/servers", NewServer($"SC-SLM-{role}"));
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);

        var put = await client.PutAsJsonAsync("/api/servers/srv-001", NewServer("SC-SLM-NB01.dev.internal", specRag: "Red"));
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);

        var all = await client.GetFromJsonAsync<JsonArray>("/api/servers");
        Assert.Equal("Green", (string?)all!.Single(s => (string?)s!["id"] == "srv-001")!["hardwareSpecStatus"]);
    }

    [Fact]
    public async Task Invalid_values_duplicates_and_unknown_ids_are_rejected()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Consultant");

        var badRag = await client.PostAsJsonAsync("/api/servers", NewServer("SC-BAD-RAG", specRag: "Purple"));
        Assert.Equal(HttpStatusCode.BadRequest, badRag.StatusCode);

        var noName = await client.PostAsJsonAsync("/api/servers", NewServer("   "));
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);

        var duplicate = await client.PostAsJsonAsync("/api/servers", NewServer("SC-SLM-NB01.dev.internal"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var badAccount = await client.PostAsJsonAsync("/api/servers", NewServer("SC-NO-ACCOUNT", accountId: "acc-missing"));
        Assert.Equal(HttpStatusCode.BadRequest, badAccount.StatusCode);

        var missing = await client.PutAsJsonAsync("/api/servers/srv-missing", NewServer("SC-MISSING"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public void Api_clients_can_be_granted_server_write_but_not_delete()
    {
        var granted = SamSyncOrbit.SharedData.Auth.UnifiedApiPermissionCatalog.NormalizePermissions(
            new Dictionary<string, string> { ["servers"] = "admin" });
        Assert.Equal(SamSyncOrbit.SharedData.Auth.UnifiedApiPermissionCatalog.LevelWrite, granted["servers"]);
    }

    [Fact]
    public async Task Postgres_repository_creates_and_updates_master_servers()
    {
        var options = new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"servers-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SamSyncDbContext(options);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Pharma" });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        var created = await repo.CreateServerAsync(new MasterServer
        {
            ServerName = "CP-SLM-01",
            AccountId = accountId.ToString(),
            ApplicationVersion = "9.34.1",
            HardwareSpecStatus = "Green",
            ApplicationVersionStatus = "Green"
        }, Actor);
        Assert.Equal(ServerMutationStatus.Success, created.Status);
        Assert.Equal(accountId.ToString(), created.Server!.AccountId);
        Assert.Equal("Contoso Pharma", created.Server.AccountName);

        var entity = await db.MasterServers.SingleAsync();
        entity.LatestCpuUsagePct = 41;
        await db.SaveChangesAsync();

        var edit = created.Server;
        edit.ApplicationVersionStatus = "Red";
        edit.ApplicationVersionComment = "Out of support.";
        var updated = await repo.UpdateServerAsync(edit.Id, edit, Actor);
        Assert.Equal(ServerMutationStatus.Success, updated.Status);

        db.ChangeTracker.Clear();
        entity = await db.MasterServers.SingleAsync();
        Assert.Equal("Red", entity.AppVersionRag);
        Assert.Equal("Red", entity.OverallRag);
        Assert.Equal("Out of support.", entity.AppVersionComment);
        Assert.Equal(41, entity.LatestCpuUsagePct);
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.EntityTable == "master_servers"));

        var duplicate = await repo.CreateServerAsync(new MasterServer { ServerName = "CP-SLM-01" }, Actor);
        Assert.Equal(ServerMutationStatus.NameTaken, duplicate.Status);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
