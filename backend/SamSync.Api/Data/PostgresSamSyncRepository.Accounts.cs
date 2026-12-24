using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Accounts, hot-customer history, Orbit indicators, SNOW atlas and account field lists.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .OrderBy(a => a.Name)
            .ToListAsync(ct);

        var accountIds = accounts.Select(a => a.Id).ToList();
        var profiles = await db.AccountProfiles.AsNoTracking()
            .Where(p => accountIds.Contains(p.AccountId))
            .ToDictionaryAsync(p => p.AccountId, ct);

        var lookupIds = profiles.Values
            .SelectMany(p => new[] { p.PlatformLookupId, p.PlatformLocationLookupId, p.SamSupportLookupId, p.IntelAnalystLookupId, p.L3EscalationLookupId, p.ItxmSpecialistLookupId })
            .OfType<Guid>().Distinct().ToList();
        var lookups = await refDb.LookupCatalog.AsNoTracking()
            .Where(l => lookupIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);

        var userIds = profiles.Values
            .SelectMany(p => new[] { p.SamSupportUserId, p.IntelAnalystUserId, p.L3EscalationUserId, p.ItxmSpecialistUserId, p.CjtContactUserId })
            .Concat(accounts.Select(a => a.RetiredByUserId))
            .OfType<Guid>().Distinct().ToList();
        var users = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var openSpells = (await db.HotCustomerPeriods.AsNoTracking()
                .Where(h => h.EndedAt == null)
                .Select(h => new { h.AccountId, h.StartedAt, h.Reason })
                .ToListAsync(ct))
            .GroupBy(h => h.AccountId)
            .ToDictionary(g => g.Key, g => g.First());

        return accounts.Select(a =>
        {
            profiles.TryGetValue(a.Id, out var p);
            return new Account
            {
                Id = a.Id.ToString(),
                Name = a.Name,
                CustomerType = p?.CustomerType ?? "Platform",
                Platform = p?.PlatformLookupId is Guid plId && lookups.TryGetValue(plId, out var pl) ? pl : string.Empty,
                PlatformLocation = p?.PlatformLocationLookupId is Guid locId && lookups.TryGetValue(locId, out var loc) ? loc : string.Empty,
                IsManagedService = p?.IsManagedService ?? false,
                ManagedServiceType = p?.ManagedServiceType,
                RenewalDate = p?.NextRenewalDate?.ToString("yyyy-MM-dd"),
                DeviceCount = p?.DeviceCount,
                DeviceCountSource = p?.DeviceCount is null ? null : p.DeviceCountSource,
                DeviceCountSetAt = p?.DeviceCount is null ? null : p.DeviceCountSetAt?.ToString("o"),
                ServiceNowId = a.ServicenowAccountId,
                IsHotCustomer = p?.IsHotCustomer ?? false,
                HotEscalationLevel = p?.HotLevelCode,
                HotSince = p?.IsHotCustomer == true && openSpells.TryGetValue(a.Id, out var hs) ? HotCustomerRules.Iso(hs.StartedAt) : null,
                HotReason = p?.IsHotCustomer == true && openSpells.TryGetValue(a.Id, out var hr) ? hr.Reason : null,
                SamSupportOwner = PersonName(p?.SamSupportLookupId, p?.SamSupportUserId, lookups, users),
                SamSupportOwnerUserId = p?.SamSupportUserId?.ToString() ?? string.Empty,
                IntelligenceAnalyst = PersonName(p?.IntelAnalystLookupId, p?.IntelAnalystUserId, lookups, users),
                IntelligenceAnalystUserId = p?.IntelAnalystUserId?.ToString() ?? string.Empty,
                L3Escalation = PersonName(p?.L3EscalationLookupId, p?.L3EscalationUserId, lookups, users),
                L3EscalationUserId = p?.L3EscalationUserId?.ToString() ?? string.Empty,
                ItxmSpecialist = PersonName(p?.ItxmSpecialistLookupId, p?.ItxmSpecialistUserId, lookups, users),
                ItxmSpecialistUserId = p?.ItxmSpecialistUserId?.ToString() ?? string.Empty,
                AccountManager = a.AccountManager ?? string.Empty,
                AccountManagerSetLocallyAt = a.AccountManagerSetLocallyAt?.ToString("o"),
                CjtContact = p?.CjtContactUserId is Guid cjt && users.TryGetValue(cjt, out var cjtName) ? cjtName : null,
                BillingSchedule = a.BillingSchedule ?? string.Empty,
                Vendors = p is not null ? string.Join(", ", DeserializeList<string>(p.IntelVendorsJson)) : string.Empty,
                IsRetired = a.RetiredAt is not null,
                RetiredAt = a.RetiredAt?.ToString("o"),
                RetiredBy = a.RetiredByUserId is Guid rb && users.TryGetValue(rb, out var rbName) ? rbName : null,
                RetiredReason = a.RetiredReason
            };
        }).ToList();
    }

    public async Task<Account> CreateAccountAsync(Account account, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(account.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var entity = new SharedAccount
        {
            Id = id,
            Name = account.Name,
            ServicenowAccountId = account.ServiceNowId,
            AccountManager = account.AccountManager,
            BillingSchedule = account.BillingSchedule,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        // No relationship between accounts and account_profiles is mapped, so EF can't order the inserts.
        // Save the account first or Postgres rejects the profile with account_profiles_account_id_fkey.
        db.Accounts.Add(entity);
        await db.SaveChangesAsync(ct);

        var profile = new SamAccountProfile
        {
            AccountId = id,
            CustomerType = string.IsNullOrWhiteSpace(account.CustomerType) ? "Platform" : account.CustomerType,
            PlatformLookupId = await ResolveLookupIdAsync(PlatformCategory, account.Platform, now, ct),
            PlatformLocationLookupId = await ResolveLookupIdAsync(PlatformLocationCategory, account.PlatformLocation, now, ct),
            SamSupportUserId = UserIdOf(account.SamSupportOwnerUserId),
            IntelAnalystUserId = UserIdOf(account.IntelligenceAnalystUserId),
            L3EscalationUserId = UserIdOf(account.L3EscalationUserId),
            ItxmSpecialistUserId = UserIdOf(account.ItxmSpecialistUserId),
            IsManagedService = account.IsManagedService,
            ManagedServiceType = account.ManagedServiceType,
            IsHotCustomer = account.IsHotCustomer,
            HotLevelCode = account.HotEscalationLevel,
            DeviceCount = account.DeviceCount,
            DeviceCountSetAt = account.DeviceCount is null ? null : now,
            NextRenewalDate = DateOnly.TryParse(account.RenewalDate, out var rd) ? rd : null,
            IntelVendorsJson = JsonSerializer.Serialize(
                account.Vendors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                JsonOptions),
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        db.AccountProfiles.Add(profile);
        await ApplyHotChangeAsync(id, account, actor?.Id, actorEmail, now, ct);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = "AccountCreated",
            EntitySchema = "shared",
            EntityTable = "accounts",
            EntityId = id,
            DiffJson = JsonSerializer.Serialize(new { account.Name }, JsonOptions),
            OccurredAt = now
        });

        // Issue #28: publishing saves, so the change and its outbox event are written together
        await bus.PublishAsync("samsync", "samsync.account.created", new
        {
            accountId = id,
            name = account.Name,
            recipientUserId = actor?.Id,
            title = "New Account Created",
            message = $"Account '{account.Name}' was added in Sync.",
            deepLinkUrl = $"/accounts/{id}"
        }, ct: ct);
        await db.SaveChangesAsync(ct);

        account.Id = id.ToString();
        (account.SamSupportOwnerUserId, account.SamSupportOwner) = await SavedPersonAsync(profile.SamSupportUserId, null, ct);
        (account.IntelligenceAnalystUserId, account.IntelligenceAnalyst) = await SavedPersonAsync(profile.IntelAnalystUserId, null, ct);
        (account.L3EscalationUserId, account.L3Escalation) = await SavedPersonAsync(profile.L3EscalationUserId, null, ct);
        (account.ItxmSpecialistUserId, account.ItxmSpecialist) = await SavedPersonAsync(profile.ItxmSpecialistUserId, null, ct);
        account.DeviceCountSource = null;
        account.DeviceCountSetAt = profile.DeviceCountSetAt?.ToString("o");
        return account;
    }

    public async Task<Account?> UpdateAccountAsync(string id, Account updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var accountId)) return null;
        var entity = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        entity.Name = updated.Name;
        entity.ServicenowAccountId = updated.ServiceNowId;
        // A hand edit wins over ServiceNow from now on (owner decision, 22 Dec; see ConnectorUpsertPipeline)
        if ((entity.AccountManager ?? string.Empty).Trim() != (updated.AccountManager ?? string.Empty).Trim())
            entity.AccountManagerSetLocallyAt = now;
        entity.AccountManager = updated.AccountManager;
        entity.BillingSchedule = updated.BillingSchedule;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        var profile = await db.AccountProfiles.FirstOrDefaultAsync(p => p.AccountId == accountId, ct);
        if (profile is null)
        {
            // Accounts the ServiceNow sync creates have no profile yet; without one every profile field (HOT included) was dropped
            profile = new SamAccountProfile { AccountId = accountId, CreatedAt = now, CreatedByUserId = actor?.Id };
            db.AccountProfiles.Add(profile);
        }
        profile.CustomerType = string.IsNullOrWhiteSpace(updated.CustomerType) ? profile.CustomerType : updated.CustomerType;
        profile.PlatformLookupId = await ResolveLookupIdAsync(PlatformCategory, updated.Platform, now, ct);
        profile.PlatformLocationLookupId = await ResolveLookupIdAsync(PlatformLocationCategory, updated.PlatformLocation, now, ct);
        if (SetsPerson(updated.SamSupportOwnerUserId, updated.SamSupportOwner, out var sam)) (profile.SamSupportUserId, profile.SamSupportLookupId) = (sam, null);
        if (SetsPerson(updated.IntelligenceAnalystUserId, updated.IntelligenceAnalyst, out var intel)) (profile.IntelAnalystUserId, profile.IntelAnalystLookupId) = (intel, null);
        if (SetsPerson(updated.L3EscalationUserId, updated.L3Escalation, out var l3)) (profile.L3EscalationUserId, profile.L3EscalationLookupId) = (l3, null);
        if (SetsPerson(updated.ItxmSpecialistUserId, updated.ItxmSpecialist, out var itxm)) (profile.ItxmSpecialistUserId, profile.ItxmSpecialistLookupId) = (itxm, null);
        profile.IntelVendorsJson = JsonSerializer.Serialize(
            (updated.Vendors ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            JsonOptions);
        profile.IsManagedService = updated.IsManagedService;
        profile.ManagedServiceType = updated.ManagedServiceType;
        profile.IsHotCustomer = updated.IsHotCustomer;
        profile.HotLevelCode = updated.HotEscalationLevel;
        await ApplyHotChangeAsync(accountId, updated, actor?.Id, actorEmail, now, ct);
        // A count typed by hand is kept from then on: Snow Atlas only refreshes counts it filled itself (issue #435)
        if (profile.DeviceCount != updated.DeviceCount)
        {
            profile.DeviceCountSource = null;
            profile.DeviceCountSetAt = updated.DeviceCount is null ? null : now;
        }
        profile.DeviceCount = updated.DeviceCount;
        profile.NextRenewalDate = DateOnly.TryParse(updated.RenewalDate, out var rd) ? rd : profile.NextRenewalDate;
        profile.UpdatedAt = now;
        profile.UpdatedByUserId = actor?.Id;

        await db.SaveChangesAsync(ct);
        updated.Id = id;
        (updated.SamSupportOwnerUserId, updated.SamSupportOwner) = await SavedPersonAsync(profile.SamSupportUserId, updated.SamSupportOwner, ct);
        (updated.IntelligenceAnalystUserId, updated.IntelligenceAnalyst) = await SavedPersonAsync(profile.IntelAnalystUserId, updated.IntelligenceAnalyst, ct);
        (updated.L3EscalationUserId, updated.L3Escalation) = await SavedPersonAsync(profile.L3EscalationUserId, updated.L3Escalation, ct);
        (updated.ItxmSpecialistUserId, updated.ItxmSpecialist) = await SavedPersonAsync(profile.ItxmSpecialistUserId, updated.ItxmSpecialist, ct);
        updated.AccountManagerSetLocallyAt = entity.AccountManagerSetLocallyAt?.ToString("o");
        updated.DeviceCountSource = profile.DeviceCount is null ? null : profile.DeviceCountSource;
        updated.DeviceCountSetAt = profile.DeviceCount is null ? null : profile.DeviceCountSetAt?.ToString("o");
        updated.CjtContact = profile.CjtContactUserId is Guid cjt
            ? await db.Users.AsNoTracking().Where(u => u.Id == cjt).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        // Retirement isn't changed by a save, so send back what's stored rather than what the client sent.
        updated.IsRetired = entity.RetiredAt is not null;
        updated.RetiredAt = entity.RetiredAt?.ToString("o");
        updated.RetiredReason = entity.RetiredReason;
        updated.RetiredBy = entity.RetiredByUserId is Guid rb
            ? await db.Users.AsNoTracking().Where(u => u.Id == rb).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        return updated;
    }

    /// <summary>
    /// Keeps the HOT history in step with the HOT flag: making a customer HOT opens a spell, removing HOT closes it, and a
    /// changed "HOT since" or reason updates the open spell. Sets the account's HotSince and HotReason to the open spell's.
    /// </summary>
    private async Task ApplyHotChangeAsync(Guid accountId, Account account, Guid? actorId, string actorEmail, DateTimeOffset now, CancellationToken ct)
    {
        var open = await db.HotCustomerPeriods.FirstOrDefaultAsync(h => h.AccountId == accountId && h.EndedAt == null, ct);
        var since = HotCustomerRules.ParseSince(account.HotSince);
        var reason = string.IsNullOrWhiteSpace(account.HotReason) ? null : account.HotReason.Trim();
        var resolution = string.IsNullOrWhiteSpace(account.HotResolution) ? null : account.HotResolution.Trim();
        account.HotResolution = null;
        if (account.IsHotCustomer)
        {
            if (open is null)
            {
                open = new SamHotCustomerPeriod
                {
                    Id = Guid.NewGuid(), AccountId = accountId, StartedAt = since ?? now, LevelAtStart = account.HotEscalationLevel,
                    Reason = reason, StartedByUserId = actorId, CreatedAt = now
                };
                db.HotCustomerPeriods.Add(open);
                AddAuditLog(actorId, actorEmail, "HotCustomerActivated", "samsync", "hot_customer_periods", open.Id,
                    new { accountId, level = account.HotEscalationLevel, startedAt = open.StartedAt, reason }, now);
            }
            else
            {
                if (HotCustomerRules.SinceChanged(open.StartedAt, since))
                {
                    AddAuditLog(actorId, actorEmail, "HotSinceChanged", "samsync", "hot_customer_periods", open.Id,
                        new { accountId, from = open.StartedAt, to = since }, now);
                    open.StartedAt = since;
                }
                if (reason is not null && reason != open.Reason)
                {
                    AddAuditLog(actorId, actorEmail, "HotReasonChanged", "samsync", "hot_customer_periods", open.Id,
                        new { accountId, from = open.Reason, to = reason }, now);
                    open.Reason = reason;
                }
            }
            account.HotSince = HotCustomerRules.Iso(open.StartedAt);
            account.HotReason = open.Reason;
            return;
        }

        if (open is not null)
        {
            open.EndedAt = now;
            open.EndedByUserId = actorId;
            open.Resolution = resolution;
            AddAuditLog(actorId, actorEmail, "HotCustomerRemoved", "samsync", "hot_customer_periods", open.Id,
                new { accountId, startedAt = open.StartedAt, endedAt = now, durationDays = HotCustomerRules.DurationDays(open.StartedAt, now, now), resolution }, now);
        }
        account.HotSince = null;
        account.HotReason = null;
    }

    public async Task<IReadOnlyList<HotCustomerPeriod>> GetHotHistoryAsync(CancellationToken ct = default)
    {
        var periods = await db.HotCustomerPeriods.AsNoTracking().ToListAsync(ct);
        var accountIds = periods.Select(h => h.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var userIds = periods.SelectMany(h => new[] { h.StartedByUserId, h.EndedByUserId }).OfType<Guid>().Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var now = DateTimeOffset.UtcNow;
        return periods
            .OrderByDescending(h => h.StartedAt ?? h.CreatedAt)
            .Select(h => new HotCustomerPeriod
            {
                Id = h.Id.ToString(),
                AccountId = h.AccountId.ToString(),
                AccountName = accounts.GetValueOrDefault(h.AccountId, string.Empty),
                StartedAt = HotCustomerRules.Iso(h.StartedAt),
                EndedAt = HotCustomerRules.Iso(h.EndedAt),
                LevelAtStart = h.LevelAtStart,
                Reason = h.Reason,
                Resolution = h.Resolution,
                StartedBy = h.StartedByUserId is Guid sb ? users.GetValueOrDefault(sb, string.Empty) : string.Empty,
                EndedBy = h.EndedByUserId is Guid eb ? users.GetValueOrDefault(eb, string.Empty) : string.Empty,
                DurationDays = HotCustomerRules.DurationDays(h.StartedAt, h.EndedAt, now)
            })
            .ToList();
    }

    private static string PersonName(Guid? lookupId, Guid? userId, Dictionary<Guid, string> lookups, Dictionary<Guid, string> users)
    {
        if (userId is Guid u && users.TryGetValue(u, out var userName)) return userName;
        if (lookupId is Guid l && lookups.TryGetValue(l, out var listName)) return listName;
        return string.Empty;
    }

    /// <summary>
    /// Issue #486: whether a save sets a people field, and to whom (null clears it). A user id sets it (and drops any old list
    /// name); nothing clears it. A name with no id is one from before db/098 that matched no user, sent back unchanged.
    /// </summary>
    /// <summary>A people field as sent back after a save: the user, else the old name that was left alone.</summary>
    private async Task<(string UserId, string Name)> SavedPersonAsync(Guid? userId, string? oldName, CancellationToken ct)
        => userId is null ? (string.Empty, oldName ?? string.Empty) : (userId.Value.ToString(), await UserNameAsync(userId, ct));

    private static bool SetsPerson(string? userId, string? name, out Guid? id)
    {
        id = UserIdOf(userId);
        return id is not null || string.IsNullOrWhiteSpace(name);
    }

    public async Task<OrbitIndicators?> GetOrbitIndicatorsAsync(string accountId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(accountId, out var id)) return null;
        if (!await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == id && a.ArchivedAt == null, ct)) return null;
        return await OrbitIndicatorReader.ReadAsync(db.Database.GetDbConnection(), id, ct);
    }

    public Task<IReadOnlyList<OrbitIndicatorRow>> GetOrbitIndicatorRowsAsync(CancellationToken ct = default)
        => OrbitIndicatorReader.ReadAllAsync(db.Database.GetDbConnection(), ct);

    public Task<string?> GetAppSettingAsync(string key, CancellationToken ct = default)
        => db.AppSettings.AsNoTracking().Where(x => x.Key == key).Select(x => x.Value).FirstOrDefaultAsync(ct);

    public async Task<SnowAtlasSummary?> GetSnowAtlasAsync(string accountId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(accountId, out var id)) return null;
        if (!await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == id && a.ArchivedAt == null, ct)) return null;
        try
        {
            var connections = await db.PlatformConnections.AsNoTracking()
                .Where(c => c.AccountId == id && c.PlatformType == "SnowAtlas")
                .ToListAsync(ct);
            await using var orbit = OrbitDbContext.On(db);
            var latest = await orbit.PlatformChecks.AsNoTracking()
                .Where(c => c.AccountId == id && c.SourcePlatform == "SnowAtlas")
                .OrderByDescending(c => c.CheckedAt)
                .FirstOrDefaultAsync(ct);
            return SnowAtlasReader.Build(connections, latest);
        }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e))
        {
            return new SnowAtlasSummary { Status = SnowAtlasReader.Unavailable };
        }
    }

    public async Task<IReadOnlyList<AccountFieldListItem>> GetFieldListAsync(string category, CancellationToken ct = default)
        => await refDb.LookupCatalog.AsNoTracking()
            .Where(l => l.Category == category && l.IsActive)
            .OrderBy(l => l.DisplayName)
            .Select(l => new AccountFieldListItem { Id = l.Id.ToString(), Name = l.DisplayName })
            .ToListAsync(ct);

    public async Task<AccountFieldListItem> AddFieldListItemAsync(string category, string name, string actorEmail, CancellationToken ct = default)
    {
        var trimmed = name.Trim();
        var lower = trimmed.ToLowerInvariant();
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var lists = refDb;

        var existing = await lists.LookupCatalog
            .Where(l => l.Category == category && l.DisplayName.ToLower() == lower)
            .OrderByDescending(l => l.IsActive)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (!existing.IsActive)
            {
                existing.IsActive = true;
                existing.UpdatedAt = now;
                AddAuditLog(actor?.Id, actorEmail, "AccountFieldListItemRestored", "samsync", "lookup_catalog", existing.Id, new { category, existing.DisplayName }, now, lists);
                await lists.SaveChangesAsync(ct);
            }
            return new AccountFieldListItem { Id = existing.Id.ToString(), Name = existing.DisplayName };
        }

        var item = new SamLookupItem
        {
            Id = Guid.NewGuid(),
            Category = category,
            Code = $"p_{Guid.NewGuid():N}",
            DisplayName = trimmed,
            SortOrder = 100,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        lists.LookupCatalog.Add(item);
        AddAuditLog(actor?.Id, actorEmail, "AccountFieldListItemAdded", "samsync", "lookup_catalog", item.Id, new { category, item.DisplayName }, now, lists);
        await lists.SaveChangesAsync(ct);
        await db.MirrorReferenceIfDemoAsync(lists, ct);   // a demo profile can name it straight away
        return new AccountFieldListItem { Id = item.Id.ToString(), Name = item.DisplayName };
    }

    public async Task<bool> RemoveFieldListItemAsync(string category, string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var itemId)) return false;
        var lists = refDb;
        var item = await lists.LookupCatalog.FirstOrDefaultAsync(l => l.Id == itemId && l.Category == category && l.IsActive, ct);
        if (item is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        item.IsActive = false;
        item.UpdatedAt = now;
        AddAuditLog(actor?.Id, actorEmail, "AccountFieldListItemRemoved", "samsync", "lookup_catalog", item.Id, new { category, item.DisplayName }, now, lists);
        await lists.SaveChangesAsync(ct);
        return true;
    }

    private const string PlatformCategory = "Platform";
    private const string PlatformLocationCategory = "PlatformLocation";

    /// <summary>
    /// Platform and platform location are stored as rows of samsync.lookup_catalog. Finds the row whose
    /// display name matches, or adds one (the controller has already checked the value is allowed).
    /// An empty value clears the field.
    /// </summary>
    private async Task<Guid?> ResolveLookupIdAsync(string category, string? displayName, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return null;
        var name = displayName.Trim();
        var lookups = refDb;

        var existing = lookups.LookupCatalog.Local.FirstOrDefault(l => l.Category == category && l.DisplayName == name)
            ?? await lookups.LookupCatalog.FirstOrDefaultAsync(l => l.Category == category && l.DisplayName == name, ct);
        if (existing is not null) return existing.Id;

        var baseCode = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
        var code = baseCode;
        for (var n = 2; await lookups.LookupCatalog.AnyAsync(l => l.Category == category && l.Code == code, ct)
            || lookups.LookupCatalog.Local.Any(l => l.Category == category && l.Code == code); n++)
        {
            code = $"{baseCode}_{n}";
        }

        var item = new SamLookupItem
        {
            Id = Guid.NewGuid(),
            Category = category,
            Code = code,
            DisplayName = name,
            SortOrder = 100,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        lookups.LookupCatalog.Add(item);
        // Saved now for the same reason as the account above: the profile's foreign key needs the row to exist first.
        await lookups.SaveChangesAsync(ct);
        await db.MirrorReferenceIfDemoAsync(lookups, ct);
        return item.Id;
    }

    public async Task<bool> DeleteAccountAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var accountId)) return false;
        var entity = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        // The contacts, products and renewals belong to the account alone, so they go with it. Projects,
        // documents and cases are records of work done and are left as they are.
        foreach (var c in await db.Contacts.Where(c => c.AccountId == accountId && c.ArchivedAt == null).ToListAsync(ct)) c.ArchivedAt = now;
        foreach (var p in await db.AccountProducts.Where(p => p.AccountId == accountId && p.ArchivedAt == null).ToListAsync(ct)) p.ArchivedAt = now;
        foreach (var r in await db.AccountRenewals.Where(r => r.AccountId == accountId && r.ArchivedAt == null).ToListAsync(ct)) r.ArchivedAt = now;

        AddAuditLog(actor?.Id, actorEmail, "AccountDeleted", "shared", "accounts", entity.Id, new { entity.Name }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<Account?> SetAccountRetiredAsync(string id, bool retired, string? reason, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var accountId)) return null;
        var entity = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var wasRetired = entity.RetiredAt is not null;

        if (retired && !wasRetired)
        {
            entity.RetiredAt = now;
            entity.RetiredByUserId = actor?.Id;
            entity.RetiredReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
            // ORBIT reads is_active, so a retired customer shows as inactive there too.
            entity.IsActive = false;
        }
        else if (!retired && wasRetired)
        {
            entity.RetiredAt = null;
            entity.RetiredByUserId = null;
            entity.RetiredReason = null;
            entity.IsActive = true;
        }

        if (retired != wasRetired)
        {
            entity.UpdatedAt = now;
            entity.UpdatedByUserId = actor?.Id;
            AddAuditLog(actor?.Id, actorEmail, retired ? "AccountRetired" : "AccountReinstated", "shared", "accounts", entity.Id,
                new { entity.Name, Reason = retired ? entity.RetiredReason : null }, now);
            await db.SaveChangesAsync(ct);
        }

        db.ChangeTracker.Clear();
        return (await GetAccountsAsync(ct)).FirstOrDefault(a => a.Id == id);
    }
}
