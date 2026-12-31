using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Master servers on the Servers tab and Estate Health dashboard.
public sealed partial class PostgresSamSyncRepository
{
    public Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default) => ListServersAsync(db.MasterServers, ct);

    public async Task<MasterServer?> GetServerAsync(string id, CancellationToken ct = default)
        => Guid.TryParse(id, out var serverId) ? (await ListServersAsync(db.MasterServers.Where(s => s.Id == serverId), ct)).SingleOrDefault() : null;

    /// <summary>A check-in every few minutes adds up, and the page shows 30 days, so older readings than this go.</summary>
    private const int HistoryDaysKept = 90;

    public async Task<IReadOnlyList<ServerHistoryDay>> GetServerHistoryAsync(string id, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var serverId)) return [];
        var from = DateTimeOffset.UtcNow.AddDays(-30);
        var days = await db.ServerPerformanceLogs.AsNoTracking()
            .Where(l => l.ServerId == serverId && l.CheckedInAt >= from)
            .GroupBy(l => l.CheckedInAt.Date)
            .Select(g => new { Day = g.Key, Cpu = g.Max(l => l.CpuUsagePct), Ram = g.Max(l => l.RamUsageGb) })
            .OrderBy(d => d.Day)
            .ToListAsync(ct);
        return days.Select(d => new ServerHistoryDay(DateOnly.FromDateTime(d.Day), d.Cpu, d.Ram)).ToList();
    }

    public async Task<IReadOnlyList<MasterServer>> GetAccountServersAsync(Account account, CancellationToken ct = default)
    {
        if (!Guid.TryParse(account.Id, out var id)) return [];
        var speEnvs = account.SpeEnvironmentsOf().ToList();
        return await ListServersAsync(db.MasterServers.Where(s => s.AccountId == id
            || db.ServerAccounts.Any(l => l.ServerId == s.Id && l.AccountId == id)
            || speEnvs.Contains(s.SpeEnvironment!)), ct);
    }

    private async Task<IReadOnlyList<MasterServer>> ListServersAsync(IQueryable<SamMasterServer> query, CancellationToken ct)
    {
        var servers = await query.AsNoTracking().Where(s => s.ArchivedAt == null).ToListAsync(ct);
        if (servers.Count == 0) return [];

        var serverIds = servers.Select(s => s.Id).ToList();
        var serverAccounts = await db.ServerAccounts.AsNoTracking()
            .Where(sa => serverIds.Contains(sa.ServerId))
            .ToListAsync(ct);
        var linksByServer = serverAccounts
            .GroupBy(sa => sa.ServerId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.AccountId).Distinct().ToList());

        var accounts = await db.Accounts.AsNoTracking()
            .Select(a => new { a.Id, a.Name, a.ArchivedAt, a.RetiredAt })
            .ToListAsync(ct);
        var accountMap = accounts.ToDictionary(a => a.Id);

        var activeAccountIds = accounts.Where(a => a.ArchivedAt == null && a.RetiredAt == null).Select(a => a.Id).ToList();
        var profiles = await db.AccountProfiles.AsNoTracking()
            .Where(p => activeAccountIds.Contains(p.AccountId))
            .Select(p => new { p.AccountId, p.PlatformLookupId, p.PlatformLocationLookupId, p.IsHotCustomer })
            .ToListAsync(ct);

        var lookupIds = profiles
            .SelectMany(p => new[] { p.PlatformLookupId, p.PlatformLocationLookupId })
            .OfType<Guid>().Distinct().ToList();
        var lookups = lookupIds.Count > 0
            ? await refDb.LookupCatalog.AsNoTracking()
                .Where(l => lookupIds.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct)
            : new Dictionary<Guid, string>();

        var profileByAccount = profiles.ToDictionary(p => p.AccountId);
        var speCustomers = new Dictionary<string, List<ServerImpactedAccount>>(StringComparer.Ordinal);
        foreach (var p in profiles)
        {
            if (p.PlatformLookupId is not Guid platId || p.PlatformLocationLookupId is not Guid locId) continue;
            if (!lookups.TryGetValue(platId, out var plat) || !string.Equals(plat, "SPE", StringComparison.OrdinalIgnoreCase)) continue;
            if (!lookups.TryGetValue(locId, out var loc) || !ServerValidation.SpeEnvironments.Contains(loc)) continue;
            if (!accountMap.TryGetValue(p.AccountId, out var acc) || acc.ArchivedAt != null || acc.RetiredAt != null) continue;
            if (!speCustomers.TryGetValue(loc, out var list))
            {
                list = [];
                speCustomers[loc] = list;
            }
            list.Add(new ServerImpactedAccount { Id = acc.Id.ToString(), Name = acc.Name, IsHotCustomer = p.IsHotCustomer });
        }
        // Customers whose SPE environment isn't their main platform (db/161)
        foreach (var x in await db.AccountPlatforms.AsNoTracking().Where(x => !x.IsMain && x.Platform == "SPE" && activeAccountIds.Contains(x.AccountId)).ToListAsync(ct))
        {
            if (x.Location is not { } loc || !ServerValidation.SpeEnvironments.Contains(loc) || !accountMap.TryGetValue(x.AccountId, out var acc)) continue;
            if (!speCustomers.TryGetValue(loc, out var list)) speCustomers[loc] = list = [];
            if (list.All(a => a.Id != acc.Id.ToString()))
                list.Add(new ServerImpactedAccount { Id = acc.Id.ToString(), Name = acc.Name, IsHotCustomer = profileByAccount.GetValueOrDefault(acc.Id)?.IsHotCustomer == true });
        }

        var creatorIds = servers.Select(s => s.CreatedByUserId).OfType<Guid>().Distinct().ToList();
        var creators = await db.Users.AsNoTracking()
            .Where(u => creatorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var monitors = await db.MonitorServers.AsNoTracking()
            .Where(m => serverIds.Contains(m.ServerId))
            .Select(m => new { m.ServerId, m.AgentVersion, m.IntervalSeconds })
            .ToDictionaryAsync(m => m.ServerId, ct);

        var now = DateTimeOffset.UtcNow;
        return servers.Select(s =>
        {
            var hostingType = ServerValidation.NormalizeHostingType(s.HostingType);
            var speEnv = ServerValidation.NormalizeSpeEnvironment(hostingType, s.SpeEnvironment);
            var linkedIds = linksByServer.GetValueOrDefault(s.Id) ?? [];

            var impactedMap = new Dictionary<string, ServerImpactedAccount>(StringComparer.Ordinal);
            if (s.AccountId is Guid primaryId && accountMap.TryGetValue(primaryId, out var primaryAcc) && primaryAcc.ArchivedAt == null && primaryAcc.RetiredAt == null)
            {
                var isHot = profileByAccount.TryGetValue(primaryId, out var prof) && prof.IsHotCustomer;
                impactedMap[primaryAcc.Id.ToString()] = new ServerImpactedAccount { Id = primaryAcc.Id.ToString(), Name = primaryAcc.Name, IsHotCustomer = isHot };
            }
            foreach (var lid in linkedIds)
            {
                if (accountMap.TryGetValue(lid, out var linkedAcc) && linkedAcc.ArchivedAt == null && linkedAcc.RetiredAt == null)
                {
                    var isHot = profileByAccount.TryGetValue(lid, out var prof) && prof.IsHotCustomer;
                    impactedMap[linkedAcc.Id.ToString()] = new ServerImpactedAccount { Id = linkedAcc.Id.ToString(), Name = linkedAcc.Name, IsHotCustomer = isHot };
                }
            }
            if (hostingType == "SPE" && speEnv is not null && speCustomers.TryGetValue(speEnv, out var envList))
            {
                foreach (var imp in envList)
                {
                    impactedMap[imp.Id] = imp;
                }
            }

            var folders = DeserializeList<ServerFolderStatus>(s.FoldersJson);
            var dto = new MasterServer
            {
                Id = s.Id.ToString(),
                ServerName = s.ServerName,
                AccountId = s.AccountId?.ToString() ?? string.Empty,
                AccountName = s.AccountId is Guid aid && accountMap.TryGetValue(aid, out var an) ? an.Name : string.Empty,
                Owner = s.ServerOwner,
                Purpose = s.ServerPurpose,
                HostingType = hostingType,
                SpeEnvironment = speEnv,
                LinkedAccountIds = linkedIds.Select(x => x.ToString()).ToList(),
                ImpactedAccounts = impactedMap.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList(),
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
                MonitorVersion = monitors.GetValueOrDefault(s.Id)?.AgentVersion,
                CheckInSeconds = monitors.GetValueOrDefault(s.Id)?.IntervalSeconds,
                MonitorRag = s.LastTelemetryAt is DateTimeOffset at
                    ? ServerMonitorRules.ApplyStaleness(s.MonitorRag, at, now)
                    : null,
                Folders = folders.Count > 0 || s.LastTelemetryAt.HasValue ? folders : null,
                Database = DeserializeObject<ServerDatabaseStatus>(s.DatabaseJson),
                CreatedAt = s.CreatedAt.ToString("O"),
                CreatedByName = s.CreatedByUserId is Guid cb ? creators.GetValueOrDefault(cb) : null,
                LastRejectedAt = s.LastRejectedAt?.ToString("O"),
                LastRejectedReason = s.LastRejectedReason
            };
            dto.ActiveIssues = ServerMonitorRules.DescribeIssues(dto, now);
            return dto;
        }).ToList();
    }

    public async Task<ServerMutationResult> CreateServerAsync(MasterServer server, string actorEmail, CancellationToken ct = default)
    {
        var name = server.ServerName.Trim();
        if (await db.MasterServers.AnyAsync(s => s.ServerName == name, ct))
        {
            return new ServerMutationResult(ServerMutationStatus.NameTaken);
        }

        var hostingType = ServerValidation.NormalizeHostingType(server.HostingType);
        Guid? accountId = null;
        if (!string.IsNullOrWhiteSpace(server.AccountId))
        {
            if (!Guid.TryParse(server.AccountId, out var aid)
                || !await db.Accounts.AnyAsync(a => a.Id == aid && a.ArchivedAt == null, ct))
            {
                return new ServerMutationResult(ServerMutationStatus.AccountNotFound);
            }
            accountId = aid;
        }

        var linkedGuids = new HashSet<Guid>();
        foreach (var raw in server.LinkedAccountIds ?? [])
        {
            if (!Guid.TryParse(raw, out var lid)
                || !await db.Accounts.AnyAsync(a => a.Id == lid && a.ArchivedAt == null, ct))
            {
                return new ServerMutationResult(ServerMutationStatus.AccountNotFound);
            }
            linkedGuids.Add(lid);
        }
        if (hostingType == "Dedicated" && accountId.HasValue)
        {
            linkedGuids.Add(accountId.Value);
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
        foreach (var lid in linkedGuids)
        {
            db.ServerAccounts.Add(new SamServerAccount { ServerId = entity.Id, AccountId = lid, CreatedAt = now });
        }
        AddAuditLog(actor?.Id, actorEmail, "ServerCreated", "samsync", "master_servers", entity.Id,
            new { entity.ServerName, entity.AccountId, entity.HostingType, entity.SpeEnvironment }, now);
        await db.SaveChangesAsync(ct);

        return new ServerMutationResult(ServerMutationStatus.Success, (await GetServerAsync(entity.Id.ToString(), ct))!);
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

        // Blank means "not sent": a server's customer can be changed here, never removed
        var previousAccountId = entity.AccountId;
        if (!string.IsNullOrWhiteSpace(updated.AccountId) && updated.AccountId != previousAccountId?.ToString())
        {
            if (!Guid.TryParse(updated.AccountId, out var aid)
                || !await db.Accounts.AnyAsync(a => a.Id == aid && a.ArchivedAt == null, ct))
            {
                return new ServerMutationResult(ServerMutationStatus.AccountNotFound);
            }
            entity.AccountId = aid;
        }
        var customerChanged = entity.AccountId != previousAccountId;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        ApplyServerFields(entity, updated, actor?.Id, now);

        if (updated.LinkedAccountIds is not null || customerChanged)
        {
            var existingLinks = await db.ServerAccounts.Where(sa => sa.ServerId == serverId).ToListAsync(ct);
            var existingSet = existingLinks.Select(l => l.AccountId).ToHashSet();
            var desired = updated.LinkedAccountIds is null ? [.. existingSet] : new HashSet<Guid>();
            foreach (var raw in updated.LinkedAccountIds ?? [])
            {
                if (!Guid.TryParse(raw, out var lid)) return new ServerMutationResult(ServerMutationStatus.AccountNotFound);
                desired.Add(lid);
            }
            // The customer being replaced was wrong, so its link goes too
            if (customerChanged && previousAccountId is Guid old) desired.Remove(old);
            if (entity.HostingType == "Dedicated" && entity.AccountId is Guid primary) desired.Add(primary);

            // Only new links are checked: a customer archived since it was linked mustn't block every later save
            foreach (var add in desired.Where(gid => !existingSet.Contains(gid)).ToList())
            {
                if (!await db.Accounts.AnyAsync(a => a.Id == add && a.ArchivedAt == null, ct))
                {
                    return new ServerMutationResult(ServerMutationStatus.AccountNotFound);
                }
                db.ServerAccounts.Add(new SamServerAccount { ServerId = serverId, AccountId = add, CreatedAt = now });
            }
            db.ServerAccounts.RemoveRange(existingLinks.Where(l => !desired.Contains(l.AccountId)));
        }

        AddAuditLog(actor?.Id, actorEmail, "ServerUpdated", "samsync", "master_servers", entity.Id,
            new { entity.ServerName, entity.AppVersion, entity.HwSpecRag, entity.AppVersionRag, entity.HostingType, entity.SpeEnvironment, entity.AccountId, PreviousAccountId = previousAccountId }, now);
        await db.SaveChangesAsync(ct);

        return new ServerMutationResult(ServerMutationStatus.Success, (await GetServerAsync(serverId.ToString(), ct))!);
    }

    public async Task<bool> DeleteServerAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var serverId)) return false;
        var entity = await db.MasterServers.FirstOrDefaultAsync(s => s.Id == serverId && s.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        // server_accounts and server_performance_logs cascade in the database, in the same transaction
        db.MasterServers.Remove(entity);
        AddAuditLog(actor?.Id, actorEmail, "ServerDeleted", "samsync", "master_servers", entity.Id,
            new { entity.ServerName, entity.AccountId }, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task ReplaceMonitorClientAsync(SharedApiClient client, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var old = await db.ApiClients.Where(c => c.ServerId == client.ServerId).ToListAsync(ct);
        db.ApiClients.RemoveRange(old);
        db.ApiClients.Add(client);
        AddAuditLog(actor?.Id, actorEmail, "ServerMonitorSetupCreated", "shared", "api_clients", client.Id,
            new { client.Name, client.ClientId, client.ServerId, Replaced = old.Select(c => c.ClientId) }, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    public async Task RecordHeartbeatRejectionAsync(ServerHeartbeatRequest heartbeat, string reason, CancellationToken ct = default)
    {
        SamMasterServer? entity = null;
        if (Guid.TryParse(heartbeat.ServerId, out var serverId))
        {
            entity = await db.MasterServers.FirstOrDefaultAsync(s => s.Id == serverId && s.ArchivedAt == null, ct);
        }
        var name = heartbeat.ServerName?.Trim().ToLowerInvariant();
        if (entity is null && !string.IsNullOrEmpty(name))
        {
            entity = await db.MasterServers.FirstOrDefaultAsync(s => s.ArchivedAt == null && s.ServerName.ToLower() == name, ct);
        }
        if (entity is null) return;

        entity.LastRejectedAt = DateTimeOffset.UtcNow;
        entity.LastRejectedReason = reason;
        await db.SaveChangesAsync(ct);
    }

    public async Task<ServerMutationResult> RecordServerHeartbeatAsync(ServerHeartbeatRequest heartbeat, CancellationToken ct = default)
    {
        SamMasterServer? entity = null;
        if (!string.IsNullOrWhiteSpace(heartbeat.ServerId))
        {
            if (!Guid.TryParse(heartbeat.ServerId, out var serverId)) return new ServerMutationResult(ServerMutationStatus.NotFound);
            entity = await db.MasterServers.FirstOrDefaultAsync(s => s.Id == serverId && s.ArchivedAt == null, ct);
            if (entity is null)
            {
                await RecordHeartbeatRejectionAsync(heartbeat, ServerMonitorRules.UnknownServerId, ct);
                return new ServerMutationResult(ServerMutationStatus.NotFound);
            }
        }
        else
        {
            var name = heartbeat.ServerName.Trim();
            Guid? accountId = Guid.TryParse(heartbeat.AccountId, out var aid) ? aid : null;
            var lowered = name.ToLowerInvariant();
            entity = await db.MasterServers.FirstOrDefaultAsync(s => s.ArchivedAt == null && s.ServerName.ToLower() == lowered, ct);
            // Servers never change customer: a monitor naming another customer's server is refused, not merged in. SPE servers count every linked customer
            if (entity is not null && accountId is Guid named && entity.AccountId != named
                && !await db.ServerAccounts.AnyAsync(sa => sa.ServerId == entity.Id && sa.AccountId == named, ct))
            {
                entity.LastRejectedAt = DateTimeOffset.UtcNow;
                entity.LastRejectedReason = ServerMonitorRules.WrongCustomer;
                await db.SaveChangesAsync(ct);
                return new ServerMutationResult(ServerMutationStatus.WrongCustomer);
            }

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
                    HostingType = "Dedicated",
                    CreatedAt = createdAt,
                    UpdatedAt = createdAt
                };
                db.MasterServers.Add(entity);
                db.ServerAccounts.Add(new SamServerAccount { ServerId = entity.Id, AccountId = validAccountId, CreatedAt = createdAt });
            }
        }

        var now = DateTimeOffset.UtcNow;
        var telemetryAt = heartbeat.CheckedAt is { } checkedAt && checkedAt <= now ? checkedAt : now;
        var ramTotalGb = heartbeat.RamTotalGb is > 0 ? heartbeat.RamTotalGb.Value : entity.RamGb;
        var eval = ServerMonitorRules.Evaluate(heartbeat, ramTotalGb);
        var previousAlertRag = entity.LastAlertedRag ?? "Green";

        if (!string.IsNullOrWhiteSpace(heartbeat.Purpose)) entity.ServerPurpose = heartbeat.Purpose.Trim();
        if (!string.IsNullOrWhiteSpace(heartbeat.OperatingSystem)) entity.OperatingSystem = heartbeat.OperatingSystem.Trim();
        if (heartbeat.RamTotalGb is > 0) entity.RamGb = heartbeat.RamTotalGb.Value;

        entity.LatestCpuUsagePct = heartbeat.CpuUsagePercent;
        entity.LatestRamUsageGb = Math.Round((decimal)heartbeat.RamUsageGb, 2);
        entity.DrivesJson = System.Text.Json.JsonSerializer.Serialize(heartbeat.Drives ?? [], JsonOptions);
        entity.ServicesJson = System.Text.Json.JsonSerializer.Serialize(heartbeat.Services ?? [], JsonOptions);
        entity.FoldersJson = System.Text.Json.JsonSerializer.Serialize(eval.Folders, JsonOptions);
        entity.DatabaseJson = eval.Database is null ? null : System.Text.Json.JsonSerializer.Serialize(eval.Database, JsonOptions);
        entity.MonitorRag = eval.MonitorRag;
        entity.LastTelemetryAt = telemetryAt;
        entity.UpdatedAt = now;

        var shouldAlert = ServerMonitorRules.IsWorseRag(previousAlertRag, eval.MonitorRag);
        if (shouldAlert)
        {
            entity.LastAlertedRag = eval.MonitorRag;
        }
        else if (eval.MonitorRag == "Green" && !string.Equals(entity.LastAlertedRag, "Green", StringComparison.OrdinalIgnoreCase))
        {
            entity.LastAlertedRag = "Green";
        }

        db.ServerPerformanceLogs.Add(new SamServerPerformanceLog
        {
            Id = Guid.NewGuid(),
            ServerId = entity.Id,
            CheckedInAt = telemetryAt,
            CpuUsagePct = heartbeat.CpuUsagePercent,
            RamUsageGb = Math.Round((decimal)heartbeat.RamUsageGb, 2)
        });

        await db.SaveChangesAsync(ct);
        if (db.Database.IsRelational())   // the tests' in-memory database can't delete this way
        {
            var oldest = now.AddDays(-HistoryDaysKept);
            await db.ServerPerformanceLogs.Where(l => l.ServerId == entity.Id && l.CheckedInAt < oldest).ExecuteDeleteAsync(ct);
        }
        var resultDto = (await GetServerAsync(entity.Id.ToString(), ct))!;

        if (shouldAlert)
        {
            await RaiseServerAlertNotificationsAsync(resultDto, eval.MonitorRag, now, ct);
        }

        return new ServerMutationResult(ServerMutationStatus.Success, resultDto);
    }

    private async Task RaiseServerAlertNotificationsAsync(MasterServer server, string rag, DateTimeOffset now, CancellationToken ct)
    {
        var impactedGuids = server.ImpactedAccounts
            .Select(a => Guid.TryParse(a.Id, out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .Distinct()
            .ToList();

        var recipientIds = new HashSet<Guid>();
        if (impactedGuids.Count > 0)
        {
            var ownerIds = await db.AccountProfiles.AsNoTracking()
                .Where(p => impactedGuids.Contains(p.AccountId))
                .Select(p => new { p.SamSupportUserId, p.L3EscalationUserId })
                .ToListAsync(ct);
            foreach (var o in ownerIds)
            {
                if (o.SamSupportUserId is Guid sId) recipientIds.Add(sId);
                if (o.L3EscalationUserId is Guid lId) recipientIds.Add(lId);
            }
        }

        var activeRecipients = recipientIds.Count > 0
            ? await db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.ArchivedAt == null && recipientIds.Contains(u.Id))
                .Select(u => u.Id)
                .ToListAsync(ct)
            : [];

        if (activeRecipients.Count == 0)
        {
            activeRecipients = await db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.ArchivedAt == null && (u.AppRole == Roles.Support || u.AppRole == Roles.Admin))
                .Select(u => u.Id)
                .Take(25)
                .ToListAsync(ct);
        }

        if (activeRecipients.Count == 0) return;

        var scopeLabel = server.HostingType == "SPE" && !string.IsNullOrWhiteSpace(server.SpeEnvironment)
            ? $"Shared SPE {server.SpeEnvironment}"
            : "Dedicated";
        var impactedText = server.ImpactedAccounts.Count == 1
            ? $"Impacts {server.ImpactedAccounts[0].Name}."
            : server.ImpactedAccounts.Count > 1
                ? $"Impacts {server.ImpactedAccounts.Count} customers."
                : "No linked customers.";
        var issueSummary = server.ActiveIssues.Count > 0
            ? $" Issues: {string.Join("; ", server.ActiveIssues.Take(3))}."
            : string.Empty;
        var title = $"[{rag}] {server.ServerName} ({scopeLabel}) health alert";
        var message = $"{server.ServerName} moved to {rag}. {impactedText}{issueSummary}";
        var logsJson = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            new { channel = "in_app", status = "Delivered", at = now }
        }, JsonOptions);

        foreach (var recipientId in activeRecipients.Take(25))
        {
            db.Notifications.Add(new PlatformNotification
            {
                Id = Guid.NewGuid(),
                RecipientUserId = recipientId,
                SourceApp = "samsync",
                EventType = "samsync.server.health_alert",
                DedupeKey = $"srv-{server.Id}-{rag}-{now:yyyyMMddHHmm}-{recipientId:N}",
                Title = title,
                Message = message,
                DeepLinkUrl = $"/estate-health?server={server.Id}",
                IsRead = false,
                DeliveryLogsJson = logsJson,
                CreatedAt = now
            });
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<EstateHealthResponse> GetEstateHealthAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var servers = await GetServersAsync(ct);
        var accounts = (await GetAccountsAsync(ct)).Where(a => !a.IsRetired).ToList();
        var speSummaries = ServerMonitorRules.BuildSpeSummaries(servers, accounts);

        var tenants = new List<EstateSnowAtlasTenant>();
        var slmTenants = new List<EstateSnowSlmTenant>();
        var checksAvailable = true;
        List<SharedPlatformConnection> connections = [];
        Dictionary<Guid, OrbitPlatformCheck> latestAtlasChecks = [];
        Dictionary<Guid, OrbitPlatformCheck> latestSlmChecks = [];
        try
        {
            connections = await db.PlatformConnections.AsNoTracking()
                .Where(c => c.ArchivedAt == null && (c.PlatformType == "SnowAtlas" || c.PlatformType == "SnowSLM"))
                .ToListAsync(ct);
            var checks = await OrbitDbContext.On(db).PlatformChecks.AsNoTracking()
                .Where(c => c.SourcePlatform == "SnowAtlas" || c.SourcePlatform == "SnowSLM")
                .OrderByDescending(c => c.CheckedAt)
                .ToListAsync(ct);
            foreach (var chk in checks)
            {
                if (chk.SourcePlatform == "SnowSLM")
                    latestSlmChecks.TryAdd(chk.AccountId, chk);
                else
                    latestAtlasChecks.TryAdd(chk.AccountId, chk);
            }
        }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e) || e is InvalidOperationException)
        {
            checksAvailable = false;
        }

        IReadOnlyList<OrbitIndicatorRow> orbitRows = [];
        try
        {
            orbitRows = await GetOrbitIndicatorRowsAsync(ct);
        }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e) || e is InvalidOperationException)
        {
            orbitRows = [];
        }
        var orbitById = OrbitIndicatorReader.ById(orbitRows);

        var atlasConnectionsByAccount = connections
            .Where(c => c.PlatformType == "SnowAtlas" && c.AccountId.HasValue)
            .GroupBy(c => c.AccountId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var slmConnections = connections.Where(c => c.PlatformType == "SnowSLM").ToList();
        var slmConnectionsById = slmConnections.ToDictionary(c => c.Id);
        var slmConnectionsByAccount = slmConnections
            .Where(c => c.AccountId.HasValue)
            .GroupBy(c => c.AccountId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var account in accounts)
        {
            if (!Guid.TryParse(account.Id, out var aid)) continue;
            var orbit = OrbitIndicatorReader.Map(orbitById(account.Id)).TechnicalHealth;

            var hasAtlasConn = atlasConnectionsByAccount.TryGetValue(aid, out var accAtlasConns);
            var hasAtlasCheck = latestAtlasChecks.TryGetValue(aid, out var latestAtlasCheck);
            var isAtlasPlatform = account.AllPlatforms().Any(p => string.Equals(p.Platform, "Snow Atlas", StringComparison.OrdinalIgnoreCase));
            if (isAtlasPlatform || hasAtlasConn || hasAtlasCheck)
            {
                var summary = checksAvailable
                    ? SnowAtlasReader.Build(accAtlasConns ?? [], latestAtlasCheck)
                    : new SnowAtlasSummary { Status = SnowAtlasReader.Unavailable };
                tenants.Add(ServerMonitorRules.BuildSnowAtlasTenant(account, summary, orbit));
            }

            var hasOwnSlmConn = slmConnectionsByAccount.TryGetValue(aid, out var accSlmConns);
            var hasSlmCheck = latestSlmChecks.TryGetValue(aid, out var latestSlmCheck);
            var isSlmPlatform = account.AllPlatforms().Any(p => ServerMonitorRules.IsSlmPlatform(p.Platform));
            if (isSlmPlatform || hasOwnSlmConn || hasSlmCheck)
            {
                var candidateSlmConns = new List<SharedPlatformConnection>();
                if (accSlmConns is not null) candidateSlmConns.AddRange(accSlmConns);
                if (latestSlmCheck?.ConnectionId is Guid connId && slmConnectionsById.TryGetValue(connId, out var linkedConn)
                    && candidateSlmConns.All(c => c.Id != linkedConn.Id))
                {
                    candidateSlmConns.Add(linkedConn);
                }

                var slmSummary = checksAvailable
                    ? SnowSlmReader.Build(candidateSlmConns, latestSlmCheck)
                    : new SnowSlmSummary { Status = SnowSlmReader.Unavailable };
                var matchedConn = latestSlmCheck?.ConnectionId is Guid cid && slmConnectionsById.TryGetValue(cid, out var mc)
                    ? mc
                    : candidateSlmConns.OrderByDescending(c => !c.IsSpeShared).ThenByDescending(c => c.IsEnabled).FirstOrDefault();
                slmTenants.Add(ServerMonitorRules.BuildSnowSlmTenant(
                    account,
                    slmSummary,
                    orbit,
                    matchedConn?.IsSpeShared,
                    matchedConn?.TenantOrSiteKey));
            }
        }

        return new EstateHealthResponse
        {
            GeneratedAt = now.ToString("O"),
            Servers = servers.OrderByDescending(s => ServerMonitorRules.RagRank(s.MonitorRag)).ThenBy(s => s.ServerName, StringComparer.OrdinalIgnoreCase).ToList(),
            SpeEnvironments = speSummaries,
            SnowAtlasTenants = tenants.OrderByDescending(t => t.NeedsAttention).ThenBy(t => t.AccountName, StringComparer.OrdinalIgnoreCase).ToList(),
            SnowSlmTenants = slmTenants.OrderByDescending(t => t.NeedsAttention).ThenBy(t => t.AccountName, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    /// <summary>
    /// Copies the fields a person edits on the Servers tab. The account link and the
    /// telemetry (CPU/RAM usage, drives, services, automations) come from monitoring and are left alone.
    /// </summary>
    private static void ApplyServerFields(SamMasterServer entity, MasterServer src, Guid? actorId, DateTimeOffset now)
    {
        var hostingType = ServerValidation.NormalizeHostingType(src.HostingType);
        entity.ServerOwner = src.Owner;
        entity.ServerPurpose = src.Purpose;
        entity.HostingType = hostingType;
        entity.SpeEnvironment = ServerValidation.NormalizeSpeEnvironment(hostingType, src.SpeEnvironment);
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
