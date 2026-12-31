using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Admin.Api.Controllers;
using Admin.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #755: releases are accepted only when signed, only Admin choices change, and nothing secret can be pushed.</summary>
public sealed class MonitorUpdatesControllerTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class GitHub(Dictionary<string, byte[]> assets) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Assert.StartsWith(MonitorReleaseSource.BaseUrl, url);
            return Task.FromResult(assets.TryGetValue(url[MonitorReleaseSource.BaseUrl.Length..], out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly Dictionary<string, byte[]> _assets = [];
    private readonly InMemoryMonitorReleaseStore _store = new();
    private readonly SamSyncDbContext _db = new(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase($"monitor-admin-{Guid.NewGuid():N}").Options);

    private void Publish(string version, byte[] msi, byte[]? served = null)
    {
        var manifest = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            schema = 1, product = "Sync.ServiceMonitor", version, commit = "abc123",
            msiSha256 = Convert.ToHexStringLower(SHA256.HashData(msi)), msiSize = msi.Length, builtAt = "2026-12-30T10:00:00Z",
        }));
        var signature = _key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        _assets["monitor-manifest.json"] = manifest;
        _assets["monitor-manifest.sig.json"] = JsonSerializer.SerializeToUtf8Bytes(new { keyId = "k1", signature = Convert.ToBase64String(signature) });
        _assets["SyncServiceMonitor-win-x64.msi"] = served ?? msi;
    }

    private MonitorUpdatesController Api(bool keys = true)
    {
        var pems = keys ? new Dictionary<string, string> { ["k1"] = _key.ExportSubjectPublicKeyInfoPem() } : [];
        var source = new MonitorReleaseSource(new GitHub(_assets), new MonitorSigningKeys(pems));
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "test"));
        return new MonitorUpdatesController(new ServiceCollection().AddSingleton(_db).BuildServiceProvider(), source, _store)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
    }

    private static int Status(IActionResult result) => ((ObjectResult)result).StatusCode ?? 200;
    private static string Body(IActionResult result) => JsonSerializer.Serialize(((ObjectResult)result).Value, JsonSerializerOptions.Web);

    [Fact]
    public async Task Only_a_signed_matching_installer_is_kept_and_the_test_group_goes_first()
    {
        var notSetUp = await Api(keys: false).Check(default);
        Assert.Contains("set up yet", Body(notSetUp));
        Assert.Contains("set up yet", Body(await Api().Check(default))); // no manifest on the release

        Publish("2.1.57", [1, 2, 3], served: [1, 2, 4]);
        Assert.Equal(409, Status(await Api().Check(default)));
        Assert.Empty(_db.MonitorReleases);

        Publish("2.1.57", [1, 2, 3]);
        _assets["monitor-manifest.json"][^2] ^= 1;
        Assert.Equal(409, Status(await Api().Check(default)));

        Publish("2.1.57", [1, 2, 3]);
        Assert.Equal(200, Status(await Api().Check(default)));
        Assert.Equal(200, Status(await Api().Check(default))); // same release again: nothing new
        Publish("2.1.57", [5, 5, 5]);
        Assert.Equal(409, Status(await Api().Check(default))); // never overwritten
        await using (var kept = (await _store.OpenAsync("2.1.57"))!)
            Assert.Equal(1, kept.ReadByte());

        var server = Guid.NewGuid();
        _db.MasterServers.Add(new SamMasterServer { Id = server, ServerName = "APP01" });
        await _db.SaveChangesAsync();
        Assert.Equal(200, Status(await Api().ApproveForTest("2.1.57", default)));
        Assert.Equal(409, Status(await Api().ReleaseToEveryone("2.1.57", default)));
        Assert.Equal(200, Status(await Api().TestGroup(new([server], true), default)));
        var row = await _db.MonitorServers.SingleAsync();
        (row.AgentVersion, row.UpdateVersion, row.UpdateState) = ("2.1.57", "2.1.57", "healthy");
        await _db.SaveChangesAsync();
        Assert.Equal(200, Status(await Api().ReleaseToEveryone("2.1.57", default)));
        // A linked customer with updates switched off stops an install now
        var linked = Guid.NewGuid();
        _db.ServerAccounts.Add(new SamServerAccount { ServerId = server, AccountId = linked });
        _db.MonitorUpdatesOff.Add(new SamMonitorUpdatesOff { AccountId = linked });
        row.AgentVersion = "2.1.56";
        await _db.SaveChangesAsync();
        Assert.Contains("updates switched off", Body(await Api().InstallNow(new([server]), default)));
        Assert.Equal(200, Status(await Api().Pause("2.1.57", default)));
        Assert.Equal(409, Status(await Api().InstallNow(new([server]), default)));
        Assert.Equal(
            ["MonitorReleaseApprovedForTest", "MonitorReleaseDownloaded", "MonitorReleasePaused", "MonitorReleaseReleased", "MonitorTestGroupChanged"],
            _db.AuditLogs.Select(a => a.Action).AsEnumerable().Order());
    }

    [Fact]
    public async Task Settings_change_only_the_chosen_fields()
    {
        var server = Guid.NewGuid();
        _db.MasterServers.Add(new SamMasterServer
        {
            Id = server, ServerName = "APP01", ServerPurpose = "SIM",
            ServicesJson = """[{"serviceName":"Svc","status":"Running"}]""", FoldersJson = """[{"path":"C:\\in","isErrorFolder":true}]""",
        });
        await _db.SaveChangesAsync();
        Assert.Equal(409, Status(await Api().Settings(new([server], 600, null, null, null), default))); // needs a manual install

        var monitor = _db.MonitorServers.Add(new SamMonitorServer { ServerId = server, AgentVersion = "2.1.50" }).Entity;
        await _db.SaveChangesAsync();
        Assert.Equal(409, Status(await Api().Settings(new([server], null, "SLM", null, null), default))); // interval not reported
        monitor.IntervalSeconds = 300;
        (monitor.FailedVersion, monitor.UpdateState, monitor.UpdateError) = ("2.1.57", "failed", "no");
        await _db.SaveChangesAsync();
        Assert.Equal(200, Status(await Api().Retry(new([server]), default)));
        Assert.Equal((null, null, null), (monitor.FailedVersion, monitor.UpdateState, monitor.UpdateError));
        Assert.Equal(400, Status(await Api().Settings(new([server], 30, null, null, null), default)));
        Assert.Equal(400, Status(await Api().Settings(new([server], 601, null, null, null), default)));
        Assert.Equal(400, Status(await Api().Settings(new([server], null, null, null, [new(@"\\host\share", false)]), default)));
        Assert.Equal(400, Status(await Api().Settings(new([server], null, null, ["Server=x;Password=y"], null), default)));
        Assert.Equal(200, Status(await Api().Settings(new([server], 600, null, null, null), default)));

        var row = await _db.MonitorServers.SingleAsync();
        Assert.Equal(1, row.SettingsRevision);
        var pushed = JsonSerializer.Deserialize<MonitorSettings>(row.SettingsJson!, JsonSerializerOptions.Web)!;
        Assert.Equal((600, "SIM", "Svc", @"C:\in"), (pushed.IntervalSeconds, pushed.Purpose, pushed.Services.Single(), pushed.Folders.Single().Path));
    }

    [Theory]
    [InlineData("""{"serverIds":[],"intervalSeconds":300,"clientSecret":"x"}""")]
    [InlineData("""{"serverIds":[],"database":{"connectionString":"x"}}""")]
    [InlineData("""{"serverIds":[],"folders":[{"path":"C:\\a","isErrorFolder":false,"password":"x"}]}""")]
    public async Task A_settings_request_holding_any_other_field_is_refused(string json)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var response = await client.PutAsync("/api/server-monitor/servers/settings", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
