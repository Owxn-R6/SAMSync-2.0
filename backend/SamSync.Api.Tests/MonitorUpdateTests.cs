using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #755: who is offered a monitor release, and who may fetch it.</summary>
public sealed class MonitorUpdateTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static DateTimeOffset Utc(string text) => DateTimeOffset.Parse(text + "Z", System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    // Winter, clocks on GMT
    [InlineData("2026-12-30T19:59:59", false)]
    [InlineData("2026-12-30T20:00:00", true)]
    [InlineData("2026-12-31T05:59:59", true)]
    [InlineData("2026-12-31T06:00:00", false)]
    [InlineData("2026-12-30T12:00:00", false)]
    // Summer, London an hour ahead
    [InlineData("2026-07-01T18:59:59", false)]
    [InlineData("2026-07-01T19:00:00", true)]
    [InlineData("2026-07-02T04:59:59", true)]
    [InlineData("2026-07-02T05:00:00", false)]
    // The night the clocks go forward (29 Mar 2026)
    [InlineData("2026-03-28T19:59:59", false)]
    [InlineData("2026-03-28T20:00:00", true)]
    [InlineData("2026-03-29T01:00:00", true)]
    [InlineData("2026-03-29T04:59:59", true)]
    [InlineData("2026-03-29T05:00:00", false)]
    // The night the clocks go back (25 Oct 2026)
    [InlineData("2026-10-24T18:59:59", false)]
    [InlineData("2026-10-24T19:00:00", true)]
    [InlineData("2026-10-25T01:30:00", true)]
    [InlineData("2026-10-25T05:59:59", true)]
    [InlineData("2026-10-25T06:00:00", false)]
    public void Installs_only_between_20_and_06_in_London(string utc, bool inside)
        => Assert.Equal(inside, MonitorRules.InInstallWindow(Utc(utc)));

    private const string Night = "2026-12-30T23:00:00";

    private static bool Offered(string release = "2.1.10", string state = MonitorRules.Released, bool paused = false, string? installed = "2.1.9",
        bool testGroup = false, bool off = false, string? failed = null, string? installNow = null, string at = Night)
        => MonitorRules.IsOffered(release, state, paused, installed, testGroup, off, failed, installNow, Utc(at));

    [Fact]
    public void Offer_rules()
    {
        Assert.True(Offered());                                                     // 10 is above 9: by number, not text
        Assert.False(Offered(release: "2.1.9", installed: "2.1.10"));
        Assert.False(Offered(installed: "2.1.10"));
        Assert.False(Offered(installed: "2.1.10.0"));
        Assert.False(Offered(installed: null));
        Assert.False(Offered(installed: "newest"));
        Assert.False(Offered(state: MonitorRules.Testing));
        Assert.True(Offered(state: MonitorRules.Testing, testGroup: true));
        Assert.False(Offered(state: "Downloaded", testGroup: true));
        Assert.False(Offered(state: "Superseded", testGroup: true));
        Assert.False(Offered(paused: true, installNow: "2.1.10"));
        Assert.False(Offered(off: true, installNow: "2.1.10"));
        Assert.False(Offered(failed: "2.1.10", installNow: "2.1.10"));
        Assert.True(Offered(failed: "2.1.9"));
        Assert.False(Offered(at: "2026-12-30T12:00:00"));
        Assert.True(Offered(at: "2026-12-30T12:00:00", installNow: "2.1.10"));
        Assert.False(Offered(at: "2026-12-30T12:00:00", installNow: "2.1.8"));
    }

    [Theory]
    [InlineData(@"C:\Snow\Data", true)]
    [InlineData("d:/in", false)]
    [InlineData(@"d:\in\", true)]
    [InlineData(@"C:\a\\b", false)]
    [InlineData(@"C:\logs\CON", false)]
    [InlineData(@"C:\a.\b", false)]
    [InlineData(@"C:\a \b", false)]
    [InlineData(@"C:\nul.txt", false)]
    [InlineData(@"C:\Lpt9\x", false)]
    [InlineData(@"C:\console\com10", true)]
    [InlineData(@"C:\", true)]
    [InlineData(@"\\server\share", false)]
    [InlineData(@"\\?\C:\x", false)]
    [InlineData(@"\\.\pipe\x", false)]
    [InlineData(@"C:relative", false)]
    [InlineData(@"\Windows", false)]
    [InlineData(@"C:\a\..\b", false)]
    [InlineData(@"C:\a\.. \b", false)]
    [InlineData(@"C:\a:stream", false)]
    [InlineData("Server=db;Password=x", false)]
    public void Pushed_folders_are_local_drive_paths(string path, bool ok) => Assert.Equal(ok, MonitorRules.IsLocalFolderPath(path));

    [Fact]
    public void Pushed_folders_stop_at_260_characters()
    {
        Assert.True(MonitorRules.IsLocalFolderPath(@"C:\" + new string('a', 257)));
        Assert.False(MonitorRules.IsLocalFolderPath(@"C:\" + new string('a', 258)));
    }

    [Fact]
    public void Heartbeat_extras_are_checked_and_old_agents_still_pass()
    {
        ServerHeartbeatRequest Beat() => new() { ServerName = "SC-SLM-01" };
        Assert.Null(ServerMonitorRules.Validate(Beat()));
        var bad = Beat();
        bad.AgentVersion = "2.1.57; drop";
        Assert.NotNull(ServerMonitorRules.Validate(bad));
        bad = Beat();
        bad.Update = new() { Version = "2.1.57", State = "done" };
        Assert.NotNull(ServerMonitorRules.Validate(bad));
    }

    private sealed class Clock(string utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Utc(utc);
    }

    private static DbContextOptions<SamSyncDbContext> NewDb() =>
        new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"monitor-{Guid.NewGuid():N}").Options;

    private static SamMonitorRelease Release(string state = MonitorRules.Released) => new()
    {
        Version = "2.1.57", State = state, Manifest = [1, 2, 3], KeyId = "k1", Signature = "c2ln", CommitSha = "abc", MsiSha256 = "x", MsiSize = 3,
    };

    [Fact]
    public async Task A_failure_blocks_the_version_until_retry_and_one_customer_off_stops_a_shared_server()
    {
        await using var db = new SamSyncDbContext(NewDb());
        var server = Guid.NewGuid();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        db.MasterServers.Add(new SamMasterServer { Id = server, ServerName = "SPE01", AccountId = first, HostingType = "SPE" });
        db.ServerAccounts.Add(new SamServerAccount { ServerId = server, AccountId = second });
        db.MonitorReleases.Add(Release());
        await db.SaveChangesAsync();
        var updates = new MonitorUpdates(new ServiceCollection().AddSingleton(db).BuildServiceProvider(), new Clock(Night));
        var report = new ServerHeartbeatRequest { AgentVersion = "2.1.50", IntervalSeconds = 300 };
        async Task<string?> Offer() => (await updates.CheckAsync(server, "2.1.50", 0)).Update?.Version;

        await updates.RecordReportAsync(server, report);
        Assert.Equal("2.1.57", await Offer());

        db.MonitorUpdatesOff.Add(new SamMonitorUpdatesOff { AccountId = second });
        await db.SaveChangesAsync();
        Assert.Null(await Offer());
        Assert.False(await updates.MayDownloadAsync(server, "2.1.57"));
        db.MonitorUpdatesOff.RemoveRange(db.MonitorUpdatesOff);
        await db.SaveChangesAsync();

        report.Update = new() { Version = "2.1.57", State = "failed", Error = "Login failed Password=hunter2; " + new string('x', 300) };
        await updates.RecordReportAsync(server, report);
        var row = await db.MonitorServers.SingleAsync();
        Assert.DoesNotContain("hunter2", row.UpdateError);
        Assert.True(row.UpdateError!.Length <= 200);
        Assert.Null(await Offer());

        report.Update = null; // accepted, so no longer sent: nothing changes
        await updates.RecordReportAsync(server, report);
        Assert.Equal("failed", row.UpdateState);
        Assert.NotNull(row.UpdateError);
        Assert.Null(await Offer());

        (row.FailedVersion, row.UpdateState, row.UpdateError) = (null, null, null); // Retry
        await db.SaveChangesAsync();
        Assert.Equal("2.1.57", await Offer());

        report.Update = new() { Version = "2.1.99", State = "healthy" }; // never offered here
        await updates.RecordReportAsync(server, report);
        Assert.Null(row.UpdateState);
    }

    [Fact]
    public async Task Settings_are_sent_only_when_newer_than_the_server_has()
    {
        await using var db = new SamSyncDbContext(NewDb());
        var server = Guid.NewGuid();
        db.MasterServers.Add(new SamMasterServer { Id = server, ServerName = "A" });
        db.MonitorServers.Add(new SamMonitorServer
        {
            ServerId = server,
            SettingsRevision = 2,
            SettingsJson = JsonSerializer.Serialize(new MonitorSettings(300, "SLM", ["Svc"], [new(@"C:\in", false)]), JsonSerializerOptions.Web),
        });
        await db.SaveChangesAsync();
        var updates = new MonitorUpdates(new ServiceCollection().AddSingleton(db).BuildServiceProvider());

        var sent = (await updates.CheckAsync(server, "2.1.1", 1)).Settings!;
        Assert.Equal((2, 300, "SLM"), (sent.Revision, sent.IntervalSeconds, sent.Purpose));
        Assert.Equal(@"C:\in", Assert.Single(sent.Folders).Path);
        Assert.Null((await updates.CheckAsync(server, "2.1.1", 2)).Settings);
    }

    [Fact]
    public async Task Only_the_servers_own_sign_in_gets_its_release_and_installer()
    {
        var options = NewDb();
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped(_ => new SamSyncDbContext(options))));
        var (mine, other) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var db = new SamSyncDbContext(options))
        {
            db.MasterServers.AddRange(new SamMasterServer { Id = mine, ServerName = "A" }, new SamMasterServer { Id = other, ServerName = "B" });
            db.MonitorReleases.Add(Release(MonitorRules.Testing));
            db.MonitorServers.Add(new SamMonitorServer { ServerId = mine, AgentVersion = "2.1.50", TestGroup = true, InstallNowVersion = "2.1.57" });
            foreach (var (id, server) in new[] { ("cli-a", (Guid?)mine), ("cli-b", other), ("cli-any", null) })
                db.ApiClients.Add(new SharedApiClient
                {
                    Id = Guid.NewGuid(), ClientId = id, Name = id, SecretHash = PasswordHashing.HashPassword("secret"), IsActive = true,
                    PermissionsJson = """{"servers":"write"}""", ServerId = server?.ToString(),
                });
            await db.SaveChangesAsync();
        }
        var file = Path.GetTempFileName();
        await File.WriteAllBytesAsync(file, [9, 8, 7]);
        await app.Services.GetRequiredService<IMonitorReleaseStore>().SaveAsync("2.1.57", file);
        File.Delete(file);

        async Task<HttpClient> As(string clientId)
        {
            var client = app.CreateClient();
            client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
            var token = await client.PostAsJsonAsync("/api/auth/token", new { client_id = clientId, client_secret = "secret" });
            token.EnsureSuccessStatusCode();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                (await token.Content.ReadFromJsonAsync<JsonObject>())!["access_token"]!.GetValue<string>());
            return client;
        }
        const string check = "/api/servers/monitor-update?version=2.1.50&settingsRevision=0";
        const string msi = "/api/servers/monitor-update/2.1.57/msi";

        var a = await As("cli-a");
        var offer = (await a.GetFromJsonAsync<JsonObject>(check))!;
        Assert.Equal("2.1.57", (string?)offer["update"]!["version"]);
        Assert.Equal(Convert.ToBase64String([1, 2, 3]), (string?)offer["update"]!["manifest"]);
        Assert.Null(offer["settings"]);
        Assert.Equal([9, 8, 7], await a.GetByteArrayAsync(msi));
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync("/api/servers/monitor-update/2.1.58/msi")).StatusCode);

        var b = await As("cli-b");
        Assert.Null((await b.GetFromJsonAsync<JsonObject>(check))!["update"]);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync(msi)).StatusCode);

        var shared = await As("cli-any");
        Assert.Equal(HttpStatusCode.Forbidden, (await shared.GetAsync(check)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await shared.GetAsync(msi)).StatusCode);

        var admin = app.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(check)).StatusCode);
    }
}
