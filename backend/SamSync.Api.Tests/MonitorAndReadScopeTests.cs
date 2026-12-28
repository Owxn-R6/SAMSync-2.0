using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #646: the server monitor's address, scope and cache use, and reads limited to what was asked for.</summary>
[Collection("Real PostgreSQL")]
public sealed class MonitorAndReadScopeTests
{
    private static HttpClient Client(WebApplicationFactory<Program> f, string role = "Admin")
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return client;
    }

    [Fact]
    public async Task Agent_config_points_at_the_configured_site_not_the_request_host()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseSetting("SAMSYNC_SITE_URL", "https://sync.example.test/"));

        var config = (await Client(factory).GetFromJsonAsync<JsonObject>("/api/servers/srv-001/agent-config"))!;

        Assert.Equal("https://sync.example.test", (string?)config["monitor"]!["syncBaseUrl"]);
    }

    [Theory]
    [InlineData("""{"servers_heartbeat":"read"}""", HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData("""{"servers":"write"}""", HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData("""{"servers":"read"}""", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    public async Task The_heartbeat_scope_allows_the_heartbeat_and_nothing_else(string permissions, HttpStatusCode heartbeat, HttpStatusCode edit)
    {
        await using var factory = new WebApplicationFactory<Program>();
        factory.Services.GetRequiredService<InMemoryStore>().ApiClients.Add(new SharedApiClient
        {
            Id = Guid.NewGuid(), ClientId = "cli-mon", Name = "Monitor", IsActive = true,
            SecretHash = PasswordHashing.HashPassword("monitor-secret"), PermissionsJson = permissions,
        });
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var token = await client.PostAsJsonAsync("/api/auth/token", new { client_id = "cli-mon", client_secret = "monitor-secret" });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await token.Content.ReadFromJsonAsync<JsonObject>())!["access_token"]!.GetValue<string>());

        var beat = await client.PostAsJsonAsync("/api/servers/heartbeat", new { serverId = "srv-001", cpuUsagePercent = 20, ramUsageGb = 8 });
        Assert.Equal(heartbeat, beat.StatusCode);

        var server = new { serverName = "SC-EDIT-01", owner = "Softcat Owned", purpose = "SLM", hardwareSpecStatus = "Green", applicationVersionStatus = "Green" };
        var update = await client.PutAsJsonAsync("/api/servers/srv-001", server);
        Assert.Equal(edit, update.StatusCode);
        var create = await client.PostAsJsonAsync("/api/servers", server with { serverName = "SC-NEW-01" });
        Assert.Equal(edit == HttpStatusCode.OK ? HttpStatusCode.Created : edit, create.StatusCode);
    }

    [Fact]
    public async Task A_heartbeat_leaves_the_cached_lists_alone()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var client = Client(factory);
        var cache = factory.Services.GetRequiredService<ListCache>();
        Task<IReadOnlyList<string>> Cached(string value) => cache.GetAsync(DataModes.Live, "accounts", null,
            () => Task.FromResult<IReadOnlyDictionary<string, long>?>(new Dictionary<string, long> { ["accounts"] = 1 }),
            () => Task.FromResult<IReadOnlyList<string>>([value]));
        await Cached("first");

        var beat = await client.PostAsJsonAsync("/api/servers/heartbeat", new { serverId = "srv-001", cpuUsagePercent = 20, ramUsageGb = 8 });
        beat.EnsureSuccessStatusCode();

        Assert.Equal(["first"], await Cached("second"));
    }

    [Fact]
    public async Task One_accounts_health_is_the_same_as_in_the_full_list()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var client = Client(factory);

        var all = (await client.GetFromJsonAsync<JsonArray>("/api/accounts/health"))!;

        Assert.NotEmpty(all);
        foreach (var expected in all)
        {
            var one = await client.GetFromJsonAsync<JsonObject>($"/api/accounts/{(string)expected!["accountId"]!}/health");
            Assert.Equal(expected.ToJsonString(), one!.ToJsonString());
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("?entityId=acc-001")]
    [InlineData("?entityType=")]
    public async Task Notes_need_the_kind_of_record(string query)
    {
        await using var factory = new WebApplicationFactory<Program>();
        Assert.Equal(HttpStatusCode.BadRequest, (await Client(factory).GetAsync($"/api/notes{query}")).StatusCode);
    }

    [Fact]
    public async Task Single_record_and_account_queries_return_what_the_full_reads_hold()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var (mine, other) = (Guid.NewGuid(), Guid.NewGuid());
            db.Accounts.AddRange(new SharedAccount { Id = mine, Name = "Contoso", IsActive = true }, new SharedAccount { Id = other, Name = "Northwind", IsActive = true });
            SamMasterServer Server(string serverName, Guid? account = null, string hosting = "Dedicated", string? env = null)
                => new() { Id = Guid.NewGuid(), ServerName = serverName, AccountId = account, HostingType = hosting, SpeEnvironment = env };
            var (own, linked, shared, unrelated) = (Server("own", mine), Server("linked", other), Server("spe", hosting: "SPE", env: "2"), Server("unrelated", other));
            db.MasterServers.AddRange(own, linked, shared, unrelated);
            db.ServerAccounts.Add(new SamServerAccount { ServerId = linked.Id, AccountId = mine });
            db.Contacts.AddRange(new SharedContact { Id = Guid.NewGuid(), AccountId = mine, FullName = "Sam" }, new SharedContact { Id = Guid.NewGuid(), AccountId = other, FullName = "Dana" });
            db.HotCustomerPeriods.AddRange(new SamHotCustomerPeriod { Id = Guid.NewGuid(), AccountId = mine }, new SamHotCustomerPeriod { Id = Guid.NewGuid(), AccountId = other });
            var supportCase = new SharedCase { Id = Guid.NewGuid(), AccountId = mine, ShortDescription = "Broken", OpenedAt = DateTimeOffset.UtcNow };
            db.Cases.Add(supportCase);
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            var account = new Account { Id = mine.ToString(), Platform = "SPE", PlatformLocation = "2" };
            Assert.Equal(["linked", "own", "spe"], (await repo.GetAccountServersAsync(account)).Select(s => s.ServerName).Order());
            Assert.Equal("own", (await repo.GetServerAsync(own.Id.ToString()))!.ServerName);
            Assert.Equal("Sam", Assert.Single(await repo.GetAccountContactsAsync(account.Id)).FullName);
            Assert.Equal(account.Id, Assert.Single(await repo.GetAccountHotHistoryAsync(account.Id)).AccountId);
            var one = (await repo.GetCaseAsync(supportCase.Id.ToString()))!;
            Assert.Equal(("Broken", "Contoso"), (one.ShortDescription, one.AccountName));
            Assert.Null(await repo.GetCaseAsync(Guid.NewGuid().ToString()));
            Assert.Null(await repo.GetServerAsync("not-an-id"));
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
