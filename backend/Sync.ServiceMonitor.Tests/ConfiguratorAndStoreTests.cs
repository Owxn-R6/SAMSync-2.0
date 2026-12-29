using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Sync.ServiceMonitor;
using Xunit;

namespace Sync.ServiceMonitor.Tests;

public sealed class ConfiguratorAndStoreTests
{
    private sealed class FakeProtector : ISecretProtector
    {
        public string Protect(string plaintext)
            => string.IsNullOrEmpty(plaintext)
                ? string.Empty
                : plaintext.StartsWith("dpapi:", StringComparison.Ordinal)
                    ? plaintext
                    : "dpapi:" + Convert.ToBase64String(Encoding.UTF8.GetBytes("ENC:" + plaintext));

        public string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored) || !stored.StartsWith("dpapi:", StringComparison.Ordinal)) return stored;
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(stored["dpapi:".Length..]));
            return decoded.StartsWith("ENC:", StringComparison.Ordinal) ? decoded[4..] : decoded;
        }
    }

    private static string TempConfigPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"sync-cfg-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "config.json");
    }

    [Fact]
    public void MonitorConfigStore_encrypts_secrets_on_save_and_reads_legacy_plaintext()
    {
        var path = TempConfigPath();
        var protector = new FakeProtector();
        try
        {
            var opts = new MonitorOptions
            {
                SyncBaseUrl = "https://sync.example.com",
                ClientId = "cli-abc",
                ClientSecret = "super-secret-value",
                ServerId = "srv-123",
                ServerName = "SC-SLM-01",
                Purpose = "SLM",
                IntervalSeconds = 120,
                Services = ["SnowLicenseManagerWeb"],
                Folders = [new FolderWatchOptions { Path = @"C:\Queue", IsErrorFolder = false }],
                Database = new DatabaseProbeOptions
                {
                    ConnectionString = "Server=db01;Integrated Security=True;",
                    Databases = ["SnowLicenseManager"],
                    TimeoutSeconds = 7
                }
            };

            MonitorConfigStore.Save(path, opts, protector);
            var rawJson = File.ReadAllText(path);
            Assert.DoesNotContain("super-secret-value", rawJson);
            Assert.DoesNotContain("Server=db01", rawJson);
            Assert.Contains("dpapi:", rawJson);

            var loaded = MonitorConfigStore.Load(path, protector);
            Assert.Equal("super-secret-value", loaded.ClientSecret);
            Assert.Equal("Server=db01;Integrated Security=True;", loaded.Database!.ConnectionString);
            Assert.Equal(["SnowLicenseManager"], loaded.Database.Databases);
            Assert.Equal(120, loaded.IntervalSeconds);

            // Legacy plaintext config still loads cleanly
            File.WriteAllText(path, """{"Monitor":{"SyncBaseUrl":"https://sync.example.com","ClientId":"c1","ClientSecret":"plain-secret","ServerName":"LEG-01"}}""");
            var legacy = MonitorConfigStore.Load(path, protector);
            Assert.Equal("plain-secret", legacy.ClientSecret);
            Assert.Equal("LEG-01", legacy.ServerName);
        }
        finally
        {
            var dir = Path.GetDirectoryName(path)!;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Installing_with_a_setup_file_takes_the_sign_in_from_it_over_the_installer_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sync monitor " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            var file = Path.Combine(dir, "sync-monitor-SC-01.json");
            File.WriteAllText(file, """
            {"schemaVersion":1,"monitor":{"syncBaseUrl":"https://sync.example.com","serverId":"srv-9","accountId":null,"serverName":"SC-01",
             "purpose":"Snow DB","intervalSeconds":300,"services":["MSSQLSERVER"],"clientId":"cli-file","clientSecret":"sec-file"}}
            """);
            var protector = new FakeProtector();
            // A pasted, quoted path with a space arrives split in two
            var parts = file.Split(' ', 2);
            var args = new List<string> { "--apply-install", "--config", path, "--import-file", parts[0] };
            args.AddRange(parts[1].Split(' '));
            args.AddRange(["--sync-url", "https://", "--client-id", "", "--client-secret", "", "--server-name", "THISBOX", "--purpose", "SLM", "--apply-preset", "false"]);

            Assert.Equal(0, InstallCliRunner.Run([.. args], protector, []));

            Assert.DoesNotContain("sec-file", File.ReadAllText(path));
            var saved = MonitorConfigStore.Load(path, protector);
            Assert.Equal(("https://sync.example.com", "cli-file", "sec-file", "srv-9", "SC-01", "Snow DB"),
                (saved.SyncBaseUrl, saved.ClientId, saved.ClientSecret, saved.ServerId, saved.ServerName, saved.Purpose));
            Assert.Throws<FileNotFoundException>(() => InstallCliRunner.Run(["--config", path, "--import-file", file + ".missing"], protector, []));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ImportSetupBundle_merges_server_identity_and_preserves_existing_credentials()
    {
        var existing = new MonitorOptions
        {
            SyncBaseUrl = "https://old.example.com",
            ClientId = "cli-existing",
            ClientSecret = "existing-secret",
            Database = new DatabaseProbeOptions { ConnectionString = "Server=localhost;", Databases = ["SnowInventory"] }
        };

        const string bundle = """
        {
          "schemaVersion": 1,
          "monitor": {
            "syncBaseUrl": "https://sync.prod.example.com",
            "serverId": "srv-spe2-01",
            "accountId": null,
            "serverName": "SC-SPE2-SLM01",
            "purpose": "SLM",
            "intervalSeconds": 180,
            "services": ["SnowLicenseManagerWeb", "SnowUpdateService"],
            "folders": [{ "path": "C:\\Incoming", "isErrorFolder": false }]
          }
        }
        """;

        var merged = MonitorConfigStore.ImportSetupBundle(bundle, existing);
        Assert.Equal("https://sync.prod.example.com", merged.SyncBaseUrl);
        Assert.Equal("srv-spe2-01", merged.ServerId);
        Assert.Null(merged.AccountId);
        Assert.Equal("SC-SPE2-SLM01", merged.ServerName);
        Assert.Equal("SLM", merged.Purpose);
        Assert.Equal(180, merged.IntervalSeconds);
        Assert.Equal(["SnowLicenseManagerWeb", "SnowUpdateService"], merged.Services);
        Assert.Single(merged.Folders);
        // Existing credentials and DB settings preserved
        Assert.Equal("cli-existing", merged.ClientId);
        Assert.Equal("existing-secret", merged.ClientSecret);
        Assert.Equal("Server=localhost;", merged.Database!.ConnectionString);
    }

    [Fact]
    public void ServerRolePresets_covers_all_purposes_and_prefers_installed_services()
    {
        Assert.Equal(6, ServerRolePresets.AllPurposes.Count);
        foreach (var purpose in ServerRolePresets.AllPurposes)
        {
            var preset = ServerRolePresets.GetPreset(purpose);
            Assert.NotEmpty(preset.DefaultServices);
            Assert.Equal(purpose, preset.Purpose);
        }

        var installed = new List<DiscoveredService>
        {
            new("MSSQL$SNOW01", "SQL Server (SNOW01)", "Running", true),
            new("SQLAgent$SNOW01", "SQL Server Agent (SNOW01)", "Running", true),
            new("Spooler", "Print Spooler", "Running", false)
        };

        var matched = ServerRolePresets.ResolvePresetServices("Snow DB", installed);
        Assert.Equal(["MSSQL$SNOW01", "SQLAgent$SNOW01"], matched);
        Assert.True(ServerRolePresets.GetPreset("Snow DB").EnableDatabaseProbeByDefault);
    }

    [Fact]
    public void InstallCliRunner_imports_bundle_applies_overrides_and_preserves_on_upgrade()
    {
        var path = TempConfigPath();
        var importPath = Path.Combine(Path.GetDirectoryName(path)!, "setup.json");
        var protector = new FakeProtector();
        try
        {
            File.WriteAllText(importPath, """
            {
              "schemaVersion": 1,
              "monitor": {
                "syncBaseUrl": "https://sync.example.com",
                "serverId": "srv-77",
                "serverName": "SC-INV-01",
                "purpose": "Snow Inventory Server",
                "intervalSeconds": 240,
                "services": ["SnowInventoryServer5"]
              }
            }
            """);

            var rc = InstallCliRunner.Run(
                [
                    "--apply-install",
                    "--config", path,
                    "--import-file", importPath,
                    "--client-id", "cli-mon",
                    "--client-secret", "cli-sec",
                    "--apply-preset", "true"
                ],
                protector,
                [new DiscoveredService("SnowInventoryServer5", "Snow Inventory Server", "Running", true)]);
            Assert.Equal(0, rc);

            var raw = File.ReadAllText(path);
            Assert.DoesNotContain("cli-sec", raw);

            // Simulate MSI upgrade with blank client secret: existing secret must be preserved
            var rc2 = InstallCliRunner.Run(
                [
                    "--apply-install",
                    "--config", path,
                    "--client-id", "",
                    "--client-secret", "",
                    "--interval", "300"
                ],
                protector,
                []);
            Assert.Equal(0, rc2);

            var upgraded = MonitorConfigStore.Load(path, protector);
            Assert.Equal("cli-mon", upgraded.ClientId);
            Assert.Equal("cli-sec", upgraded.ClientSecret);
            Assert.Equal("srv-77", upgraded.ServerId);
            Assert.Equal(300, upgraded.IntervalSeconds);
            Assert.Contains("SnowInventoryServer5", upgraded.Services);
        }
        finally
        {
            var dir = Path.GetDirectoryName(path)!;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MonitorWorker_waits_gracefully_when_unconfigured_then_sends_after_config_saved()
    {
        var path = TempConfigPath();
        var protector = new FakeProtector();
        var sentCount = 0;
        try
        {
            var provider = new MonitorConfigFileProvider(path, protector);
            var worker = new MonitorWorker(
                new DummyHostProbe(),
                new DummyServiceProbe(),
                new DummyFolderProbe(),
                new DummyDbProbe(),
                provider,
                _ => new DummyHeartbeatClient(() => sentCount++),
                NullLogger<MonitorWorker>.Instance);

            // Before config.json exists, RunOnceAsync returns cleanly without throwing
            await worker.RunOnceAsync(CancellationToken.None);
            Assert.Equal(0, sentCount);

            MonitorConfigStore.Save(path, new MonitorOptions
            {
                SyncBaseUrl = "https://sync.example.com",
                ClientId = "cli-1",
                ClientSecret = "sec-1",
                ServerName = "SLM-HOT-01",
                Purpose = "SLM"
            }, protector);
            // Force timestamp change so file cache reloads
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));

            await worker.RunOnceAsync(CancellationToken.None);
            Assert.Equal(1, sentCount);
        }
        finally
        {
            var dir = Path.GetDirectoryName(path)!;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class DummyHostProbe : IHostMetricsProbe
    {
        public Task<HostMetrics> ProbeAsync(CancellationToken ct)
            => Task.FromResult(new HostMetrics(15, 4.0, 16, [], "Windows Server 2022"));
    }

    private sealed class DummyServiceProbe : IServiceProbe
    {
        public IReadOnlyList<ServiceStatusPayload> Probe(IReadOnlyList<string> serviceNames) => [];
    }

    private sealed class DummyFolderProbe : IFolderProbe
    {
        public IReadOnlyList<FolderStatusPayload> Probe(IReadOnlyList<FolderWatchOptions> folders, DateTimeOffset now) => [];
    }

    private sealed class DummyDbProbe : IDatabaseProbe
    {
        public Task<DatabaseStatusPayload?> ProbeAsync(DatabaseProbeOptions? options, CancellationToken ct)
            => Task.FromResult<DatabaseStatusPayload?>(null);
    }

    private sealed class DummyHeartbeatClient(Action onSend) : IHeartbeatClient
    {
        public Task SendHeartbeatAsync(HeartbeatPayload payload, CancellationToken ct)
        {
            onSend();
            return Task.CompletedTask;
        }
    }
}
