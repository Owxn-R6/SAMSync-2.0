using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Estate health's per-server monitor setup file and the sign-in inside it.</summary>
public sealed class MonitorSetupTests
{
    private static WebApplicationFactory<Program> Factory()
        => new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("SAMSYNC_SITE_URL", "https://sync.example.test/"));

    private static HttpClient Person(WebApplicationFactory<Program> f)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        return client;
    }

    private static async Task<HttpClient> Machine(WebApplicationFactory<Program> f, string id, string secret)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var token = await client.PostAsJsonAsync("/api/auth/token", new { client_id = id, client_secret = secret });
        token.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await token.Content.ReadFromJsonAsync<JsonObject>())!["access_token"]!.GetValue<string>());
        return client;
    }

    private static async Task<(string Id, string Secret)> Setup(HttpClient person, string serverId)
    {
        var res = await person.PostAsync($"/api/servers/{serverId}/monitor-setup", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition!.DispositionType);
        Assert.StartsWith("sync-monitor-", res.Content.Headers.ContentDisposition.FileName);
        var monitor = (await res.Content.ReadFromJsonAsync<JsonObject>())!["monitor"]!;
        Assert.Equal(serverId, (string?)monitor["serverId"]);
        Assert.Equal("https://sync.example.test", (string?)monitor["syncBaseUrl"]);
        return ((string)monitor["clientId"]!, (string)monitor["clientSecret"]!);
    }

    private static Task<HttpResponseMessage> Beat(HttpClient client, object heartbeat) => client.PostAsJsonAsync("/api/servers/heartbeat", heartbeat);

    [Fact]
    public async Task A_setup_file_holds_a_sign_in_for_that_server_only_and_replaces_the_last_one()
    {
        await using var factory = Factory();
        var person = Person(factory);
        var store = factory.Services.GetRequiredService<InMemoryStore>();

        var first = await Setup(person, "srv-001");
        var oldMonitor = await Machine(factory, first.Id, first.Secret);
        var second = await Setup(person, "srv-001");

        var bound = Assert.Single(store.ApiClients, c => c.ServerId == "srv-001");
        Assert.Equal(second.Id, bound.ClientId);
        Assert.DoesNotContain(second.Secret, bound.SecretHash);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Beat(oldMonitor, new { serverId = "srv-001" })).StatusCode);

        var monitor = await Machine(factory, second.Id, second.Secret);
        Assert.Equal(HttpStatusCode.OK, (await Beat(monitor, new { serverId = "srv-001", cpuUsagePercent = 20 })).StatusCode);
        var other = new MasterServer { Id = "srv-other", ServerName = "SC-OTHER-01" };
        store.Servers.Add(other);
        Assert.Equal(HttpStatusCode.Forbidden, (await Beat(monitor, new { serverId = other.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Beat(monitor, new { serverName = other.ServerName })).StatusCode);
        Assert.NotNull(store.Servers.First(s => s.Id == "srv-001").LastRejectedReason);
        Assert.Null(other.LastRejectedReason);
        // Heartbeat only, and the agent config stays secret-free
        Assert.Equal(HttpStatusCode.Forbidden, (await monitor.GetAsync("/api/servers/srv-001/agent-config")).StatusCode);
        Assert.DoesNotContain("clientSecret", await person.GetStringAsync("/api/servers/srv-001/agent-config"));

        Assert.Equal(HttpStatusCode.NoContent, (await person.DeleteAsync("/api/servers/srv-001")).StatusCode);
        Assert.DoesNotContain(store.ApiClients, c => c.ServerId == "srv-001");
        Assert.Equal(HttpStatusCode.NotFound, (await person.PostAsync("/api/servers/srv-001/monitor-setup", null)).StatusCode);
    }

    [Fact]
    public async Task An_API_client_cannot_make_a_setup_file()
    {
        await using var factory = Factory();
        factory.Services.GetRequiredService<InMemoryStore>().ApiClients.Add(new SharedApiClient
        {
            Id = Guid.NewGuid(), ClientId = "cli-write", Name = "Writer", IsActive = true,
            SecretHash = PasswordHashing.HashPassword("writer-secret"), PermissionsJson = """{"servers":"write"}""",
        });
        var client = await Machine(factory, "cli-write", "writer-secret");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/servers/srv-001/monitor-setup", null)).StatusCode);
    }
}
