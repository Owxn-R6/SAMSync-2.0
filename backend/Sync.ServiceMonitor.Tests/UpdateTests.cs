using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sync.ServiceMonitor;
using Xunit;

namespace Sync.ServiceMonitor.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"sync-upd-test-{Guid.NewGuid():N}");
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly Dictionary<string, string> _keys;
    private readonly UpdateFiles _files;
    private readonly FakeSystem _system = new();
    private readonly string _config;

    public UpdateTests()
    {
        _keys = new() { ["k1"] = _key.ExportSubjectPublicKeyInfoPem() };
        _files = new UpdateFiles(Path.Combine(_root, "updates"), protect: false);
        _files.Ensure();
        _config = Path.Combine(_root, "config.json");
        File.WriteAllText(_config, "old settings");
    }

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static byte[] Msi(string version) => Encoding.UTF8.GetBytes($"msi {version}");

    private byte[] Manifest(string version, Action<Dictionary<string, object?>>? change = null)
    {
        var fields = new Dictionary<string, object?>
        {
            ["schema"] = 1, ["product"] = "Sync.ServiceMonitor", ["version"] = version, ["commit"] = "abc",
            ["msiSha256"] = Convert.ToHexStringLower(SHA256.HashData(Msi(version))), ["msiSize"] = Msi(version).Length,
            ["builtAt"] = "2026-12-30T00:00:00Z",
        };
        change?.Invoke(fields);
        return JsonSerializer.SerializeToUtf8Bytes(fields);
    }

    private byte[] Sign(byte[] data) => _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    private UpdateOffer Offer(string version) => new(version, Manifest(version), "k1", Sign(Manifest(version)));

    // ---- Trust: every rule fails closed ----

    [Fact]
    public void Verify_accepts_a_signed_release()
    {
        var bytes = Manifest("2.1.5");
        var manifest = UpdateManifest.Verify(bytes, "k1", Sign(bytes), _keys);
        Assert.Equal("2.1.5", manifest.Version);
        Assert.Equal(Msi("2.1.5").Length, manifest.MsiSize);
    }

    [Fact]
    public void Verify_rejects_missing_unknown_or_wrong_keys_and_signatures()
    {
        var bytes = Manifest("2.1.5");
        var signature = Sign(bytes);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);

        void Rejected(byte[] m, string keyId, byte[] s, Dictionary<string, string> keys) =>
            Assert.Throws<InvalidDataException>(() => UpdateManifest.Verify(m, keyId, s, keys));

        Rejected(bytes, "k1", signature, []);
        Rejected(bytes, "k2", signature, _keys);
        Rejected(bytes, "k1", signature, new() { ["k1"] = other.ExportSubjectPublicKeyInfoPem() });
        Rejected(bytes, "k1", signature, new() { ["k1"] = p384.ExportSubjectPublicKeyInfoPem() });
        Rejected(bytes, "k1", signature, new() { ["k1"] = "not a key" });
        Rejected(bytes, "k1", signature[..63], _keys);
        Rejected(bytes, "k1", _key.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), _keys);
        Rejected(Manifest("2.1.6"), "k1", signature, _keys);
    }

    [Theory]
    [InlineData("schema", 2)]
    [InlineData("product", "Something.Else")]
    [InlineData("version", "2.1")]
    [InlineData("version", "2.1.5.1")]
    [InlineData("version", "2.1.5\n")]
    [InlineData("commit", "")]
    [InlineData("msiSha256", "ABC")]
    [InlineData("msiSha256", null)]
    [InlineData("msiSize", 0)]
    [InlineData("msiSize", 600_000_000)]
    [InlineData("builtAt", null)]
    public void Verify_rejects_a_signed_manifest_with_bad_contents(string field, object? value)
    {
        var bytes = Manifest("2.1.5", f => f[field] = value);
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Verify(bytes, "k1", Sign(bytes), _keys));
    }

    [Fact]
    public void The_shipped_key_accepts_a_release_signed_by_Key_Vault()
    {
        // The manifest and signature of the real 2.1.29 release
        var manifest = Encoding.UTF8.GetBytes("""{"schema":1,"product":"Sync.ServiceMonitor","version":"2.1.29","commit":"3461664651dee8f3c825eb92cb7216e025179853","msiSha256":"0a6874d0932396216f276c626d47570a4a841282d841118656c035d318c9dd25","msiSize":47911776,"builtAt":"2026-12-30T12:21:40Z"}""");
        var signature = Convert.FromBase64String("XTgnn1mHYYFmhDbMtRM7oO95ONNQtPOoTUDaBt8IHYI8Zp47QDepPXTGcjhglmwvQrcOa3EftzpbQs246Lh2DQ==");
        Assert.Equal("2.1.29", UpdateManifest.Verify(manifest, "monitor-update-1", signature, UpdateKeys.Load()).Version);
    }

    [Fact]
    public void OpenVerified_rejects_a_wrong_size_hash_or_version_and_holds_the_file()
    {
        var offer = Offer("2.1.5");
        foreach (var content in new[] { "msi 2.1.50", "msi 2.1.6" }) // longer; same length, different bytes
        {
            File.WriteAllText(_files.Msi, content);
            Assert.Throws<InvalidDataException>(() => UpdateFiles.OpenVerified(_files.Msi, offer, _keys, out _));
        }

        File.WriteAllBytes(_files.Msi, Msi("2.1.5"));
        Assert.Throws<InvalidDataException>(() => UpdateFiles.OpenVerified(_files.Msi, offer with { Version = "2.1.6" }, _keys, out _));
        using var held = UpdateFiles.OpenVerified(_files.Msi, offer, _keys, out _);
        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<IOException>(() => File.WriteAllText(_files.Msi, "swapped"));
        }
    }

    // ---- The service's half ----

    private UpdateAgent Agent(string installed = "2.1.4") =>
        new(_files, _system, _keys, installed, NullLogger.Instance);

    private UpdateState? State => _files.Read<UpdateState>(_files.State);

    [Fact]
    public async Task A_good_offer_is_downloaded_and_handed_to_the_updater_once()
    {
        var agent = Agent();
        var client = new FakeClient(Msi("2.1.5"));

        agent.Offer(Offer("2.1.5"), client, default);
        await agent.Current;
        agent.Offer(Offer("2.1.6"), client, default); // one at a time
        await agent.Current;

        Assert.Equal(1, _system.Started);
        Assert.Equal(1, client.Downloads);
        Assert.Equal(("2.1.5", "installing", UpdatePhases.Staged, "2.1.4"), (State!.Version, State.State, State.Phase, State.PreviousVersion));
    }

    [Theory]
    [InlineData("2.1.5", "2.1.5")]
    [InlineData("2.1.6", "2.1.5")]
    public async Task An_offer_that_is_not_higher_is_refused(string installed, string offered)
    {
        var agent = Agent(installed);
        agent.Offer(Offer(offered), new FakeClient(Msi(offered)), default);
        await agent.Current;

        Assert.Equal(0, _system.Started);
        Assert.Equal("failed", State!.State);
    }

    [Theory]
    [InlineData("msi 2.1.6")] // tampered
    [InlineData("msi 2.1.5 and more")] // too big
    [InlineData("msi")] // cut short
    public async Task A_download_that_does_not_match_is_thrown_away(string served)
    {
        var agent = Agent();
        agent.Offer(Offer("2.1.5"), new FakeClient(Encoding.UTF8.GetBytes(served)), default);
        await agent.Current;

        Assert.Equal(0, _system.Started);
        Assert.Equal("failed", State!.State);
        Assert.False(File.Exists(_files.Msi));
        Assert.False(File.Exists(_files.PartialMsi));
    }

    [Fact]
    public async Task A_network_fault_leaves_no_failure_behind()
    {
        var agent = Agent();
        agent.Offer(Offer("2.1.5"), new FakeClient(null), default);
        await agent.Current;

        Assert.Null(State);
        Assert.Null(agent.Report());
    }

    [Fact]
    public void A_finished_state_is_reported_until_one_heartbeat_is_accepted()
    {
        var agent = Agent();
        _files.Write(_files.State, new UpdateState("2.1.5", "rolledBack", "why", DateTimeOffset.UtcNow));

        var report = agent.Report();
        Assert.Equal(new UpdateReport("2.1.5", "rolledBack", "why"), report);
        agent.HeartbeatAccepted(report);

        Assert.Null(agent.Report());
        Assert.Equal("2.1.4", _files.Read<HealthMark>(_files.Healthy)!.Version);
    }

    [Theory]
    [InlineData(10, 1, "installing")]
    [InlineData(180, 0, "failed")]
    public void A_stalled_update_is_restarted_then_given_up(int minutesAgo, int restarts, string state)
    {
        _files.Write(_files.State, new UpdateState("2.1.5", "installing", null, DateTimeOffset.UtcNow.AddMinutes(-minutesAgo), "waiting", "2.1.4"));
        Agent().HeartbeatAccepted(null);

        Assert.Equal(restarts, _system.Restarted);
        Assert.Equal(state, State!.State);
    }

    [Fact]
    public async Task While_installing_a_failed_heartbeat_is_retried_within_the_health_wait()
    {
        _files.Write(_files.State, new UpdateState("2.1.4", "installing", null, DateTimeOffset.UtcNow, UpdatePhases.Waiting, "2.1.3"));
        var clock = new InstantClock();
        var client = new FlakyClient(failures: 1);
        using var worker = Worker(client, clock);

        await worker.StartAsync(default);
        await client.Sent.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await worker.StopAsync(default);

        Assert.Equal(TimeSpan.FromSeconds(30), clock.Delays[0]);
        Assert.True(clock.Delays[0] < Updater.HealthWait);
        Assert.True(File.Exists(_files.Healthy));
    }

    [Fact]
    public async Task An_unreadable_update_state_does_not_stop_the_heartbeat()
    {
        _files.Write(_files.State, new UpdateState("2.1.5", "failed", "why", DateTimeOffset.UtcNow));
        var client = new FlakyClient(failures: 0);
        using var worker = Worker(client, TimeProvider.System);
        using var held = new FileStream(_files.State, FileMode.Open, FileAccess.Read, FileShare.None);

        await worker.RunOnceAsync(default);

        Assert.True(client.Sent.Task.IsCompletedSuccessfully);
        Assert.Null(client.Last!.Update);
    }

    private MonitorWorker Worker(IHeartbeatClient client, TimeProvider clock) => new(
        new NoProbes(), new NoProbes(), new NoProbes(), new NoProbes(),
        new FixedConfig(new MonitorOptions
        {
            SyncBaseUrl = "https://sync.example.com", ClientId = "c", ClientSecret = "s", ServerName = "S1", IntervalSeconds = 3600,
        }),
        _ => client, NullLogger<MonitorWorker>.Instance, clock, Agent(), new PlainProtector());

    [Fact]
    public void A_stalled_updater_is_started_with_the_lock_free()
    {
        _files.Write(_files.State, new UpdateState("2.1.5", "installing", null, DateTimeOffset.UtcNow.AddMinutes(-10), "waiting", "2.1.4"));
        var free = false;
        _system.OnRun = () =>
        {
            using var taken = _files.TryLock();
            free = taken is not null;
        };

        Agent().HeartbeatAccepted(null);

        Assert.True(free);
    }

    [Fact]
    public void Settings_revision_restarts_when_the_server_changes()
    {
        var protector = new PlainProtector();
        var options = new MonitorOptions { ServerId = "server-a", ServerName = "S1", SettingsRevision = 5 };
        MonitorConfigStore.Save(_config + ".revision", options, protector);
        MonitorConfigStore.Save(_config + ".revision", options, protector);
        Assert.Equal(5, MonitorConfigStore.Load(_config + ".revision", protector).SettingsRevision);

        var imported = MonitorConfigStore.ImportSetupBundle("""{"monitor":{"serverId":"server-b"}}""",
            MonitorConfigStore.Load(_config + ".revision", protector));
        MonitorConfigStore.Save(_config + ".revision", imported, protector);

        Assert.Equal(0, MonitorConfigStore.Load(_config + ".revision", protector).SettingsRevision);
        Assert.Equal(0, imported.SettingsRevision);
    }

    [Fact]
    public void A_heartbeat_reports_the_version_and_the_saved_settings()
    {
        var payload = new HeartbeatPayload(null, null, "S1", null, null, 0, 1, 1, [], [], [], null, DateTimeOffset.UtcNow)
            .Reporting("2.1.5", new MonitorOptions { SettingsRevision = 4, IntervalSeconds = 600 });

        Assert.Equal(("2.1.5", 4, 600), (payload.AgentVersion, payload.SettingsRevision, payload.IntervalSeconds));
        Assert.Null(payload.Update);
    }

    // ---- The updater ----

    private void Stage(string phase = UpdatePhases.Staged, bool lastGood = true)
    {
        File.WriteAllBytes(_files.Msi, Msi("2.1.5"));
        _files.Write(_files.Offer, Offer("2.1.5"));
        _files.Write(_files.State, new UpdateState("2.1.5", "installing", null, _system.Now, phase, "2.1.4"));
        if (!lastGood) return;
        File.WriteAllBytes(_files.LastGoodMsi, Msi("2.1.4"));
        _files.Write(_files.LastGoodOffer, Offer("2.1.4"));
    }

    private Task Apply() => new Updater(_files, _system, _keys, _config, _system).RunAsync();

    private void NewVersionReachesSync() =>
        _system.OnDelay = () => _files.Write(_files.Healthy, new HealthMark("2.1.5", _system.Now));

    [Fact]
    public async Task Updater_keeps_a_healthy_version_as_the_last_good_one()
    {
        Stage();
        NewVersionReachesSync();
        await Apply();

        Assert.Equal("healthy", State!.State);
        Assert.Equal(["/i update.msi KEEP_SETTINGS=1"], _system.Msi);
        Assert.Equal(Msi("2.1.5"), File.ReadAllBytes(_files.LastGoodMsi));
        Assert.Equal(1, _system.Deleted);
    }

    [Fact]
    public async Task Updater_puts_back_the_old_version_and_settings_when_the_new_one_stays_silent()
    {
        Stage();
        _system.OnMsi = _ => File.WriteAllText(_config, "changed by the new version");
        _system.OnDelay = () => _files.Write(_files.Healthy, new HealthMark("2.1.4", _system.Now)); // the old one does not count
        var started = _system.Now;
        await Apply();

        Assert.Equal("rolledBack", State!.State);
        Assert.Equal(["/i update.msi KEEP_SETTINGS=1", "/x update.msi", "/i lastgood.msi KEEP_SETTINGS=1"], _system.Msi);
        Assert.True(_system.Now - started >= Updater.HealthWait);
        Assert.Equal(Msi("2.1.4"), File.ReadAllBytes(_files.LastGoodMsi));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // an installer kept from some other version is no way back
    public async Task Updater_leaves_the_new_version_when_there_is_nothing_to_go_back_to(bool stale)
    {
        Stage(lastGood: false);
        if (stale)
        {
            File.WriteAllBytes(_files.LastGoodMsi, Msi("2.1.3"));
            _files.Write(_files.LastGoodOffer, Offer("2.1.3"));
        }

        await Apply();

        Assert.Equal("failed", State!.State);
        Assert.Equal(["/i update.msi KEEP_SETTINGS=1"], _system.Msi);
    }

    [Fact]
    public async Task Updater_runs_nothing_when_the_file_was_swapped_after_download()
    {
        Stage();
        File.WriteAllText(_files.Msi, "msi 6.6.6");
        await Apply();

        Assert.Empty(_system.Msi);
        Assert.Equal("failed", State!.State);
    }

    [Fact]
    public async Task Updater_reports_an_installer_failure()
    {
        Stage();
        _system.Exit = _ => 1603;
        await Apply();

        Assert.Equal(("failed", "The installer ended with code 1603."), (State!.State, State.Error));
    }

    [Theory]
    [InlineData(3010)]
    [InlineData(1641)]
    public async Task Updater_treats_restart_wanted_as_success(int code)
    {
        Stage();
        _system.Exit = _ => code;
        NewVersionReachesSync();
        await Apply();

        Assert.Equal("healthy", State!.State);
    }

    [Fact]
    public async Task Updater_resumes_a_rollback_after_a_reboot()
    {
        Stage(UpdatePhases.RollingBack);
        File.WriteAllText(_files.ConfigBackup, "old settings");
        _system.Exit = a => a.StartsWith("/x") ? 1605 : 0; // already removed before the reboot
        await Apply();

        Assert.Equal("rolledBack", State!.State);
        Assert.Equal("old settings", File.ReadAllText(_config));
    }

    [Theory]
    [InlineData("lastgood damaged")] // found when resuming the rollback, after the new version was removed
    [InlineData("offer lost")]
    [InlineData("removal threw")]
    [InlineData("old version will not install")]
    public async Task A_rollback_that_goes_wrong_still_leaves_a_monitor_installed(string fault)
    {
        Stage(UpdatePhases.RollingBack);
        File.WriteAllText(_files.ConfigBackup, "old settings");
        var expected = "/i lastgood.msi KEEP_SETTINGS=1";
        switch (fault)
        {
            case "lastgood damaged":
                File.WriteAllText(_files.LastGoodMsi, "damaged");
                expected = "/i update.msi KEEP_SETTINGS=1";
                break;
            case "offer lost":
                File.Delete(_files.Offer);
                break;
            case "removal threw":
                _system.OnMsi = call => { if (call.StartsWith("/x")) throw new InvalidOperationException("boom"); };
                break;
            default:
                _system.Exit = call => call.StartsWith("/i lastgood") ? 1603 : 0;
                expected = "/i update.msi KEEP_SETTINGS=1";
                break;
        }

        await Apply();

        Assert.Equal(expected, _system.Msi[^1]);
        Assert.True(_system.ServiceStarts > 0);
        Assert.NotEqual("installing", State!.State);
    }

    [Fact]
    public async Task Only_one_updater_runs_at_a_time()
    {
        Stage();
        using (_files.TryLock())
        {
            await Apply();
        }

        Assert.Empty(_system.Msi);
    }

    // ---- Pushed settings ----

    private static PushedSettings Settings(
        int? revision = 3, int? interval = 120, string? purpose = "SIM", string?[]? services = null, string folder = @"C:\Queue\In") =>
        new(revision, interval, purpose, services ?? ["SnowExtender"], [new PushedFolder(folder, true)]);

    [Fact]
    public void Settings_within_the_limits_are_accepted()
    {
        Assert.Null(Settings().Validate());
        Assert.Null(Settings(interval: 60).Validate());
        Assert.Null(Settings(interval: 3600, folder: @"d:\").Validate());
        Assert.Null(Settings(folder: @"C:\Program Files\Snow Software\Error\").Validate());
    }

    [Theory]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\?\C:\x")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"C:")]
    [InlineData(@"C:relative")]
    [InlineData(@"relative\path")]
    [InlineData(@"\rooted")]
    [InlineData("C:/forward")]
    [InlineData(@"C:\a\..\b")]
    [InlineData(@"C:\a\.. ")]
    [InlineData(@"C:\a\.")]
    [InlineData(@"C:\a\\b")]
    [InlineData(@"C:\a\NUL")]
    [InlineData(@"C:\a\com1.txt")]
    [InlineData(@"C:\a:stream")]
    [InlineData("C:\\a\u0001")]
    public void Unsafe_folders_are_refused(string folder) => Assert.NotNull(Settings(folder: folder).Validate());

    [Fact]
    public void Other_bad_settings_are_refused()
    {
        Assert.NotNull(Settings(revision: 0).Validate());
        Assert.NotNull(Settings(revision: null).Validate());
        Assert.NotNull(Settings(interval: 59).Validate());
        Assert.NotNull(Settings(interval: 3601).Validate());
        Assert.NotNull(Settings(interval: null).Validate());
        Assert.NotNull(Settings(purpose: "Domain Controller").Validate());
        Assert.NotNull(Settings(services: [null]).Validate());
        Assert.NotNull(Settings(services: [@"a\b"]).Validate());
        Assert.NotNull(Settings(services: Enumerable.Repeat<string?>("s", 51).ToArray()).Validate());
        Assert.NotNull((Settings() with { Services = null }).Validate());
        Assert.NotNull((Settings() with { Folders = null }).Validate());
        Assert.NotNull((Settings() with { Folders = [null] }).Validate());
        Assert.NotNull((Settings() with { Folders = [new PushedFolder(@"C:\a", null)] }).Validate());
        Assert.NotNull((Settings() with { Folders = Enumerable.Repeat(new PushedFolder(@"C:\a", false), 21).ToArray() }).Validate());
    }

    [Fact]
    public void Applying_settings_keeps_the_sign_in_and_database()
    {
        var protector = new PlainProtector();
        MonitorConfigStore.Save(_config, new MonitorOptions
        {
            SyncBaseUrl = "https://sync.example.com", ClientId = "cli-1", ClientSecret = "secret", ServerName = "S1",
            Database = new DatabaseProbeOptions { ConnectionString = "Server=db;", Databases = ["A"] },
        }, protector);

        Assert.Null(Settings().Apply(_config, protector));
        Assert.Null(Settings(revision: 2, interval: 600).Apply(_config, protector)); // older: ignored
        Assert.NotNull(Settings(revision: 4, interval: 1).Apply(_config, protector));

        var saved = MonitorConfigStore.Load(_config, protector);
        Assert.Equal((3, 120, "SIM"), (saved.SettingsRevision, saved.IntervalSeconds, saved.Purpose));
        Assert.Equal(["SnowExtender"], saved.Services);
        Assert.Equal(@"C:\Queue\In", Assert.Single(saved.Folders).Path);
        Assert.Equal(("cli-1", "secret", "Server=db;"), (saved.ClientId, saved.ClientSecret, saved.Database!.ConnectionString));
    }

    // ---- Talking to Sync ----

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task An_old_Sync_or_shared_sign_in_is_skipped_quietly(HttpStatusCode status)
    {
        var client = Client(_ => new HttpResponseMessage(status));
        Assert.Null(await client.CheckForUpdateAsync("2.1.4", 0, default));
    }

    [Fact]
    public async Task The_offer_and_settings_are_read_from_the_contract_JSON()
    {
        var client = Client(request =>
        {
            Assert.Equal("?version=2.1.4&settingsRevision=2", request.RequestUri!.Query);
            return Json("""
                {"update":{"version":"2.1.5","manifest":"AQI=","keyId":"k1","signature":"AwQ="},
                 "settings":{"revision":3,"intervalSeconds":300,"purpose":"SLM","services":["a"],"folders":[{"path":"C:\\q","isErrorFolder":false}]}}
                """);
        });

        var response = await client.CheckForUpdateAsync("2.1.4", 2, default);

        Assert.Equal([1, 2], response!.Update!.Manifest);
        Assert.Null(response.Settings!.Validate());
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HeartbeatClient Client(Func<HttpRequestMessage, HttpResponseMessage> answer) => new(
        new HttpClient(new Handler(r => r.RequestUri!.AbsolutePath == "/api/auth/token"
            ? Json("""{"access_token":"t","expires_in":3600}""")
            : answer(r))),
        Options.Create(new MonitorOptions { SyncBaseUrl = "https://sync.example.com", ClientId = "c", ClientSecret = "s" }));

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }

    private sealed class PlainProtector : ISecretProtector
    {
        public string Protect(string plaintext) => plaintext;
        public string Unprotect(string stored) => stored;
    }

    private sealed class FakeClient(byte[]? content) : IUpdateClient
    {
        public int Downloads;
        public Task<MonitorUpdateResponse?> CheckForUpdateAsync(string version, int settingsRevision, CancellationToken ct) =>
            Task.FromResult<MonitorUpdateResponse?>(null);

        public async Task DownloadMsiAsync(string version, Stream destination, long size, CancellationToken ct)
        {
            Downloads++;
            if (content is null) throw new HttpRequestException("connection reset");
            if (content.Length > size) throw new InvalidDataException("The download is larger than the signed release.");
            await destination.WriteAsync(content, ct);
        }
    }

    private sealed class NoProbes : IHostMetricsProbe, IServiceProbe, IFolderProbe, IDatabaseProbe
    {
        public Task<HostMetrics> ProbeAsync(CancellationToken ct) => Task.FromResult(new HostMetrics(0, 1, 1, [], "Windows"));
        public IReadOnlyList<ServiceStatusPayload> Probe(IReadOnlyList<string> serviceNames) => [];
        public IReadOnlyList<FolderStatusPayload> Probe(IReadOnlyList<FolderWatchOptions> folders, DateTimeOffset now) => [];
        public Task<DatabaseStatusPayload?> ProbeAsync(DatabaseProbeOptions? options, CancellationToken ct) =>
            Task.FromResult<DatabaseStatusPayload?>(null);
    }

    private sealed class FixedConfig(MonitorOptions options) : IMonitorConfigProvider
    {
        public string ConfigPath => "";
        public MonitorOptions GetCurrent() => options;
    }

    private sealed class FlakyClient(int failures) : IHeartbeatClient, IUpdateClient
    {
        public TaskCompletionSource Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public HeartbeatPayload? Last;

        public Task SendHeartbeatAsync(HeartbeatPayload payload, CancellationToken ct)
        {
            if (failures-- > 0) throw new HttpRequestException("network");
            Last = payload;
            Sent.TrySetResult();
            return Task.CompletedTask;
        }

        public Task<MonitorUpdateResponse?> CheckForUpdateAsync(string version, int settingsRevision, CancellationToken ct) =>
            Task.FromResult<MonitorUpdateResponse?>(null);

        public Task DownloadMsiAsync(string version, Stream destination, long size, CancellationToken ct) => Task.CompletedTask;
    }

    /// <summary>Records each wait and ends the first one at once.</summary>
    private sealed class InstantClock : TimeProvider
    {
        public List<TimeSpan> Delays { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delays.Add(dueTime);
            return System.CreateTimer(callback, state, Delays.Count == 1 ? TimeSpan.Zero : Timeout.InfiniteTimeSpan, period);
        }
    }

    private sealed class FakeSystem : TimeProvider, IUpdateSystem
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public int Started, Restarted, Deleted, ServiceStarts;
        public Action? OnRun;
        public List<string> Msi { get; } = [];
        public Func<string, int> Exit = _ => 0;
        public Action<string>? OnMsi;
        public Action? OnDelay;

        public override DateTimeOffset GetUtcNow() => Now;
        public void StartUpdater() => Started++;
        public void RunUpdaterTask()
        {
            Restarted++;
            OnRun?.Invoke();
        }
        public void DeleteUpdaterTask() => Deleted++;
        public void StartService() => ServiceStarts++;

        public int Msiexec(IReadOnlyList<string> arguments)
        {
            var call = $"{arguments[0]} {Path.GetFileName(arguments[1])}" + (arguments.Contains("KEEP_SETTINGS=1") ? " KEEP_SETTINGS=1" : "");
            Msi.Add(call);
            OnMsi?.Invoke(call);
            return Exit(call);
        }

        public Task DelayAsync(TimeSpan delay)
        {
            Now += delay;
            OnDelay?.Invoke();
            return Task.CompletedTask;
        }
    }
}
