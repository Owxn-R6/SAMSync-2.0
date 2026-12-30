using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

public sealed record MonitorUpdateOffer(string Version, string Manifest, string KeyId, string Signature);

public sealed record MonitorSettingsOffer(int Revision, int IntervalSeconds, string Purpose, IReadOnlyList<string> Services, IReadOnlyList<MonitorFolder> Folders);

public sealed record MonitorUpdateResponse(MonitorUpdateOffer? Update, MonitorSettingsOffer? Settings);

/// <summary>
/// Sync's side of monitor updates (issue #755): keeps what a server's own monitor reports and hands it the release and
/// settings meant for it. Callers pass the server id from the sign-in, never one from the request.
/// Without a database (the local demo) there is nothing to hand out.
/// </summary>
public sealed class MonitorUpdates(IServiceProvider services, TimeProvider? clock = null)
{
    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    public async Task RecordReportAsync(Guid serverId, ServerHeartbeatRequest heartbeat, CancellationToken ct = default)
    {
        if (Db is not { } db) return;
        var row = await db.MonitorServers.FirstOrDefaultAsync(m => m.ServerId == serverId, ct);
        if (row is null)
        {
            if (heartbeat.AgentVersion is null) return;
            db.MonitorServers.Add(row = new SamMonitorServer { ServerId = serverId });
        }

        // No version means an agent that can't update itself, so the console says it needs a manual install
        row.AgentVersion = heartbeat.AgentVersion;
        row.IntervalSeconds = heartbeat.IntervalSeconds;
        row.AppliedRevision = heartbeat.SettingsRevision ?? 0;
        row.SettingsError = ServerMonitorRules.SanitizeDatabaseError(heartbeat.SettingsError);
        row.ReportedAt = Now;
        // No update means no change: a finished state is sent until accepted, then dropped. Only Retry clears a failure.
        // A finished state counts only for the version this server was last offered
        if (heartbeat.Update is { } update && (update.State is "downloading" or "installing" || update.Version == row.OfferedVersion))
        {
            if (update.State is "failed" or "rolledBack")
            {
                row.FailedVersion = update.Version;
                row.InstallNowVersion = null;
            }
            row.UpdateVersion = update.Version;
            row.UpdateState = update.State;
            row.UpdateError = ServerMonitorRules.SanitizeDatabaseError(update.Error);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<MonitorUpdateResponse> CheckAsync(Guid serverId, string installedVersion, int settingsRevision, CancellationToken ct = default)
    {
        if (Db is not { } db || !await db.MasterServers.AnyAsync(s => s.Id == serverId && s.ArchivedAt == null, ct)) return new(null, null);
        var row = await db.MonitorServers.FirstOrDefaultAsync(m => m.ServerId == serverId, ct);

        MonitorSettingsOffer? settings = null;
        if (row?.SettingsJson is { } json && row.SettingsRevision > settingsRevision
            && JsonSerializer.Deserialize<MonitorSettings>(json, JsonSerializerOptions.Web) is { } s)
        {
            settings = new(row.SettingsRevision, s.IntervalSeconds, s.Purpose, s.Services, s.Folders);
        }

        var release = await OfferedAsync(db, serverId, row, installedVersion, ct);
        if (release is null) return new(null, settings);
        // Offered only when it has a row: the offer rules need the version the monitor reported
        if (row is not null && row.OfferedVersion != release.Version)
        {
            row.OfferedVersion = release.Version;
            await db.SaveChangesAsync(ct);
        }
        return new(new(release.Version, Convert.ToBase64String(release.Manifest), release.KeyId, release.Signature), settings);
    }

    /// <summary>Whether this version's installer may be sent to this server now, judged on what its monitor last reported.</summary>
    public async Task<bool> MayDownloadAsync(Guid serverId, string version, CancellationToken ct = default)
    {
        if (Db is not { } db || !await db.MasterServers.AnyAsync(s => s.Id == serverId && s.ArchivedAt == null, ct)) return false;
        var row = await db.MonitorServers.AsNoTracking().FirstOrDefaultAsync(m => m.ServerId == serverId, ct);
        return (await OfferedAsync(db, serverId, row, row?.AgentVersion, ct))?.Version == version;
    }

    private async Task<SamMonitorRelease?> OfferedAsync(SamSyncDbContext db, Guid serverId, SamMonitorServer? row, string? installedVersion, CancellationToken ct)
    {
        var release = await db.MonitorReleases.AsNoTracking()
            .FirstOrDefaultAsync(r => r.State == MonitorRules.Testing || r.State == MonitorRules.Released, ct);
        if (release is null) return null;

        var customers = await db.ServerAccounts.Where(l => l.ServerId == serverId).Select(l => l.AccountId)
            .Union(db.MasterServers.Where(s => s.Id == serverId && s.AccountId != null).Select(s => s.AccountId!.Value))
            .ToListAsync(ct);
        var off = await db.MonitorUpdatesOff.AnyAsync(o => customers.Contains(o.AccountId), ct);

        return MonitorRules.IsOffered(release.Version, release.State, release.Paused, installedVersion, row?.TestGroup == true,
            off, row?.FailedVersion, row?.InstallNowVersion, Now) ? release : null;
    }
}
