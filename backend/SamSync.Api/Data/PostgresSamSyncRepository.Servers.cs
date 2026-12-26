using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Master servers on the Servers tab.
public sealed partial class PostgresSamSyncRepository
{
    public Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default) => ListServersAsync(null, ct);

    // onlyId lets create/update return the saved server without reading the whole table.
    private async Task<IReadOnlyList<MasterServer>> ListServersAsync(Guid? onlyId, CancellationToken ct)
    {
        var servers = await db.MasterServers.AsNoTracking()
            .Where(s => s.ArchivedAt == null && (onlyId == null || s.Id == onlyId))
            .ToListAsync(ct);
        var accountIds = servers.Select(s => s.AccountId).OfType<Guid>().Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        var now = DateTimeOffset.UtcNow;
        return servers.Select(s =>
        {
            var folders = DeserializeList<ServerFolderStatus>(s.FoldersJson);
            return new MasterServer
            {
                Id = s.Id.ToString(),
                ServerName = s.ServerName,
                AccountId = s.AccountId?.ToString() ?? string.Empty,
                AccountName = s.AccountId is Guid aid && accounts.TryGetValue(aid, out var an) ? an : string.Empty,
                Owner = s.ServerOwner,
                Purpose = s.ServerPurpose,
                ApplicationVersion = s.AppVersion ?? string.Empty,
                OperatingSystem = s.OperatingSystem ?? string.Empty,
                CpuSpec = s.CpuSpec ?? string.Empty,
                RamGb = s.RamGb,
                DiskStorageSummary = s.DiskStorageSummary ?? string.Empty,
                BackupMethod = s.BackupMethod ?? string.Empty,
                BackupFrequency = s.BackupFrequency ?? string.Empty,
                BackupRetentionPeriod = s.BackupRetentionPeriod ?? string.Empty,
                HardwareSpecStatus = s.HwSpecRag,
                HardwareSpecComment = s.HwSpecComment ?? string.Empty,
                ApplicationVersionStatus = s.AppVersionRag,
                ApplicationVersionComment = s.AppVersionComment ?? string.Empty,
                CpuUsagePercent = (int)Math.Round(s.LatestCpuUsagePct ?? 0),
                RamUsageGb = (double)(s.LatestRamUsageGb ?? 0),
                Drives = DeserializeList<ServerDrive>(s.DrivesJson),
                Services = DeserializeList<ServerService>(s.ServicesJson),
                Automations = DeserializeList<ServerAutomation>(s.AutomationsJson),
                LastTelemetryAt = s.LastTelemetryAt?.ToString("O"),
                MonitorRag = s.LastTelemetryAt is DateTimeOffset at
                    ? ServerMonitorRules.ApplyStaleness(s.MonitorRag, at, now)
                    : null,
                Folders = folders.Count > 0 || s.LastTelemetryAt.HasValue ? folders : null,
                Database = DeserializeObject<ServerDatabaseStatus>(s.DatabaseJson)
            };
        }).ToList();
    }

    public async Task<ServerMutationResult> CreateServerAsync(MasterServer server, string actorEmail, CancellationToken ct = default)
    {
        var name = server.ServerName.Trim();
        if (await db.MasterServers.AnyAsync(s => s.ServerName == name, ct))
        {
            return new ServerMutationResult(ServerMutationStatus.NameTaken);
        }

        Guid? accountId = null;
        if (Guid.TryParse(server.AccountId, out var aid))
        {
            if (!await db.Accounts.AnyAsync(a => a.Id == aid && a.ArchivedAt == null, ct))
            {
                return new ServerMutationResult(ServerMutationStatus.AccountNotFound);
            }
            accountId = aid;
        }

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var entity = new SamMasterServer
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            ServerName = name,
            CreatedAt = now,
            CreatedByUserId = actor?.Id
        };
        ApplyServerFields(entity, server, actor?.Id, now);
        db.MasterServers.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "ServerCreated", "samsync", "master_servers", entity.Id, new { entity.ServerName, entity.AccountId }, now);
        await db.SaveChangesAsync(ct);

        return new ServerMutationResult(ServerMutationStatus.Success, (await ListServersAsync(entity.Id, ct)).Single());
    }

    public async Task<ServerMutationResult> UpdateServerAsync(string id, MasterServer updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var serverId)) return new ServerMutationResult(ServerMutationStatus.NotFound);
        var entity = await db.MasterServers.FirstOrDefaultAsync(s => s.Id == serverId && s.ArchivedAt == null, ct);
        if (entity is null) return new ServerMutationResult(ServerMutationStatus.NotFound);

        var name = updated.ServerName.Trim();
        if (!string.IsNullOrWhiteSpace(name) && name != entity.ServerName)
        {
            if (await db.MasterServers.AnyAsync(s => s.ServerName == name && s.Id != serverId, ct))
            {
                return new ServerMutationResult(ServerMutationStatus.NameTaken);
            }
            entity.ServerName = name;
        }

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        ApplyServerFields(entity, updated, actor?.Id, now);
        AddAuditLog(actor?.Id, actorEmail, "ServerUpdated", "samsync", "master_servers", entity.Id,
            new { entity.ServerName, entity.AppVersion, entity.HwSpecRag, entity.AppVersionRag }, now);
        await db.SaveChangesAsync(ct);

        return new ServerMutationResult(ServerMutationStatus.Success, (await ListServersAsync(serverId, ct)).Single());
    }

    public async Task<ServerMutationResult> RecordServerHeartbeatAsync(ServerHeartbeatRequest heartbeat, CancellationToken ct = default)
    {
        SamMasterServer? entity = null;
        if (!string.IsNullOrWhiteSpace(heartbeat.ServerId))
        {
            if (!Guid.TryParse(heartbeat.ServerId, out var serverId)) return new ServerMutationResult(ServerMutationStatus.NotFound);
            entity = await db.MasterServers.FirstOrDefaultAsync(s => s.Id == serverId && s.ArchivedAt == null, ct);
            if (entity is null) return new ServerMutationResult(ServerMutationStatus.NotFound);
        }
        else
        {
            var name = heartbeat.ServerName.Trim();
            Guid? accountId = Guid.TryParse(heartbeat.AccountId, out var aid) ? aid : null;
            var lowered = name.ToLowerInvariant();
            entity = await db.MasterServers.FirstOrDefaultAsync(
                s => s.ArchivedAt == null && s.AccountId == accountId && s.ServerName.ToLower() == lowered, ct);

            if (entity is null)
            {
                if (accountId is not Guid validAccountId
                    || !await db.Accounts.AnyAsync(a => a.Id == validAccountId && a.ArchivedAt == null, ct))
                {
                    return new ServerMutationResult(ServerMutationStatus.AccountNotFound);
                }

                if (await db.MasterServers.AnyAsync(s => s.ServerName.ToLower() == lowered, ct))
                {
                    return new ServerMutationResult(ServerMutationStatus.NameTaken);
                }

                var createdAt = DateTimeOffset.UtcNow;
                entity = new SamMasterServer
                {
                    Id = Guid.NewGuid(),
                    AccountId = validAccountId,
                    ServerName = name,
                    ServerOwner = "Softcat Owned",
                    ServerPurpose = string.IsNullOrWhiteSpace(heartbeat.Purpose) ? "SLM" : heartbeat.Purpose.Trim(),
                    CreatedAt = createdAt,
                    UpdatedAt = createdAt
                };
                db.MasterServers.Add(entity);
            }
        }

        var now = DateTimeOffset.UtcNow;
        var telemetryAt = heartbeat.CheckedAt is { } checkedAt && checkedAt <= now ? checkedAt : now;
        var ramTotalGb = heartbeat.RamTotalGb is > 0 ? heartbeat.RamTotalGb.Value : entity.RamGb;
        var eval = ServerMonitorRules.Evaluate(heartbeat, ramTotalGb);

        if (!string.IsNullOrWhiteSpace(heartbeat.Purpose)) entity.ServerPurpose = heartbeat.Purpose.Trim();
        if (!string.IsNullOrWhiteSpace(heartbeat.OperatingSystem)) entity.OperatingSystem = heartbeat.OperatingSystem.Trim();
        if (heartbeat.RamTotalGb is > 0) entity.RamGb = heartbeat.RamTotalGb.Value;

        entity.LatestCpuUsagePct = heartbeat.CpuUsagePercent;
        entity.LatestRamUsageGb = (decimal)Math.Round(heartbeat.RamUsageGb, 2);
        entity.DrivesJson = System.Text.Json.JsonSerializer.Serialize(heartbeat.Drives ?? [], JsonOptions);
        entity.ServicesJson = System.Text.Json.JsonSerializer.Serialize(heartbeat.Services ?? [], JsonOptions);
        entity.FoldersJson = System.Text.Json.JsonSerializer.Serialize(eval.Folders, JsonOptions);
        entity.DatabaseJson = eval.Database is null ? null : System.Text.Json.JsonSerializer.Serialize(eval.Database, JsonOptions);
        entity.MonitorRag = eval.MonitorRag;
        entity.LastTelemetryAt = telemetryAt;
        entity.UpdatedAt = now;

        db.ServerPerformanceLogs.Add(new SamServerPerformanceLog
        {
            Id = Guid.NewGuid(),
            ServerId = entity.Id,
            CheckedInAt = telemetryAt,
            CpuUsagePct = heartbeat.CpuUsagePercent,
            RamUsageGb = (decimal)Math.Round(heartbeat.RamUsageGb, 2)
        });

        await db.SaveChangesAsync(ct);
        return new ServerMutationResult(ServerMutationStatus.Success, (await ListServersAsync(entity.Id, ct)).Single());
    }

    /// <summary>
    /// Copies the fields a person edits on the Servers tab. The account link and the
    /// telemetry (CPU/RAM usage, drives, services, automations) come from monitoring and are left alone.
    /// </summary>
    private static void ApplyServerFields(SamMasterServer entity, MasterServer src, Guid? actorId, DateTimeOffset now)
    {
        entity.ServerOwner = src.Owner;
        entity.ServerPurpose = src.Purpose;
        entity.AppVersion = NullIfBlank(src.ApplicationVersion);
        entity.OperatingSystem = NullIfBlank(src.OperatingSystem);
        entity.CpuSpec = NullIfBlank(src.CpuSpec);
        entity.RamGb = src.RamGb;
        entity.DiskStorageSummary = NullIfBlank(src.DiskStorageSummary);
        entity.BackupMethod = NullIfBlank(src.BackupMethod);
        entity.BackupFrequency = NullIfBlank(src.BackupFrequency);
        entity.BackupRetentionPeriod = NullIfBlank(src.BackupRetentionPeriod);
        entity.HwSpecRag = src.HardwareSpecStatus;
        entity.HwSpecComment = NullIfBlank(src.HardwareSpecComment);
        entity.AppVersionRag = src.ApplicationVersionStatus;
        entity.AppVersionComment = NullIfBlank(src.ApplicationVersionComment);
        entity.OverallRag = ServerValidation.WorstRag(src.HardwareSpecStatus, src.ApplicationVersionStatus);
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actorId;
    }
}
