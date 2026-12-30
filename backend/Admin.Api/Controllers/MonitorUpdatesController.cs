using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Admin.Api.Auth;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Service Monitor releases, per-server updates and pushed settings (issue #755), for Connections, Server monitor.
/// Admins only, every change audited, and off while SAMSync and ORBIT are showing demo data.
/// </summary>
[ApiController]
[Route("api/server-monitor")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class MonitorUpdatesController(IServiceProvider services, MonitorReleaseSource source, IMonitorReleaseStore store) : ControllerBase
{
    private const int MaxServers = 500;

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ServersPayload(List<Guid> ServerIds);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record TestGroupPayload(List<Guid> ServerIds, bool TestGroup);

    /// <summary>Only the fields given change. Anything else in the request, a sign-in or connection string included, is refused.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record SettingsPayload(List<Guid> ServerIds, int? IntervalSeconds, string? Purpose, List<string>? Services, List<MonitorFolder>? Folders);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CustomerPayload(bool UpdatesOn);

    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();

    private Guid? CurrentAdminId() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static Task<bool> DemoAsync(SamSyncDbContext db, CancellationToken ct) =>
        db.AppSettings.AsNoTracking().AnyAsync(s => s.Key == DataModes.SettingKey && s.Value == DataModes.Demo, ct);

    [HttpGet("updates")]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (Db is not { } db)
            return Ok(new { demo = false, signedReleases = source.SignedReleasesSetUp, release = (object?)null, downloaded = (object?)null, servers = Array.Empty<object>(), customers = Array.Empty<object>() });

        var releases = await db.MonitorReleases.AsNoTracking().ToListAsync(ct);
        var current = releases.FirstOrDefault(r => r.State is MonitorRules.Testing or MonitorRules.Released);
        var downloaded = releases.Where(r => r.State == "Downloaded" && Newer(r.Version, current?.Version))
            .OrderByDescending(r => MonitorRules.ParseVersion(r.Version)).FirstOrDefault();

        var servers = await db.MasterServers.AsNoTracking().Where(s => s.ArchivedAt == null).OrderBy(s => s.ServerName).ToListAsync(ct);
        var rows = await db.MonitorServers.AsNoTracking().ToDictionaryAsync(m => m.ServerId, ct);
        var links = (await db.ServerAccounts.AsNoTracking().ToListAsync(ct)).ToLookup(l => l.ServerId, l => l.AccountId);
        var off = (await db.MonitorUpdatesOff.AsNoTracking().Select(o => o.AccountId).ToListAsync(ct)).ToHashSet();
        var names = await db.Accounts.AsNoTracking().Where(a => a.ArchivedAt == null).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        List<Guid> CustomersOf(SamMasterServer s) => [.. links[s.Id].Union(s.AccountId is { } a ? [a] : [])];
        var onServers = servers.SelectMany(CustomersOf).Concat(off).Distinct().Where(names.ContainsKey);

        return Ok(new
        {
            demo = await DemoAsync(db, ct),
            signedReleases = source.SignedReleasesSetUp,
            release = current is null ? null : new
            {
                current.Version,
                current.State,
                current.Paused,
                current.BuiltAt,
                commit = current.CommitSha,
                healthyTestServers = servers.Count(s => rows.TryGetValue(s.Id, out var m) && IsHealthyTester(m, current.Version)),
            },
            downloaded = downloaded is null ? null : new { downloaded.Version, downloaded.BuiltAt, commit = downloaded.CommitSha },
            servers = servers.Select(s =>
            {
                var m = rows.GetValueOrDefault(s.Id);
                return new
                {
                    s.Id,
                    s.ServerName,
                    customers = CustomersOf(s).Where(names.ContainsKey).Select(id => names[id]).Order().ToList(),
                    updatesOff = CustomersOf(s).Any(off.Contains),
                    agentVersion = m?.AgentVersion,
                    updateVersion = m?.UpdateVersion,
                    updateState = m?.UpdateState,
                    updateError = m?.UpdateError,
                    settingsError = m?.SettingsError,
                    settingsRevision = m?.SettingsRevision ?? 0,
                    appliedRevision = m?.AppliedRevision ?? 0,
                    testGroup = m?.TestGroup ?? false,
                    installNow = current is not null && m?.InstallNowVersion == current.Version,
                    blocked = current is not null && m?.FailedVersion == current.Version,
                    reported = m?.AgentVersion is null ? null : Reported(s, m),
                    pending = m is not null && m.SettingsRevision > m.AppliedRevision ? Pushed(m) : null,
                };
            }),
            customers = onServers.Select(id => new { id, name = names[id], updatesOn = !off.Contains(id) }).OrderBy(c => c.name),
        });
    }

    [HttpPost("release/check")]
    public async Task<IActionResult> Check(CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        var temp = Path.Combine(Path.GetTempPath(), $"monitor-{Guid.NewGuid():N}.msi");
        try
        {
            var found = await source.ManifestAsync(ct);
            var version = found.Manifest.Version;
            if (await db.MonitorReleases.AsNoTracking().FirstOrDefaultAsync(r => r.Version == version, ct) is { } kept)
            {
                return kept.MsiSha256 == found.Manifest.MsiSha256
                    ? Ok(new { message = $"No new release. {version} is already here." })
                    : Conflict(new { error = $"Version {version} is already here with a different installer, so it wasn't replaced." });
            }
            await source.DownloadMsiAsync(found.Manifest, temp, ct);
            if (!await store.SaveAsync(version, temp, ct))
                return Conflict(new { error = $"A different installer is already stored for {version}, so it wasn't replaced." });
            db.MonitorReleases.Add(new SamMonitorRelease
            {
                Version = version,
                CommitSha = found.Manifest.Commit,
                MsiSha256 = found.Manifest.MsiSha256,
                MsiSize = found.Manifest.MsiSize,
                Manifest = found.ManifestBytes,
                KeyId = found.KeyId,
                Signature = found.Signature,
                BuiltAt = found.Manifest.BuiltAt.ToUniversalTime(),
                CreatedByUserId = CurrentAdminId(),
            });
            Audit(db, "MonitorReleaseDownloaded", "monitor_releases", null, new { version, found.Manifest.Commit, found.KeyId });
            await db.SaveChangesAsync(ct);
            return Ok(new { message = $"Version {version} is ready to approve." });
        }
        catch (InvalidDataException ex)
        {
            return Conflict(new { error = ex.Message });
        }
        finally
        {
            System.IO.File.Delete(temp);
        }
    }

    [HttpPost("release/{version}/test")]
    public async Task<IActionResult> ApproveForTest(string version, CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        var release = await db.MonitorReleases.FirstOrDefaultAsync(r => r.Version == version, ct);
        if (release is null) return NotFound(new { error = "That release wasn't found." });
        var current = await CurrentAsync(db, ct);
        if (!Newer(release.Version, current?.Version)) return Conflict(new { error = $"Version {current!.Version} is already approved. Only a newer one can replace it." });
        if (current is not null)
        {
            current.State = "Superseded";
            await db.SaveChangesAsync(ct); // first: only one release may be current
        }
        release.State = MonitorRules.Testing;
        release.Paused = false;
        Audit(db, "MonitorReleaseApprovedForTest", "monitor_releases", null, new { version, replaced = current?.Version });
        await db.SaveChangesAsync(ct);
        return Ok(new { message = $"Version {version} is approved for the test group." });
    }

    [HttpPost("release/{version}/everyone")]
    public async Task<IActionResult> ReleaseToEveryone(string version, CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        var release = await CurrentAsync(db, ct);
        if (release is null || release.Version != version || release.State != MonitorRules.Testing)
            return Conflict(new { error = "Only the release the test group has can be released to everyone." });
        var testers = await db.MonitorServers.AsNoTracking()
            .Where(m => m.TestGroup && db.MasterServers.Any(s => s.Id == m.ServerId && s.ArchivedAt == null)).ToListAsync(ct);
        if (!testers.Any(m => IsHealthyTester(m, version)))
            return Conflict(new { error = $"No test server is healthy on {version} yet." });
        release.State = MonitorRules.Released;
        Audit(db, "MonitorReleaseReleased", "monitor_releases", null, new { version });
        await db.SaveChangesAsync(ct);
        return Ok(new { message = $"Version {version} is released to everyone." });
    }

    [HttpPost("release/{version}/pause")]
    public Task<IActionResult> Pause(string version, CancellationToken ct) => SetPausedAsync(version, true, ct);

    [HttpPost("release/{version}/resume")]
    public Task<IActionResult> Resume(string version, CancellationToken ct) => SetPausedAsync(version, false, ct);

    private async Task<IActionResult> SetPausedAsync(string version, bool paused, CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        var release = await CurrentAsync(db, ct);
        if (release is null || release.Version != version) return Conflict(new { error = "That release isn't the current one." });
        release.Paused = paused;
        Audit(db, paused ? "MonitorReleasePaused" : "MonitorReleaseResumed", "monitor_releases", null, new { version });
        await db.SaveChangesAsync(ct);
        return Ok(new { message = paused ? $"Version {version} is paused." : $"Version {version} is being sent out again." });
    }

    [HttpPut("servers/test-group")]
    public async Task<IActionResult> TestGroup([FromBody] TestGroupPayload payload, CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        var (servers, bad) = await ServersAsync(db, payload.ServerIds, ct);
        if (servers is null) return bad!;
        foreach (var (server, row) in servers)
        {
            var m = row ?? db.MonitorServers.Add(new SamMonitorServer { ServerId = server.Id }).Entity;
            m.TestGroup = payload.TestGroup;
        }
        Audit(db, "MonitorTestGroupChanged", "monitor_servers", Only(payload.ServerIds), new { payload.ServerIds, payload.TestGroup });
        await db.SaveChangesAsync(ct);
        return Ok(new { message = payload.TestGroup ? "Added to the test group." : "Removed from the test group." });
    }

    [HttpPost("servers/install-now")]
    public async Task<IActionResult> InstallNow([FromBody] ServersPayload payload, CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        var (servers, bad) = await ServersAsync(db, payload.ServerIds, ct);
        if (servers is null) return bad!;
        var release = await CurrentAsync(db, ct);
        if (release is null || release.Paused) return Conflict(new { error = "There's no release being sent out. Approve or resume one first." });
        var off = await db.MonitorUpdatesOff.Select(o => o.AccountId).ToListAsync(ct);
        foreach (var (server, row) in servers)
        {
            var why = row?.AgentVersion is null ? "needs a manual install first"
                : release.State == MonitorRules.Testing && !row.TestGroup ? "isn't in the test group"
                : !Newer(release.Version, row.AgentVersion) ? $"already has {row.AgentVersion}"
                : row.FailedVersion == release.Version ? "failed this version; choose Retry first"
                : (server.AccountId is { } a && off.Contains(a)) || await db.ServerAccounts.AnyAsync(l => l.ServerId == server.Id && off.Contains(l.AccountId), ct)
                    ? "has a customer with updates switched off" : null;
            if (why is not null) return Conflict(new { error = $"{server.ServerName} {why}. Nothing was changed." });
            row!.InstallNowVersion = release.Version;
        }
        Audit(db, "MonitorInstallNow", "monitor_servers", Only(payload.ServerIds), new { payload.ServerIds, release.Version });
        await db.SaveChangesAsync(ct);
        return Ok(new { message = "They install at their next check-in." });
    }

    [HttpPost("servers/retry")]
    public async Task<IActionResult> Retry([FromBody] ServersPayload payload, CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        var (servers, bad) = await ServersAsync(db, payload.ServerIds, ct);
        if (servers is null) return bad!;
        foreach (var (_, row) in servers)
        {
            if (row is null) continue;
            row.FailedVersion = null;
            if (row.UpdateState is "failed" or "rolledBack") (row.UpdateState, row.UpdateError) = (null, null);
        }
        Audit(db, "MonitorRetry", "monitor_servers", Only(payload.ServerIds), new { payload.ServerIds });
        await db.SaveChangesAsync(ct);
        return Ok(new { message = "The update is offered again in the next install window." });
    }

    [HttpPut("servers/settings")]
    public async Task<IActionResult> Settings([FromBody] SettingsPayload payload, CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        if (payload.IntervalSeconds is null && payload.Purpose is null && payload.Services is null && payload.Folders is null)
            return BadRequest(new { error = "Choose at least one setting to change." });
        var (servers, bad) = await ServersAsync(db, payload.ServerIds, ct);
        if (servers is null) return bad!;
        foreach (var (server, row) in servers)
        {
            if (row?.AgentVersion is null) return Conflict(new { error = $"{server.ServerName} needs a manual install before its settings can be changed. Nothing was changed." });
            // Unchosen fields keep what is waiting to be applied, otherwise what the server reports
            var keep = (row.SettingsRevision > row.AppliedRevision ? Pushed(row) : null) ?? Reported(server, row);
            // Every field is sent, so one the server hasn't reported can't be guessed
            if (payload.IntervalSeconds is null && keep.IntervalSeconds == 0)
                return Conflict(new { error = $"{server.ServerName} hasn't reported its check-in interval yet. Choose one, or wait for its next check-in. Nothing was changed." });
            var settings = new MonitorSettings(
                payload.IntervalSeconds ?? keep.IntervalSeconds,
                payload.Purpose ?? keep.Purpose,
                payload.Services?.Select(s => s?.Trim() ?? "").ToList() ?? keep.Services,
                payload.Folders ?? keep.Folders);
            if (MonitorRules.Validate(settings) is { } error) return BadRequest(new { error = $"{server.ServerName}: {error} Nothing was changed." });
            row.SettingsJson = JsonSerializer.Serialize(settings, JsonSerializerOptions.Web);
            row.SettingsRevision = Math.Max(row.SettingsRevision, row.AppliedRevision) + 1;
            row.SettingsError = null;
        }
        Audit(db, "MonitorSettingsPushed", "monitor_servers", Only(payload.ServerIds),
            new { payload.ServerIds, payload.IntervalSeconds, payload.Purpose, payload.Services, payload.Folders });
        await db.SaveChangesAsync(ct);
        return Ok(new { message = "The new settings are sent at each server's next check-in." });
    }

    [HttpPut("customers/{accountId:guid}")]
    public async Task<IActionResult> Customer(Guid accountId, [FromBody] CustomerPayload payload, CancellationToken ct)
    {
        var (db, refused) = await ForChangeAsync(ct);
        if (db is null) return refused!;
        if (!await db.Accounts.AnyAsync(a => a.Id == accountId, ct)) return NotFound(new { error = "That customer wasn't found." });
        var row = await db.MonitorUpdatesOff.FirstOrDefaultAsync(o => o.AccountId == accountId, ct);
        if (payload.UpdatesOn && row is not null) db.MonitorUpdatesOff.Remove(row);
        if (!payload.UpdatesOn && row is null) db.MonitorUpdatesOff.Add(new SamMonitorUpdatesOff { AccountId = accountId });
        Audit(db, "MonitorCustomerUpdatesChanged", "monitor_updates_off", accountId, new { accountId, payload.UpdatesOn });
        await db.SaveChangesAsync(ct);
        return Ok(new { message = payload.UpdatesOn ? "Updates are on for this customer." : "Updates are off for this customer." });
    }

    private async Task<(SamSyncDbContext?, IActionResult?)> ForChangeAsync(CancellationToken ct)
    {
        if (Db is not { } db) return (null, StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Server monitor updates need the database." }));
        if (await DemoAsync(db, ct)) return (null, Conflict(new { error = "This is off while Sync and ORBIT show demo data." }));
        return (db, null);
    }

    private async Task<(List<(SamMasterServer Server, SamMonitorServer? Row)>?, IActionResult?)> ServersAsync(SamSyncDbContext db, List<Guid>? ids, CancellationToken ct)
    {
        ids = ids?.Distinct().ToList() ?? [];
        if (ids.Count is 0 or > MaxServers) return (null, BadRequest(new { error = $"Choose 1 to {MaxServers} servers." }));
        var servers = await db.MasterServers.AsNoTracking().Where(s => ids.Contains(s.Id) && s.ArchivedAt == null).ToListAsync(ct);
        if (servers.Count != ids.Count) return (null, NotFound(new { error = "One of those servers wasn't found. Reload the page." }));
        var rows = await db.MonitorServers.Where(m => ids.Contains(m.ServerId)).ToDictionaryAsync(m => m.ServerId, ct);
        return (servers.Select(s => (s, rows.GetValueOrDefault(s.Id))).ToList(), null);
    }

    private static Task<SamMonitorRelease?> CurrentAsync(SamSyncDbContext db, CancellationToken ct) =>
        db.MonitorReleases.FirstOrDefaultAsync(r => r.State == MonitorRules.Testing || r.State == MonitorRules.Released, ct);

    private static bool Newer(string version, string? than) => than is null || MonitorRules.ParseVersion(version) > MonitorRules.ParseVersion(than);

    private static bool IsHealthyTester(SamMonitorServer m, string version) =>
        m.TestGroup && m.UpdateState == "healthy" && m.UpdateVersion == version && m.AgentVersion == version;

    private static Guid? Only(List<Guid> ids) => ids.Count == 1 ? ids[0] : null;

    private static MonitorSettings? Pushed(SamMonitorServer m) =>
        m.SettingsJson is { } json ? JsonSerializer.Deserialize<MonitorSettings>(json, JsonSerializerOptions.Web) : null;

    private sealed record ReportedService(string? ServiceName);

    private static MonitorSettings Reported(SamMasterServer s, SamMonitorServer m) => new(
        m.IntervalSeconds ?? 0, // 0: not reported
        s.ServerPurpose,
        List<ReportedService>(s.ServicesJson).Select(x => x.ServiceName ?? "").ToList(),
        List<ReportedFolder>(s.FoldersJson).Select(x => new MonitorFolder(x.Path ?? "", x.IsErrorFolder)).ToList());

    private sealed record ReportedFolder(string? Path, bool IsErrorFolder);

    private static List<T> List<T>(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<T>>(json, JsonSerializerOptions.Web) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Audit(SamSyncDbContext db, string action, string table, Guid? entityId, object diff) =>
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = action,
            EntitySchema = "samsync",
            EntityTable = table,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(diff, JsonSerializerOptions.Web),
            OccurredAt = DateTimeOffset.UtcNow,
        });
}
