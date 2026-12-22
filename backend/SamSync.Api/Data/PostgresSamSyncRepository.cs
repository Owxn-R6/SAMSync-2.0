using SamSyncOrbit.SharedData.Auth;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Api.Data;

public sealed class PostgresSamSyncRepository(
    PlatformDbContext db,
    IMessageBus bus,
    IOutboundSyncDispatcher? outboundDispatcher = null) : ISamSyncRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<(string DataMode, bool DbConnected)> GetHealthAsync(CancellationToken ct = default)
    {
        var connected = await db.Database.CanConnectAsync(ct);
        return ("PostgreSQL", connected);
    }

    public async Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .OrderBy(a => a.Name)
            .ToListAsync(ct);

        var profiles = await db.AccountProfiles.AsNoTracking()
            .ToDictionaryAsync(p => p.AccountId, ct);

        var lookups = await db.LookupCatalog.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);

        var users = await db.Users.AsNoTracking()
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
                DeviceCount = p?.DeviceCount ?? 0,
                ServiceNowId = a.ServicenowAccountId,
                IsHotCustomer = p?.IsHotCustomer ?? false,
                HotEscalationLevel = p?.HotLevelCode,
                HotSince = p?.IsHotCustomer == true && openSpells.TryGetValue(a.Id, out var hs) ? HotCustomerRules.Iso(hs.StartedAt) : null,
                HotReason = p?.IsHotCustomer == true && openSpells.TryGetValue(a.Id, out var hr) ? hr.Reason : null,
                SamSupportOwner = PersonName(p?.SamSupportLookupId, p?.SamSupportUserId, lookups, users),
                IntelligenceAnalyst = PersonName(p?.IntelAnalystLookupId, p?.IntelAnalystUserId, lookups, users),
                L3Escalation = PersonName(p?.L3EscalationLookupId, p?.L3EscalationUserId, lookups, users),
                ItxmSpecialist = PersonName(p?.ItxmSpecialistLookupId, p?.ItxmSpecialistUserId, lookups, users),
                AccountManager = a.AccountManager ?? string.Empty,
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
            SamSupportLookupId = await FindListItemIdAsync(AccountFieldOptions.IntelligenceAnalystCategory, account.SamSupportOwner, ct),
            IntelAnalystLookupId = await FindListItemIdAsync(AccountFieldOptions.IntelligenceAnalystCategory, account.IntelligenceAnalyst, ct),
            L3EscalationLookupId = await FindListItemIdAsync(AccountFieldOptions.IntelligenceAnalystCategory, account.L3Escalation, ct),
            ItxmSpecialistLookupId = await FindListItemIdAsync(AccountFieldOptions.ItxmSpecialistCategory, account.ItxmSpecialist, ct),
            IsManagedService = account.IsManagedService,
            ManagedServiceType = account.ManagedServiceType,
            IsHotCustomer = account.IsHotCustomer,
            HotLevelCode = account.HotEscalationLevel,
            DeviceCount = account.DeviceCount,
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
            message = $"Account '{account.Name}' was added in SAMSync 2.0.",
            deepLinkUrl = $"/accounts/{id}"
        }, ct: ct);
        await db.SaveChangesAsync(ct);

        account.Id = id.ToString();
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
        await ApplyPersonAsync(AccountFieldOptions.IntelligenceAnalystCategory, updated.SamSupportOwner,
            id => profile.SamSupportLookupId = id, () => profile.SamSupportUserId = null, ct);
        await ApplyPersonAsync(AccountFieldOptions.IntelligenceAnalystCategory, updated.IntelligenceAnalyst,
            id => profile.IntelAnalystLookupId = id, () => profile.IntelAnalystUserId = null, ct);
        await ApplyPersonAsync(AccountFieldOptions.IntelligenceAnalystCategory, updated.L3Escalation,
            id => profile.L3EscalationLookupId = id, () => profile.L3EscalationUserId = null, ct);
        await ApplyPersonAsync(AccountFieldOptions.ItxmSpecialistCategory, updated.ItxmSpecialist,
            id => profile.ItxmSpecialistLookupId = id, () => profile.ItxmSpecialistUserId = null, ct);
        profile.IntelVendorsJson = JsonSerializer.Serialize(
            (updated.Vendors ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            JsonOptions);
        profile.IsManagedService = updated.IsManagedService;
        profile.ManagedServiceType = updated.ManagedServiceType;
        profile.IsHotCustomer = updated.IsHotCustomer;
        profile.HotLevelCode = updated.HotEscalationLevel;
        await ApplyHotChangeAsync(accountId, updated, actor?.Id, actorEmail, now, ct);
        profile.DeviceCount = updated.DeviceCount;
        profile.NextRenewalDate = DateOnly.TryParse(updated.RenewalDate, out var rd) ? rd : profile.NextRenewalDate;
        profile.UpdatedAt = now;
        profile.UpdatedByUserId = actor?.Id;

        await db.SaveChangesAsync(ct);
        updated.Id = id;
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
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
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
        if (lookupId is Guid l && lookups.TryGetValue(l, out var listName)) return listName;
        if (userId is Guid u && users.TryGetValue(u, out var userName)) return userName;
        return string.Empty;
    }

    private async Task<Guid?> FindListItemIdAsync(string category, string? name, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var trimmed = name.Trim();
        return await db.LookupCatalog.Where(l => l.Category == category && l.DisplayName == trimmed)
            .OrderByDescending(l => l.IsActive)
            .Select(l => (Guid?)l.Id)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Sets a people field. Empty clears it. A name on the list replaces any older user link. A name
    /// that isn't on the list can only be an older value sent back unchanged (the controller checks), so it is left alone.
    /// </summary>
    private async Task ApplyPersonAsync(string category, string? name, Action<Guid?> setLookup, Action clearUser, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            setLookup(null);
            clearUser();
            return;
        }

        if (await FindListItemIdAsync(category, name, ct) is Guid id)
        {
            setLookup(id);
            clearUser();
        }
    }

    public async Task<OrbitIndicators?> GetOrbitIndicatorsAsync(string accountId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(accountId, out var id)) return null;
        var name = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == id && a.ArchivedAt == null)
            .Select(a => a.Name)
            .FirstOrDefaultAsync(ct);
        if (name is null) return null;
        return await OrbitIndicatorReader.ReadAsync(db.Database.GetDbConnection(), name, ct);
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
            var latest = await db.OrbitPlatformChecks.AsNoTracking()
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
        => await db.LookupCatalog.AsNoTracking()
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

        var existing = await db.LookupCatalog
            .Where(l => l.Category == category && l.DisplayName.ToLower() == lower)
            .OrderByDescending(l => l.IsActive)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (!existing.IsActive)
            {
                existing.IsActive = true;
                existing.UpdatedAt = now;
                AddAuditLog(actor?.Id, actorEmail, "AccountFieldListItemRestored", "samsync", "lookup_catalog", existing.Id, new { category, existing.DisplayName }, now);
                await db.SaveChangesAsync(ct);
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
        db.LookupCatalog.Add(item);
        AddAuditLog(actor?.Id, actorEmail, "AccountFieldListItemAdded", "samsync", "lookup_catalog", item.Id, new { category, item.DisplayName }, now);
        await db.SaveChangesAsync(ct);
        return new AccountFieldListItem { Id = item.Id.ToString(), Name = item.DisplayName };
    }

    public async Task<bool> RemoveFieldListItemAsync(string category, string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var itemId)) return false;
        var item = await db.LookupCatalog.FirstOrDefaultAsync(l => l.Id == itemId && l.Category == category && l.IsActive, ct);
        if (item is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        item.IsActive = false;
        item.UpdatedAt = now;
        AddAuditLog(actor?.Id, actorEmail, "AccountFieldListItemRemoved", "samsync", "lookup_catalog", item.Id, new { category, item.DisplayName }, now);
        await db.SaveChangesAsync(ct);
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

        var existing = db.LookupCatalog.Local.FirstOrDefault(l => l.Category == category && l.DisplayName == name)
            ?? await db.LookupCatalog.FirstOrDefaultAsync(l => l.Category == category && l.DisplayName == name, ct);
        if (existing is not null) return existing.Id;

        var baseCode = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
        var code = baseCode;
        for (var n = 2; await db.LookupCatalog.AnyAsync(l => l.Category == category && l.Code == code, ct)
            || db.LookupCatalog.Local.Any(l => l.Category == category && l.Code == code); n++)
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
        db.LookupCatalog.Add(item);
        // Saved now for the same reason as the account above: the profile's foreign key needs the row to exist first.
        await db.SaveChangesAsync(ct);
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

    public async Task<IReadOnlyList<AccountRenewal>> GetRenewalsAsync(string? accountId, CancellationToken ct = default)
    {
        var query = db.AccountRenewals.AsNoTracking().Where(r => r.ArchivedAt == null);
        if (Guid.TryParse(accountId, out var aid))
        {
            query = query.Where(r => r.AccountId == aid);
        }

        var renewals = await query.OrderBy(r => r.EndDate).ToListAsync(ct);
        var accountNames = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var renewalProducts = await db.RenewalProducts.AsNoTracking().ToListAsync(ct);
        var userNames = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return renewals.Select(r => new AccountRenewal
        {
            Id = r.Id.ToString(),
            AccountId = r.AccountId.ToString(),
            AccountName = accountNames.TryGetValue(r.AccountId, out var name) ? name : string.Empty,
            BillingSchedule = r.BillingSchedule ?? string.Empty,
            DealLength = r.DealLength ?? string.Empty,
            StartDate = r.StartDate.ToString("yyyy-MM-dd"),
            EndDate = r.EndDate.ToString("yyyy-MM-dd"),
            LicenseCount = r.LicenseCount,
            Expired = r.IsExpired,
            NoticeServed = r.IsNoticeServed,
            Note = r.Note ?? string.Empty,
            ApplicableProductIds = renewalProducts.Where(rp => rp.RenewalId == r.Id).Select(rp => rp.AccountProductId.ToString()).ToList(),
            OwnerUserId = r.OwnerUserId?.ToString() ?? string.Empty,
            OwnerName = r.OwnerUserId is Guid o && userNames.TryGetValue(o, out var on) ? on : string.Empty,
            NextAction = r.NextAction ?? string.Empty,
            NextActionDue = r.NextActionDue?.ToString("yyyy-MM-dd") ?? string.Empty,
            Outcome = r.Outcome,
            ProductAllocations = renewalProducts.Where(rp => rp.RenewalId == r.Id && rp.LicenseCount is not null)
                .Select(rp => new RenewalProductAllocation { ProductId = rp.AccountProductId.ToString(), LicenseCount = rp.LicenseCount!.Value }).ToList()
        }).ToList();
    }

    public async Task<AccountRenewal> CreateRenewalAsync(AccountRenewal renewal, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(renewal.Id, out var parsed) ? parsed : Guid.NewGuid();
        var accountId = Guid.TryParse(renewal.AccountId, out var aid)
            ? aid
            : await db.Accounts.Select(a => a.Id).FirstAsync(ct);
        var now = DateTimeOffset.UtcNow;

        var entity = new SharedAccountRenewal
        {
            Id = id,
            AccountId = accountId,
            BillingSchedule = renewal.BillingSchedule,
            DealLength = renewal.DealLength,
            StartDate = DateOnly.TryParse(renewal.StartDate, out var sd) ? sd : DateOnly.FromDateTime(DateTime.UtcNow),
            EndDate = DateOnly.TryParse(renewal.EndDate, out var ed) ? ed : DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)),
            LicenseCount = renewal.LicenseCount,
            IsExpired = renewal.Expired,
            IsNoticeServed = renewal.NoticeServed,
            Note = renewal.Note,
            OwnerUserId = Guid.TryParse(renewal.OwnerUserId, out var owner) ? owner : null,
            NextAction = string.IsNullOrWhiteSpace(renewal.NextAction) ? null : renewal.NextAction.Trim(),
            NextActionDue = DateOnly.TryParseExact(renewal.NextActionDue, "yyyy-MM-dd", out var due) ? due : null,
            Outcome = string.IsNullOrEmpty(renewal.Outcome) ? "Open" : renewal.Outcome,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        // EF knows no relationship between the two tables, so the renewal is saved before its product links.
        // A transaction of our own has to run inside the retrying execution strategy, or Npgsql refuses it.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            db.AccountRenewals.Add(entity);
            await db.SaveChangesAsync(ct);
            await SetRenewalProductsAsync(id, renewal, ct);
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        });
        renewal.Id = id.ToString();
        renewal.AccountId = accountId.ToString();
        return renewal;
    }

    public async Task<AccountRenewal?> UpdateRenewalAsync(string id, AccountRenewal updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var renewalId)) return null;
        var entity = await db.AccountRenewals.FirstOrDefaultAsync(r => r.Id == renewalId && r.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        entity.BillingSchedule = updated.BillingSchedule;
        entity.DealLength = updated.DealLength;
        if (DateOnly.TryParse(updated.StartDate, out var sd)) entity.StartDate = sd;
        if (DateOnly.TryParse(updated.EndDate, out var ed)) entity.EndDate = ed;
        entity.LicenseCount = updated.LicenseCount;
        entity.IsExpired = updated.Expired;
        entity.IsNoticeServed = updated.NoticeServed;
        entity.Note = updated.Note;
        var now = DateTimeOffset.UtcNow;
        var before = new { entity.OwnerUserId, entity.NextAction, entity.NextActionDue, entity.Outcome };
        entity.OwnerUserId = Guid.TryParse(updated.OwnerUserId, out var owner) ? owner : null;
        entity.NextAction = string.IsNullOrWhiteSpace(updated.NextAction) ? null : updated.NextAction.Trim();
        entity.NextActionDue = DateOnly.TryParseExact(updated.NextActionDue, "yyyy-MM-dd", out var due) ? due : null;
        var outcome = string.IsNullOrEmpty(updated.Outcome) ? entity.Outcome : updated.Outcome;
        if (outcome != entity.Outcome) entity.OutcomeAt = now;
        entity.Outcome = outcome;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        var after = new { entity.OwnerUserId, entity.NextAction, entity.NextActionDue, entity.Outcome };
        // Issue #136: ownership, follow-up and outcome changes are audited.
        if (!before.Equals(after))
            AddAuditLog(actor?.Id, actorEmail, "RenewalFollowUpChanged", "shared", "account_renewals", entity.Id, new { from = before, to = after }, now);
        await SetRenewalProductsAsync(renewalId, updated, ct);

        await db.SaveChangesAsync(ct);
        updated.Id = id;
        updated.Outcome = entity.Outcome;
        updated.OwnerName = entity.OwnerUserId is Guid o
            ? await db.Users.AsNoTracking().Where(u => u.Id == o).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? string.Empty
            : string.Empty;
        return updated;
    }

    /// <summary>Makes the renewal's product links and allocations match what was sent. The caller saves.</summary>
    private async Task SetRenewalProductsAsync(Guid renewalId, AccountRenewal renewal, CancellationToken ct)
    {
        var allocations = renewal.ProductAllocations.ToDictionary(a => Guid.Parse(a.ProductId), a => a.LicenseCount);
        var wanted = renewal.ApplicableProductIds.Select(Guid.Parse).ToHashSet();
        foreach (var link in await db.RenewalProducts.Where(rp => rp.RenewalId == renewalId).ToListAsync(ct))
        {
            if (wanted.Remove(link.AccountProductId))
                link.LicenseCount = allocations.TryGetValue(link.AccountProductId, out var n) ? n : null;
            else
                db.RenewalProducts.Remove(link);
        }
        db.RenewalProducts.AddRange(wanted.Select(productId => new SharedRenewalProduct
        {
            RenewalId = renewalId,
            AccountProductId = productId,
            LicenseCount = allocations.TryGetValue(productId, out var n) ? n : null
        }));
    }

    public async Task<bool> DeleteRenewalAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var renewalId)) return false;
        var entity = await db.AccountRenewals.FirstOrDefaultAsync(r => r.Id == renewalId && r.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "RenewalDeleted", "shared", "account_renewals", entity.Id, new { entity.AccountId, entity.EndDate }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<ConsultancyProject>> GetProjectsAsync(CancellationToken ct = default)
    {
        var projects = await db.ConsultancyProjects.AsNoTracking()
            .Where(p => p.ArchivedAt == null)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return projects.Select(p => new ConsultancyProject
        {
            Id = p.Id.ToString(),
            ProjectName = p.ProjectName,
            AccountId = p.AccountId.ToString(),
            AccountName = accounts.TryGetValue(p.AccountId, out var an) ? an : string.Empty,
            Consultant = p.ConsultantUserId is Guid cu && users.TryGetValue(cu, out var cn) ? cn : string.Empty,
            Status = p.StatusCode,
            WorkType = p.WorkTypeCode,
            EstimatedHours = p.EstimatedHours,
            Chargeable = p.IsChargeable,
            Invoiced = p.IsInvoiced,
            Revenue = p.Revenue,
            GrossProfit = p.GrossProfit,
            OrderReference = p.OrderRef ?? string.Empty,
            PurchaseOrderReference = p.PoRef ?? string.Empty,
            StatementOfWorkName = p.SowName ?? string.Empty,
            BookedDate = p.BookedAt?.ToString("yyyy-MM-dd") ?? string.Empty,
            Description = p.Description ?? string.Empty
        }).ToList();
    }

    public async Task<ConsultancyProject> CreateProjectAsync(ConsultancyProject project, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(project.Id, out var parsed) ? parsed : Guid.NewGuid();
        var accountId = Guid.TryParse(project.AccountId, out var aid)
            ? aid
            : await db.Accounts.Select(a => a.Id).FirstAsync(ct);
        var now = DateTimeOffset.UtcNow;

        var entity = new SamConsultancyProject
        {
            Id = id,
            AccountId = accountId,
            ConsultantUserId = actor?.Id,
            ProjectName = project.ProjectName,
            StatusCode = string.IsNullOrWhiteSpace(project.Status) ? "New" : project.Status,
            WorkTypeCode = string.IsNullOrWhiteSpace(project.WorkType) ? "Healthcheck" : project.WorkType,
            EstimatedHours = project.EstimatedHours,
            IsChargeable = project.Chargeable,
            IsInvoiced = project.Invoiced,
            Revenue = project.Revenue,
            GrossProfit = project.GrossProfit,
            OrderRef = project.OrderReference,
            PoRef = project.PurchaseOrderReference,
            SowName = project.StatementOfWorkName,
            BookedAt = DateTimeOffset.TryParse(project.BookedDate, out var bd) ? bd.ToUniversalTime() : null,
            Description = project.Description,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        db.ConsultancyProjects.Add(entity);
        // Issue #28: publishing saves, so the change and its outbox event are written together
        await bus.PublishAsync("samsync", "samsync.consultancy.project_created", new
        {
            projectId = id,
            projectName = project.ProjectName,
            recipientUserId = actor?.Id,
            title = "Consultancy Project Created",
            message = $"Project '{project.ProjectName}' was created.",
            deepLinkUrl = $"/consultancy/{id}"
        }, ct: ct);
        await db.SaveChangesAsync(ct);

        project.Id = id.ToString();
        project.AccountId = accountId.ToString();
        return project;
    }

    public async Task<ConsultancyProject?> UpdateProjectAsync(string id, ConsultancyProject updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var projectId)) return null;
        var entity = await db.ConsultancyProjects.FirstOrDefaultAsync(p => p.Id == projectId && p.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        entity.ProjectName = updated.ProjectName;
        entity.StatusCode = updated.Status;
        entity.WorkTypeCode = updated.WorkType;
        entity.EstimatedHours = updated.EstimatedHours;
        entity.IsChargeable = updated.Chargeable;
        entity.IsInvoiced = updated.Invoiced;
        entity.Revenue = updated.Revenue;
        entity.GrossProfit = updated.GrossProfit;
        entity.OrderRef = updated.OrderReference;
        entity.PoRef = updated.PurchaseOrderReference;
        entity.SowName = updated.StatementOfWorkName;
        entity.BookedAt = DateTimeOffset.TryParse(updated.BookedDate, out var bd) ? bd.ToUniversalTime() : entity.BookedAt;
        entity.Description = updated.Description;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.UpdatedByUserId = actor?.Id;

        await db.SaveChangesAsync(ct);
        updated.Id = id;
        return updated;
    }

    public async Task<bool> DeleteProjectAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var projectId)) return false;
        var entity = await db.ConsultancyProjects.FirstOrDefaultAsync(p => p.Id == projectId && p.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "ConsultancyProjectDeleted", "samsync", "consultancy_projects", entity.Id, new { entity.ProjectName }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<ConsultancyTask>> GetTasksAsync(CancellationToken ct = default)
    {
        var tasks = await db.ConsultancyTasks.AsNoTracking().Where(t => t.ArchivedAt == null).ToListAsync(ct);
        var projects = await db.ConsultancyProjects.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.ProjectName, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return tasks.Select(t => new ConsultancyTask
        {
            Id = t.Id.ToString(),
            ProjectId = t.ProjectId?.ToString() ?? string.Empty,
            ProjectName = t.ProjectId is Guid pid && projects.TryGetValue(pid, out var pn) ? pn : string.Empty,
            TaskName = t.TaskName,
            Status = t.StatusCode,
            EstimatedHours = t.EstimatedHours,
            BookedDate = t.BookedAt?.ToString("yyyy-MM-dd") ?? string.Empty,
            AssignedTo = t.AssignedUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : string.Empty
        }).ToList();
    }

    public async Task<ConsultancyTask> CreateTaskAsync(ConsultancyTask task, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(task.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Guid? projectId = Guid.TryParse(task.ProjectId, out var pid) ? pid : null;
        if (!projectId.HasValue && !string.IsNullOrWhiteSpace(task.ProjectName))
        {
            var matchedProj = await db.ConsultancyProjects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.ArchivedAt == null && p.ProjectName == task.ProjectName, ct);
            projectId = matchedProj?.Id;
        }

        Guid? assignedUserId = null;
        if (!string.IsNullOrWhiteSpace(task.AssignedTo))
        {
            var assignee = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == task.AssignedTo || u.Email == task.AssignedTo), ct);
            assignedUserId = assignee?.Id;
        }

        var entity = new SamConsultancyTask
        {
            Id = id,
            ProjectId = projectId,
            AssignedUserId = assignedUserId,
            TaskName = task.TaskName,
            StatusCode = string.IsNullOrWhiteSpace(task.Status) ? "New" : task.Status,
            EstimatedHours = task.EstimatedHours,
            BookedAt = DateTimeOffset.TryParse(task.BookedDate, out var bd) ? bd.ToUniversalTime() : null,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        db.ConsultancyTasks.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "TaskCreated", "samsync", "consultancy_tasks", id, new { task.TaskName, task.Status }, now);
        await db.SaveChangesAsync(ct);

        task.Id = id.ToString();
        task.ProjectId = projectId?.ToString() ?? string.Empty;
        return task;
    }

    public async Task<ConsultancyTask?> UpdateTaskAsync(string id, ConsultancyTask updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var taskId)) return null;
        var entity = await db.ConsultancyTasks.FirstOrDefaultAsync(t => t.Id == taskId && t.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        if (Guid.TryParse(updated.ProjectId, out var pid))
        {
            entity.ProjectId = pid;
        }
        if (!string.IsNullOrWhiteSpace(updated.AssignedTo))
        {
            var assignee = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == updated.AssignedTo || u.Email == updated.AssignedTo), ct);
            if (assignee is not null) entity.AssignedUserId = assignee.Id;
        }

        entity.TaskName = updated.TaskName;
        entity.StatusCode = string.IsNullOrWhiteSpace(updated.Status) ? entity.StatusCode : updated.Status;
        entity.EstimatedHours = updated.EstimatedHours;
        if (DateTimeOffset.TryParse(updated.BookedDate, out var bd)) entity.BookedAt = bd.ToUniversalTime();
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        AddAuditLog(actor?.Id, actorEmail, "TaskUpdated", "samsync", "consultancy_tasks", entity.Id, new { entity.TaskName, entity.StatusCode }, now);
        await db.SaveChangesAsync(ct);

        updated.Id = id;
        updated.ProjectId = entity.ProjectId?.ToString() ?? string.Empty;
        return updated;
    }

    public async Task<bool> DeleteTaskAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var taskId)) return false;
        var entity = await db.ConsultancyTasks.FirstOrDefaultAsync(t => t.Id == taskId && t.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "TaskDeleted", "samsync", "consultancy_tasks", entity.Id, new { entity.TaskName }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<SamDocument>> GetDocumentsAsync(CancellationToken ct = default)
    {
        var docs = await db.Documents.AsNoTracking().Where(d => d.ArchivedAt == null).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var projects = await db.ConsultancyProjects.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.ProjectName, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var docIds = docs.Select(d => d.Id).ToList();
        var recsByDoc = (await db.DocumentRecommendations.AsNoTracking()
                .Where(r => r.ArchivedAt == null && docIds.Contains(r.DocumentId))
                .ToListAsync(ct))
            .ToLookup(r => r.DocumentId);

        return docs.Select(d => new SamDocument
        {
            Id = d.Id.ToString(),
            DocumentName = d.DocumentName,
            AccountId = d.AccountId.ToString(),
            AccountName = accounts.TryGetValue(d.AccountId, out var an) ? an : string.Empty,
            ProjectId = d.ProjectId?.ToString(),
            ProjectName = d.ProjectId is Guid pid && projects.TryGetValue(pid, out var pn) ? pn : string.Empty,
            Consultant = d.ConsultantUserId is Guid cid && users.TryGetValue(cid, out var cn) ? cn : string.Empty,
            DocumentDate = d.DocumentDate.ToString("yyyy-MM-dd"),
            Status = d.Status,
            Format = d.DocumentFormat,
            DaysInBusinessHours = d.InHoursDays,
            DaysOutOfHours = d.OutOfHoursDays,
            PortalUrl = d.PortalUrl ?? string.Empty,
            PortalAuthMethod = d.PortalAuthMethod ?? "SSO",
            InventoriedDevices = d.InventoriedDevices,
            CompliantApplications = d.CompliantApplications,
            TemplateId = d.TemplateId,
            CustomFieldsJson = string.IsNullOrWhiteSpace(d.CustomFieldsJson) ? "{}" : d.CustomFieldsJson,
            FrozenSnapshotId = d.FrozenSnapshotId,
            Review = d.ReviewStatus is null ? null : new DocumentReview
            {
                Status = d.ReviewStatus,
                SubmittedByUserId = d.ReviewSubmittedByUserId,
                SubmittedBy = d.ReviewSubmittedByUserId is Guid sb && users.TryGetValue(sb, out var sbn) ? sbn : null,
                SubmittedAt = d.ReviewSubmittedAt?.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                ReviewedBy = d.ReviewedByUserId is Guid rb && users.TryGetValue(rb, out var rbn) ? rbn : null,
                ReviewedAt = d.ReviewedAt?.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                Note = d.ReviewNote,
                SnapshotId = d.ReviewSnapshotId,
            },
            Sections = DeserializeObject<DocumentSections>(d.SectionFlagsJson) ?? new DocumentSections(),
            Content = DocumentContentMapper.ToContent(d, recsByDoc[d.Id])
        }).ToList();
    }

    public async Task<SamDocument> CreateDocumentAsync(SamDocument doc, string actorEmail, CancellationToken ct = default)
    {
        DocumentContentMapper.NormalizeAliases(doc);
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(doc.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Guid accountId;
        if (Guid.TryParse(doc.AccountId, out var aid))
        {
            accountId = aid;
        }
        else
        {
            var matchedAccount = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.ArchivedAt == null && a.Name == doc.AccountName, ct);
            accountId = matchedAccount?.Id ?? await db.Accounts.Where(a => a.ArchivedAt == null).Select(a => a.Id).FirstAsync(ct);
        }

        Guid? projectId = Guid.TryParse(doc.ProjectId, out var parsedProjId) ? parsedProjId : null;
        if (!projectId.HasValue && !string.IsNullOrWhiteSpace(doc.ProjectName))
        {
            var proj = await db.ConsultancyProjects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.ArchivedAt == null && p.ProjectName == doc.ProjectName, ct);
            projectId = proj?.Id;
        }

        Guid? consultantId = actor?.Id;
        if (!string.IsNullOrWhiteSpace(doc.Consultant))
        {
            var con = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == doc.Consultant || u.Email == doc.Consultant), ct);
            if (con is not null) consultantId = con.Id;
        }

        var customFieldsJson = string.IsNullOrWhiteSpace(doc.CustomFieldsJson) ? "{}" : doc.CustomFieldsJson;

        var entity = new SamDocumentEntity
        {
            Id = id,
            AccountId = accountId,
            ProjectId = projectId,
            ConsultantUserId = consultantId,
            DocumentName = doc.DocumentName,
            DocumentDate = DateOnly.TryParse(doc.DocumentDate, out var dd) ? dd : DateOnly.FromDateTime(DateTime.UtcNow),
            Status = string.IsNullOrWhiteSpace(doc.Status) ? "Draft" : doc.Status,
            DocumentFormat = string.IsNullOrWhiteSpace(doc.Format) ? "Classic Snow Healthcheck" : doc.Format,
            InHoursDays = doc.DaysInBusinessHours,
            OutOfHoursDays = doc.DaysOutOfHours,
            PortalUrl = string.IsNullOrWhiteSpace(doc.PortalUrl) ? null : doc.PortalUrl,
            PortalAuthMethod = string.IsNullOrWhiteSpace(doc.PortalAuthMethod) ? "SSO" : doc.PortalAuthMethod,
            InventoriedDevices = doc.InventoriedDevices,
            CompliantApplications = doc.CompliantApplications,
            SectionFlagsJson = JsonSerializer.Serialize(doc.Sections ?? new DocumentSections(), JsonOptions),
            TemplateId = doc.TemplateId,
            CustomFieldsJson = customFieldsJson,
            FrozenSnapshotId = null,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        DocumentContentMapper.ApplyToEntity(doc, entity);
        db.Documents.Add(entity);
        var createdRecs = ReplaceRecommendations(id, DocumentContentMapper.ReadRecommendations(doc) ?? [], [], actor?.Id, now);
        AddAuditLog(actor?.Id, actorEmail, "DocumentCreated", "samsync", "documents", id, new { doc.DocumentName, doc.Status, doc.TemplateId }, now);
        await db.SaveChangesAsync(ct);

        doc.Id = id.ToString();
        doc.AccountId = accountId.ToString();
        doc.ProjectId = projectId?.ToString();
        doc.CustomFieldsJson = customFieldsJson;
        doc.FrozenSnapshotId = null;
        doc.Content = DocumentContentMapper.ToContent(entity, createdRecs);
        return doc;
    }

    public async Task<DocumentUpdateResult> UpdateDocumentAsync(string id, SamDocument updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var docId)) return new DocumentUpdateResult(DocumentMutationStatus.NotFound);
        var entity = await db.Documents.FirstOrDefaultAsync(d => d.Id == docId && d.ArchivedAt == null, ct);
        if (entity is null) return new DocumentUpdateResult(DocumentMutationStatus.NotFound);

        if (entity.FrozenSnapshotId is not null)
        {
            return new DocumentUpdateResult(DocumentMutationStatus.FrozenConflict, null, entity.FrozenSnapshotId);
        }
        if (entity.ReviewStatus == "In review") return new DocumentUpdateResult(DocumentMutationStatus.InReview);

        DocumentContentMapper.NormalizeAliases(updated);
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        if (Guid.TryParse(updated.AccountId, out var aid)) entity.AccountId = aid;
        if (Guid.TryParse(updated.ProjectId, out var pid)) entity.ProjectId = pid;
        if (!string.IsNullOrWhiteSpace(updated.Consultant))
        {
            var con = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == updated.Consultant || u.Email == updated.Consultant), ct);
            if (con is not null) entity.ConsultantUserId = con.Id;
        }

        entity.DocumentName = updated.DocumentName;
        if (DateOnly.TryParse(updated.DocumentDate, out var dd)) entity.DocumentDate = dd;
        entity.Status = string.IsNullOrWhiteSpace(updated.Status) ? entity.Status : updated.Status;
        entity.DocumentFormat = string.IsNullOrWhiteSpace(updated.Format) ? entity.DocumentFormat : updated.Format;
        entity.InHoursDays = updated.DaysInBusinessHours;
        entity.OutOfHoursDays = updated.DaysOutOfHours;
        entity.PortalUrl = string.IsNullOrWhiteSpace(updated.PortalUrl) ? null : updated.PortalUrl;
        entity.PortalAuthMethod = string.IsNullOrWhiteSpace(updated.PortalAuthMethod) ? entity.PortalAuthMethod : updated.PortalAuthMethod;
        entity.InventoriedDevices = updated.InventoriedDevices;
        entity.CompliantApplications = updated.CompliantApplications;
        entity.SectionFlagsJson = JsonSerializer.Serialize(updated.Sections ?? new DocumentSections(), JsonOptions);
        if (updated.TemplateId.HasValue)
        {
            entity.TemplateId = updated.TemplateId.Value;
        }
        if (!string.IsNullOrWhiteSpace(updated.CustomFieldsJson))
        {
            entity.CustomFieldsJson = updated.CustomFieldsJson;
        }
        DocumentContentMapper.ApplyToEntity(updated, entity);

        var existingRecs = await db.DocumentRecommendations
            .Where(r => r.DocumentId == entity.Id && r.ArchivedAt == null)
            .ToListAsync(ct);
        var incomingRecs = DocumentContentMapper.ReadRecommendations(updated);
        var currentRecs = incomingRecs is null
            ? existingRecs
            : ReplaceRecommendations(entity.Id, incomingRecs, existingRecs, actor?.Id, now);

        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        AddAuditLog(actor?.Id, actorEmail, "DocumentUpdated", "samsync", "documents", entity.Id, new { entity.DocumentName, entity.Status, entity.TemplateId }, now);
        await db.SaveChangesAsync(ct);

        updated.Id = id;
        updated.AccountId = entity.AccountId.ToString();
        updated.ProjectId = entity.ProjectId?.ToString();
        updated.TemplateId = entity.TemplateId;
        updated.CustomFieldsJson = entity.CustomFieldsJson;
        updated.FrozenSnapshotId = entity.FrozenSnapshotId;
        updated.InventoriedDevices = entity.InventoriedDevices;
        updated.PortalUrl = entity.PortalUrl ?? string.Empty;
        updated.Content = DocumentContentMapper.ToContent(entity, currentRecs);
        return new DocumentUpdateResult(DocumentMutationStatus.Success, updated);
    }

    /// <summary>
    /// Archives the document's current healthcheck advice and adds the incoming items in order.
    /// The generator reads these rows for the Recommendations section of the PDF.
    /// </summary>
    private List<SamDocumentRecommendation> ReplaceRecommendations(
        Guid documentId,
        List<RecommendationInput> incoming,
        List<SamDocumentRecommendation> existing,
        Guid? actorId,
        DateTimeOffset now)
    {
        foreach (var old in existing)
        {
            old.ArchivedAt = now;
            old.UpdatedAt = now;
            old.UpdatedByUserId = actorId;
        }

        var added = incoming.Select((r, i) => new SamDocumentRecommendation
        {
            Id = Guid.NewGuid(),
            DocumentId = documentId,
            Severity = r.Severity,
            Title = r.Title,
            Comment = r.Comment,
            SortOrder = i,
            CreatedAt = now,
            CreatedByUserId = actorId,
            UpdatedAt = now,
            UpdatedByUserId = actorId
        }).ToList();

        db.DocumentRecommendations.AddRange(added);
        return added;
    }

    public async Task<DocumentMutationStatus> DeleteDocumentAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var docId)) return DocumentMutationStatus.NotFound;
        var entity = await db.Documents.FirstOrDefaultAsync(d => d.Id == docId && d.ArchivedAt == null, ct);
        if (entity is null) return DocumentMutationStatus.NotFound;

        if (entity.FrozenSnapshotId is not null)
        {
            return DocumentMutationStatus.FrozenConflict;
        }
        if (await db.DocumentSnapshots.AnyAsync(s => s.DocumentId == docId && s.IsFrozen, ct))
        {
            return DocumentMutationStatus.Issued;
        }

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "DocumentDeleted", "samsync", "documents", entity.Id, new { entity.DocumentName }, now);

        await db.SaveChangesAsync(ct);
        return DocumentMutationStatus.Success;
    }

    public async Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default)
    {
        var servers = await db.MasterServers.AsNoTracking().Where(s => s.ArchivedAt == null).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        return servers.Select(s => new MasterServer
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
            Automations = DeserializeList<ServerAutomation>(s.AutomationsJson)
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

        return new ServerMutationResult(ServerMutationStatus.Success, (await GetServersAsync(ct)).First(s => s.Id == entity.Id.ToString()));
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

        return new ServerMutationResult(ServerMutationStatus.Success, (await GetServersAsync(ct)).First(s => s.Id == id));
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

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public async Task<IReadOnlyList<AccountContact>> GetContactsAsync(CancellationToken ct = default)
    {
        var contacts = await db.Contacts.AsNoTracking()
            .Where(c => c.ArchivedAt == null)
            .OrderBy(c => c.FullName)
            .ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var dtos = contacts.Select(c => ToContactDto(c, now)).ToList();
        await MarkMainAndBackupAsync(contacts, dtos, ct);
        return dtos;
    }

    /// <summary>Sets each contact's ContactRole (Main or Backup, see ContactRoles), from what the admin console's ServiceNow sync keeps
    /// in shared.connector_records: each account's primary contact, and when ServiceNow last changed each contact.</summary>
    private async Task MarkMainAndBackupAsync(List<SharedContact> contacts, List<AccountContact> dtos, CancellationToken ct)
    {
        if (contacts.Count == 0) return;
        var accountIds = contacts.Select(c => (Guid?)c.AccountId).Distinct().ToList();
        var primaries = (await db.ConnectorRecords.AsNoTracking()
                .Where(r => r.PlatformType == "ServiceNow" && r.DatasetKey == "accounts" && r.ArchivedAt == null && accountIds.Contains(r.CanonicalEntityId))
                .Select(r => new { r.CanonicalEntityId, r.PayloadJson, r.SyncedAt })
                .ToListAsync(ct))
            .GroupBy(r => r.CanonicalEntityId!.Value)
            .ToDictionary(g => g.Key, g => ContactRoles.PrimaryFromPayload(g.OrderByDescending(r => r.SyncedAt).First().PayloadJson));
        var snIds = contacts.Where(c => !string.IsNullOrWhiteSpace(c.ServicenowContactId)).Select(c => c.ServicenowContactId!).Distinct().ToList();
        var changed = snIds.Count == 0
            ? new Dictionary<string, DateTimeOffset>()
            : (await db.ConnectorRecords.AsNoTracking()
                    .Where(r => r.PlatformType == "ServiceNow" && r.DatasetKey == "contacts" && r.ArchivedAt == null && r.SourceUpdatedAt != null && snIds.Contains(r.ExternalId))
                    .Select(r => new { r.ExternalId, r.SourceUpdatedAt })
                    .ToListAsync(ct))
                .GroupBy(r => r.ExternalId)
                .ToDictionary(g => g.Key, g => g.Max(r => r.SourceUpdatedAt!.Value));

        var byId = dtos.ToDictionary(d => d.Id);
        foreach (var account in contacts.GroupBy(c => c.AccountId))
        {
            var people = account.Select(c => new ContactRoles.Person(c.Id.ToString(), c.FullName, c.IsLeadContact, c.ServicenowContactId,
                !string.IsNullOrWhiteSpace(c.ServicenowContactId) && changed.TryGetValue(c.ServicenowContactId!, out var t) ? t : c.UpdatedAt)).ToList();
            primaries.TryGetValue(account.Key, out var primary);
            var (main, backup) = ContactRoles.Pick(people, primary);
            if (main is not null) byId[main].ContactRole = ContactRoles.Main;
            if (backup is not null) byId[backup].ContactRole = ContactRoles.Backup;
        }
    }

    public async Task<ContactMutationResult> CreateContactAsync(AccountContact contact, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(contact.AccountId, out var accountId)
            || !await db.Accounts.AnyAsync(a => a.Id == accountId && a.ArchivedAt == null, ct))
        {
            return new ContactMutationResult(AccountItemMutationStatus.AccountNotFound);
        }

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var entity = new SharedContact
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            CreatedAt = now,
            CreatedByUserId = actor?.Id
        };
        ApplyContactFields(entity, contact, actor?.Id, now);
        db.Contacts.Add(entity);
        if (entity.IsLeadContact) await ClearOtherLeadContactsAsync(accountId, entity.Id, ct);
        AddAuditLog(actor?.Id, actorEmail, "ContactCreated", "shared", "contacts", entity.Id, new { entity.FullName, entity.AccountId }, now);
        await db.SaveChangesAsync(ct);
        return new ContactMutationResult(AccountItemMutationStatus.Success, ToContactDto(entity, now));
    }

    public async Task<ContactMutationResult> UpdateContactAsync(string id, AccountContact updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var contactId)) return new ContactMutationResult(AccountItemMutationStatus.NotFound);
        var entity = await db.Contacts.FirstOrDefaultAsync(c => c.Id == contactId && c.ArchivedAt == null, ct);
        if (entity is null) return new ContactMutationResult(AccountItemMutationStatus.NotFound);

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        ApplyContactFields(entity, updated, actor?.Id, now);
        if (entity.IsLeadContact) await ClearOtherLeadContactsAsync(entity.AccountId, entity.Id, ct);
        AddAuditLog(actor?.Id, actorEmail, "ContactUpdated", "shared", "contacts", entity.Id, new { entity.FullName, entity.AccountPermission, entity.StakeholderRole, entity.Influence }, now);
        await db.SaveChangesAsync(ct);
        return new ContactMutationResult(AccountItemMutationStatus.Success, ToContactDto(entity, now));
    }

    /// <summary>Copies the fields a person edits. The account link is set on create only.</summary>
    private static void ApplyContactFields(SharedContact entity, AccountContact src, Guid? actorId, DateTimeOffset now)
    {
        entity.FullName = src.FullName.Trim();
        entity.Email = NullIfBlank(src.Email);
        entity.JobRole = NullIfBlank(src.ApplicationRole);
        entity.AccountPermission = src.AccountPermission;
        entity.SnowPortalUsername = NullIfBlank(src.ApplicationUsername);
        entity.ApplicationInvitedAt = AccountItemValidation.ParseDate(src.InviteDate);
        entity.ApplicationLastActiveAt = AccountItemValidation.ParseDate(src.LastActivityDate);
        entity.IsLeadContact = src.IsLeadContact;
        entity.StakeholderRole = NullIfBlank(src.StakeholderRole);
        entity.Influence = NullIfBlank(src.Influence);
        if (!string.IsNullOrWhiteSpace(src.ServiceNowId)) entity.ServicenowContactId = src.ServiceNowId.Trim();
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actorId;
    }

    private async Task ClearOtherLeadContactsAsync(Guid accountId, Guid keepId, CancellationToken ct)
    {
        var others = await db.Contacts
            .Where(c => c.AccountId == accountId && c.Id != keepId && c.IsLeadContact && c.ArchivedAt == null)
            .ToListAsync(ct);
        foreach (var c in others) c.IsLeadContact = false;
    }

    private static AccountContact ToContactDto(SharedContact c, DateTimeOffset now) => new()
    {
        Id = c.Id.ToString(),
        AccountId = c.AccountId.ToString(),
        FullName = c.FullName,
        Email = c.Email ?? string.Empty,
        ApplicationUsername = c.SnowPortalUsername ?? string.Empty,
        ApplicationRole = c.JobRole ?? string.Empty,
        AccountPermission = c.AccountPermission ?? "User",
        InviteDate = c.ApplicationInvitedAt?.ToString("yyyy-MM-dd") ?? string.Empty,
        LastActivityDate = c.ApplicationLastActiveAt?.ToString("yyyy-MM-dd") ?? string.Empty,
        FlagOnHealthcheck = AccountItemValidation.IsFlagged(c.ApplicationLastActiveAt, now),
        IsLeadContact = c.IsLeadContact,
        ServiceNowId = c.ServicenowContactId,
        StakeholderRole = c.StakeholderRole ?? string.Empty,
        Influence = c.Influence ?? string.Empty
    };

    public async Task<IReadOnlyList<AccountProduct>> GetAccountProductsAsync(CancellationToken ct = default)
    {
        var rows = await db.AccountProducts.AsNoTracking().Where(p => p.ArchivedAt == null).ToListAsync(ct);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var renewalLinks = await db.RenewalProducts.AsNoTracking().ToListAsync(ct);
        var renewalByProduct = renewalLinks
            .GroupBy(r => r.AccountProductId)
            .ToDictionary(g => g.Key, g => g.First().RenewalId);

        return rows
            .Select(r => ToAccountProductDto(r, products.GetValueOrDefault(r.ProductId),
                accounts.GetValueOrDefault(r.AccountId), renewalByProduct.TryGetValue(r.Id, out var ren) ? ren : null))
            .OrderBy(p => p.AccountName).ThenBy(p => p.ProductName)
            .ToList();
    }

    public async Task<AccountProductMutationResult> CreateAccountProductAsync(AccountProduct product, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(product.AccountId, out var accountId)) return new AccountProductMutationResult(AccountItemMutationStatus.AccountNotFound);
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);
        if (account is null) return new AccountProductMutationResult(AccountItemMutationStatus.AccountNotFound);

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var catalogProduct = await FindOrCreateProductAsync(product, actor?.Id, now, ct);
        var entity = new SharedAccountProduct
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            ProductId = catalogProduct.Id,
            CreatedAt = now,
            CreatedByUserId = actor?.Id
        };
        ApplyAccountProductFields(entity, product, actor?.Id, now);
        db.AccountProducts.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "AccountProductCreated", "shared", "account_products", entity.Id,
            new { catalogProduct.ProductName, entity.AccountId }, now);
        await db.SaveChangesAsync(ct);
        return new AccountProductMutationResult(AccountItemMutationStatus.Success,
            ToAccountProductDto(entity, catalogProduct, account.Name, null));
    }

    public async Task<AccountProductMutationResult> UpdateAccountProductAsync(string id, AccountProduct updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var rowId)) return new AccountProductMutationResult(AccountItemMutationStatus.NotFound);
        var entity = await db.AccountProducts.FirstOrDefaultAsync(p => p.Id == rowId && p.ArchivedAt == null, ct);
        if (entity is null) return new AccountProductMutationResult(AccountItemMutationStatus.NotFound);

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var catalogProduct = await FindOrCreateProductAsync(updated, actor?.Id, now, ct);
        entity.ProductId = catalogProduct.Id;
        ApplyAccountProductFields(entity, updated, actor?.Id, now);
        AddAuditLog(actor?.Id, actorEmail, "AccountProductUpdated", "shared", "account_products", entity.Id,
            new { catalogProduct.ProductName, entity.PassedAggregationTest, entity.PassedPortalTest }, now);
        await db.SaveChangesAsync(ct);

        var accountName = await db.Accounts.AsNoTracking().Where(a => a.Id == entity.AccountId).Select(a => a.Name).FirstOrDefaultAsync(ct);
        var renewalId = await db.RenewalProducts.AsNoTracking().Where(r => r.AccountProductId == entity.Id).Select(r => (Guid?)r.RenewalId).FirstOrDefaultAsync(ct);
        return new AccountProductMutationResult(AccountItemMutationStatus.Success,
            ToAccountProductDto(entity, catalogProduct, accountName, renewalId));
    }

    /// <summary>
    /// Products are a shared catalogue keyed by name (uq_products_product_name). An existing
    /// product is reused as it is; a new name adds a catalogue entry with the set and vendor given.
    /// </summary>
    private async Task<SharedProduct> FindOrCreateProductAsync(AccountProduct src, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var name = src.ProductName.Trim();
        var existing = db.Products.Local.FirstOrDefault(p => p.ProductName == name)
            ?? await db.Products.FirstOrDefaultAsync(p => p.ProductName == name, ct);
        if (existing is not null) return existing;

        var set = string.IsNullOrWhiteSpace(src.ProductSet) ? "Other" : src.ProductSet.Trim();
        var created = new SharedProduct
        {
            Id = Guid.NewGuid(),
            ProductName = name,
            ProductSet = set,
            ProductVendor = string.IsNullOrWhiteSpace(src.ProductVendor) ? "Other" : src.ProductVendor.Trim(),
            IsConnector = set.Contains("Connector", StringComparison.OrdinalIgnoreCase),
            CreatedAt = now,
            CreatedByUserId = actorId,
            UpdatedAt = now,
            UpdatedByUserId = actorId
        };
        db.Products.Add(created);
        // The model maps no relationship between products and account_products, so EF can't order
        // the inserts itself. Save the catalogue row first or Postgres rejects the account product
        // with account_products_product_id_fkey.
        await db.SaveChangesAsync(ct);
        return created;
    }

    private static void ApplyAccountProductFields(SharedAccountProduct entity, AccountProduct src, Guid? actorId, DateTimeOffset now)
    {
        entity.OrderRef = NullIfBlank(src.OrderReference);
        entity.Schedule = NullIfBlank(src.Schedule);
        entity.PassedAggregationTest = src.PassedAggregationTest;
        entity.PassedPortalTest = src.PassedPortalTest;
        entity.TestingNote = NullIfBlank(src.TestingNote);
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actorId;
    }

    private static AccountProduct ToAccountProductDto(SharedAccountProduct r, SharedProduct? p, string? accountName, Guid? renewalId) => new()
    {
        Id = r.Id.ToString(),
        AccountId = r.AccountId.ToString(),
        AccountName = accountName ?? string.Empty,
        ProductName = p?.ProductName ?? string.Empty,
        ProductSet = p?.ProductSet ?? string.Empty,
        ProductVendor = p?.ProductVendor ?? string.Empty,
        OrderReference = r.OrderRef ?? string.Empty,
        Schedule = r.Schedule ?? string.Empty,
        RenewalId = renewalId?.ToString(),
        PassedAggregationTest = r.PassedAggregationTest,
        PassedPortalTest = r.PassedPortalTest,
        TestingNote = r.TestingNote ?? string.Empty
    };

    public async Task<IReadOnlyList<SupportCase>> GetCasesAsync(int? closedSinceDays = null, string? accountId = null, CancellationToken ct = default)
    {
        var query = db.Cases.AsNoTracking().Where(c => c.ArchivedAt == null);
        if (!string.IsNullOrEmpty(accountId))
        {
            if (!Guid.TryParse(accountId, out var account)) return [];
            query = query.Where(c => c.AccountId == account);
        }
        if (closedSinceDays is { } days)
        {
            var cutoff = DateTimeOffset.UtcNow.AddDays(-days);
            // Resolved and some synced cases have no closed date, so fall back to the next best one.
            query = query.Where(c => c.IsActive || (c.ClosedAt ?? c.ResolvedAt ?? c.ServicenowUpdatedAt ?? c.UpdatedAt) >= cutoff);
        }
        var cases = await query
            .OrderByDescending(c => c.OpenedAt)
            .ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var contacts = await db.Contacts.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.FullName, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var summaries = await db.CaseSummaries.AsNoTracking().ToDictionaryAsync(s => s.CaseId, ct);

        return cases.Select(c => new SupportCase
        {
            Id = c.Id.ToString(),
            CaseNumber = c.CaseNumber ?? c.VendorCaseRef ?? string.Empty,
            ServiceNowId = c.IsVendorCase ? string.Empty : c.ServicenowCaseId ?? string.Empty,
            AccountId = c.AccountId?.ToString() ?? string.Empty,
            CustomerReference = c.CustomerReference ?? string.Empty,
            AccountName = c.AccountId is Guid aid && accounts.TryGetValue(aid, out var an) ? an : string.Empty,
            ContactName = c.ContactId is Guid cid && contacts.TryGetValue(cid, out var cn) ? cn : string.Empty,
            // Until ServiceNow's assignee is linked to a SAMSync user, show their ServiceNow name
            AssignedUser = c.AssignedUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : c.ServicenowAssignedToName ?? string.Empty,
            AssignedUserId = c.AssignedUserId,
            IsActive = c.IsActive,
            Priority = c.Priority ?? "P3",
            State = c.State,
            ShortDescription = c.ShortDescription ?? string.Empty,
            OpenedAt = c.OpenedAt.ToString("yyyy-MM-dd"),
            IsVendorCase = c.IsVendorCase,
            CaseSource = c.CaseSource,
            UpdatedOnSn = c.IsVendorCase || c.ServicenowUpdatedAt is null
                ? string.Empty
                : c.ServicenowUpdatedAt.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm"),
            LastUpdatedAt = LastActioned(c),
            ClosedAt = ClosedOn(c),
            Category = c.Category,
            Subcategory = c.Subcategory,
            CategorySetBy = c.CategorySetBy,
            AiSummary = summaries.TryGetValue(c.Id, out var s) ? ToAiSummary(c, s) : null
        }).ToList();
    }

    private static CaseAiSummary ToAiSummary(SharedCase c, SharedCaseSummary s) => new()
    {
        Status = s.Status,
        GeneratedAt = s.GeneratedAt?.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
        Stale = s.GeneratedAt is { } g && c.ServicenowUpdatedAt > g,
        Queued = s.RequestedAt is { } r && (s.AttemptedAt is null || r > s.AttemptedAt),
        Error = s.Error,
        Summary = s.SummaryJson is null ? null : JsonDocument.Parse(s.SummaryJson).RootElement.Clone(),
    };

    public async Task<SummaryRequestResult> RequestCaseSummaryAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var caseId)) return new(404);
        var c = await db.Cases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId && x.ArchivedAt == null, ct);
        if (c is null) return new(404);
        if (c.CaseSource != "ServiceNow" || c.ServicenowCaseId is null) return new(400, "Only ServiceNow cases can be summarised for now.");
        var mode = await db.AppSettings.AsNoTracking().Where(x => x.Key == AiSummaries.ModeKey).Select(x => x.Value).FirstOrDefaultAsync(ct);
        if (mode is null or "off") return new(409, "AI summaries are switched off.");

        var now = DateTimeOffset.UtcNow;
        var summary = await db.CaseSummaries.FirstOrDefaultAsync(x => x.CaseId == caseId, ct);
        // One request per case every 5 minutes caps what a busy page can spend.
        if (summary?.RequestedAt is { } last && now - last < TimeSpan.FromMinutes(5))
            return new(429, "This case was asked for a summary in the last 5 minutes.");
        if (summary is null) db.CaseSummaries.Add(summary = new SharedCaseSummary { CaseId = caseId });
        summary.RequestedAt = now;
        summary.RequestedByUserId = (await FindUserByEmailAsync(actorEmail, ct))?.Id;
        await db.SaveChangesAsync(ct);
        return new(202);
    }

    private static string LastActioned(SharedCase c)
        => (!c.IsVendorCase && c.ServicenowUpdatedAt is { } sn ? sn : c.UpdatedAt)
            .UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The day a resolved or closed case was closed (else resolved). Null while open, so a reopened case keeps no stale date.</summary>
    public static string? ClosedOn(SharedCase c) =>
        string.Equals(c.State, "Closed", StringComparison.OrdinalIgnoreCase) || string.Equals(c.State, "Resolved", StringComparison.OrdinalIgnoreCase)
            ? (c.ClosedAt ?? c.ResolvedAt)?.ToString("yyyy-MM-dd")
            : null;

    public async Task<SupportCase> CreateCaseAsync(SupportCase supportCase, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(supportCase.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Guid? accountId = null;
        if (!string.IsNullOrWhiteSpace(supportCase.AccountName))
        {
            var acc = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.ArchivedAt == null && a.Name == supportCase.AccountName, ct);
            accountId = acc?.Id;
        }

        Guid? assignedUserId = null;
        if (!string.IsNullOrWhiteSpace(supportCase.AssignedUser))
        {
            var assignee = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == supportCase.AssignedUser || u.Email == supportCase.AssignedUser), ct);
            assignedUserId = assignee?.Id;
        }

        var caseNumber = string.IsNullOrWhiteSpace(supportCase.CaseNumber)
            ? $"CS-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}"
            : supportCase.CaseNumber.Trim();
        var state = string.IsNullOrWhiteSpace(supportCase.State) ? "Open" : supportCase.State.Trim();

        var entity = new SharedCase
        {
            Id = id,
            AccountId = accountId,
            AssignedUserId = assignedUserId,
            // A case raised in SAMSync. Its ServiceNow ID comes back from the ServiceNow sync, never from the request (CaseRules).
            CaseSource = CaseRules.Internal,
            CaseNumber = caseNumber,
            IsVendorCase = supportCase.IsVendorCase,
            ServicenowCaseId = null,
            IsActive = SharedCase.ActiveFor(state, supportCase.IsActive),
            Priority = string.IsNullOrWhiteSpace(supportCase.Priority) ? "P3" : supportCase.Priority.Trim(),
            State = state,
            ShortDescription = supportCase.ShortDescription,
            OpenedAt = DateTimeOffset.TryParse(supportCase.OpenedAt, out var oa) ? oa.ToUniversalTime() : now,
            ResolvedAt = string.Equals(state, "Resolved", StringComparison.OrdinalIgnoreCase) ? now : null,
            ClosedAt = string.Equals(state, "Closed", StringComparison.OrdinalIgnoreCase) ? now : null,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        db.Cases.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "CaseCreated", "shared", "cases", id, new { caseNumber, state }, now);
        await db.SaveChangesAsync(ct);

        supportCase.Id = id.ToString();
        supportCase.IsActive = entity.IsActive;
        supportCase.AccountId = accountId?.ToString() ?? string.Empty;
        supportCase.CustomerReference = string.Empty;
        supportCase.AssignedUserId = assignedUserId;
        supportCase.CaseSource = entity.CaseSource;
        supportCase.ServiceNowId = entity.ServicenowCaseId ?? string.Empty;
        supportCase.UpdatedOnSn = string.Empty;
        supportCase.LastUpdatedAt = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        supportCase.CaseNumber = caseNumber;
        supportCase.OpenedAt = entity.OpenedAt.ToString("yyyy-MM-dd");
        supportCase.ClosedAt = ClosedOn(entity);
        return supportCase;
    }

    public async Task<SupportCase?> UpdateCaseAsync(string id, SupportCase updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var caseId)) return null;
        var entity = await db.Cases.FirstOrDefaultAsync(c => c.Id == caseId && c.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var before = await ServiceNowFieldsAsync(entity, ct);

        if (!string.IsNullOrWhiteSpace(updated.AccountName))
        {
            var acc = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.ArchivedAt == null && a.Name == updated.AccountName, ct);
            if (acc is not null) entity.AccountId = acc.Id;
        }

        if (!string.IsNullOrWhiteSpace(updated.AssignedUser))
        {
            var assignee = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ArchivedAt == null && (u.FullName == updated.AssignedUser || u.Email == updated.AssignedUser), ct);
            if (assignee is not null) entity.AssignedUserId = assignee.Id;
        }

        if (!string.IsNullOrWhiteSpace(updated.CaseNumber)) entity.CaseNumber = updated.CaseNumber.Trim();
        // A synced case's source decides the tick: Flexera cases stay vendor cases, and a case from or linked to
        // ServiceNow can't become one. The ServiceNow ID only ever comes from the ServiceNow sync (CaseRules).
        if (!CaseRules.VendorTickLocked(entity.CaseSource, entity.ServicenowCaseId))
        {
            entity.IsVendorCase = updated.IsVendorCase;
        }
        else if (string.Equals(entity.CaseSource, "Flexera", StringComparison.OrdinalIgnoreCase))
        {
            entity.IsVendorCase = true;
        }
        entity.Priority = string.IsNullOrWhiteSpace(updated.Priority) ? entity.Priority : updated.Priority.Trim();
        entity.State = string.IsNullOrWhiteSpace(updated.State) ? entity.State : updated.State.Trim();
        entity.IsActive = SharedCase.ActiveFor(entity.State, updated.IsActive);
        entity.ShortDescription = updated.ShortDescription;
        // A user's category sticks: the AI never overwrites it. Clearing it hands the case back to the AI.
        if (updated.Category is not null && (updated.Category != (entity.Category ?? "") || (updated.Subcategory ?? "") != (entity.Subcategory ?? "")))
        {
            var cleared = string.IsNullOrWhiteSpace(updated.Category);
            entity.Category = cleared ? null : updated.Category;
            entity.Subcategory = cleared ? null : updated.Subcategory;
            entity.CategorySetBy = cleared ? null : CaseCategories.SetByUser;
        }
        if (string.Equals(entity.State, "Resolved", StringComparison.OrdinalIgnoreCase) && entity.ResolvedAt is null)
            entity.ResolvedAt = now;
        if (string.Equals(entity.State, "Closed", StringComparison.OrdinalIgnoreCase) && entity.ClosedAt is null)
            entity.ClosedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        AddAuditLog(actor?.Id, actorEmail, "CaseUpdated", "shared", "cases", entity.Id, new { entity.CaseNumber, entity.State, entity.Priority, entity.IsVendorCase }, now);
        await db.SaveChangesAsync(ct);

        if (IsInServiceNow(entity))
        {
            var changed = (await ServiceNowFieldsAsync(entity, ct)).Where(f => before[f.Key] != f.Value).ToDictionary();
            if (changed.Count > 0)
                await RecordServiceNowAsync(entity, "Update", $"samsync:case:{entity.Id:N}:update:{now.UtcTicks}", changed, ct);
        }

        updated.Id = id;
        updated.AccountId = entity.AccountId?.ToString() ?? string.Empty;
        updated.CustomerReference = entity.CustomerReference ?? string.Empty;
        updated.IsActive = entity.IsActive;
        updated.IsVendorCase = entity.IsVendorCase;
        updated.CaseSource = entity.CaseSource;
        updated.ServiceNowId = entity.IsVendorCase ? string.Empty : entity.ServicenowCaseId ?? string.Empty;
        updated.UpdatedOnSn = entity.IsVendorCase || entity.ServicenowUpdatedAt is null
            ? string.Empty
            : entity.ServicenowUpdatedAt.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm");
        updated.LastUpdatedAt = LastActioned(entity);
        updated.ClosedAt = ClosedOn(entity);
        updated.Category = entity.Category;
        updated.Subcategory = entity.Subcategory;
        updated.CategorySetBy = entity.CategorySetBy;
        return updated;
    }

    // A vendor case (e.g. a Flexera case) lives with the vendor, not in ServiceNow
    private static bool IsInServiceNow(SharedCase c) => !c.IsVendorCase && !string.IsNullOrWhiteSpace(c.ServicenowCaseId);

    private async Task<Dictionary<string, string>> ServiceNowFieldsAsync(SharedCase c, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().Where(a => a.Id == c.AccountId).Select(a => a.ServicenowAccountId).FirstOrDefaultAsync(ct);
        var contact = await db.Contacts.AsNoTracking().Where(x => x.Id == c.ContactId).Select(x => x.ServicenowContactId).FirstOrDefaultAsync(ct);
        var user = await db.Users.AsNoTracking().Where(u => u.Id == c.AssignedUserId).Select(u => new { u.ServicenowUserId, u.FullName }).FirstOrDefaultAsync(ct);
        return ServiceNowCaseFields.From(c, account, contact, user is null ? c.ServicenowAssignedToId : user.ServicenowUserId ?? user.FullName);
    }

    /// <summary>
    /// Keeps a ServiceNow request for review as "NotSent" (issue #21): the engine never picks that status up. It needs a ServiceNow
    /// connection from the Admin console (the customer's own first), but not write-back, as nothing is written. Null when there is none.
    /// </summary>
    private async Task<Guid?> RecordServiceNowAsync(SharedCase entity, string operation, string key, Dictionary<string, string> fields, CancellationToken ct)
    {
        if (outboundDispatcher is null) return null;
        var connectionId = await db.PlatformConnections.AsNoTracking()
            .Where(c => c.ArchivedAt == null && c.PlatformType == "ServiceNow"
                        && (c.AccountId == null || (entity.AccountId != null && c.AccountId == entity.AccountId)))
            .OrderByDescending(c => entity.AccountId != null && c.AccountId == entity.AccountId)
            .ThenByDescending(c => c.IsEnabled)
            .ThenBy(c => c.CreatedAt)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(ct);
        if (connectionId is null) return null;

        return await outboundDispatcher.EnqueueAsync(new OutboundSyncJobRequest(
            ConnectionId: connectionId.Value,
            SourceApp: "samsync",
            EntityTable: "shared.cases",
            EntityId: entity.Id,
            Operation: operation,
            ExternalId: entity.ServicenowCaseId,
            IdempotencyKey: key,
            Payload: fields,
            Status: "NotSent"), ct);
    }

    public async Task<ServiceNowPreviewResult> RaiseCaseInServiceNowAsync(string id, CancellationToken ct = default)
    {
        var entity = Guid.TryParse(id, out var caseId)
            ? await db.Cases.FirstOrDefaultAsync(c => c.Id == caseId && c.ArchivedAt == null, ct)
            : null;
        if (entity is null) return new(404);
        if (entity.IsVendorCase) return new(400, "Vendor cases are not raised in ServiceNow.");
        if (IsInServiceNow(entity) || entity.CaseSource == "ServiceNow") return new(400, "This case is already in ServiceNow.");

        var all = await ServiceNowFieldsAsync(entity, ct);
        // A new case takes its state from ServiceNow, and has nothing to close
        all.Remove("state");
        all.Remove("close_notes");
        var fields = all.Where(f => f.Value != "").ToDictionary();

        var jobId = await RecordServiceNowAsync(entity, "Create", $"samsync:case:{entity.Id:N}:create", fields, ct);
        if (jobId is null) return new(409, "Add a ServiceNow connection in the Admin console first.");

        // Raising again shows the case as it is now, not as it was the first time
        var job = await db.OutboundSyncJobs.FirstAsync(j => j.Id == jobId, ct);
        // A case with no group of its own gets the connector's: the first one its cases dataset is filtered to
        string? groupNote = null;
        if (all["assignment_group"] == "")
        {
            var groups = ServiceNowCaseFields.ConfiguredGroups(await db.ConnectionDatasets.AsNoTracking()
                .Where(d => d.ConnectionId == job.ConnectionId && d.DatasetKey == "cases")
                .Select(d => d.FilterConfigJson)
                .FirstOrDefaultAsync(ct));
            if (groups.Count == 0)
            {
                groupNote = "No assignment group is configured on the ServiceNow connector's cases dataset.";
            }
            else
            {
                all["assignment_group"] = fields["assignment_group"] = groups[0];
                groupNote = "Assignment group taken from the ServiceNow connector's case settings."
                    + (groups.Count > 1 ? $" {groups.Count} groups are configured there; the first is used." : "");
            }
        }
        job.PayloadJson = JsonSerializer.Serialize(fields, JsonOptions);
        job.Status = "NotSent";
        await db.SaveChangesAsync(ct);

        // u_customer_ref is the customer's to give, so it isn't reported as missing
        var missing = all.Where(f => f.Value == "" && f.Key != "u_customer_ref").Select(f => f.Key).ToList();
        var codes = await db.ServiceNowCodeMappings.AsNoTracking().ToListAsync(ct);
        var (mapped, unmapped) = ServiceNowCodes.Apply(fields, codes);
        return new(200, Preview: new ServiceNowPreview("NotSent", "Create", mapped, missing, unmapped, groupNote));
    }

    public async Task<bool> DeleteCaseAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var caseId)) return false;
        var entity = await db.Cases.FirstOrDefaultAsync(c => c.Id == caseId && c.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "CaseDeleted", "shared", "cases", entity.Id, new { entity.CaseNumber }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<ServiceNowAccountMapping>> GetMappingsAsync(CancellationToken ct = default)
    {
        // Only ServiceNow accounts: the table also holds other platforms' IDs (such as Snow Atlas tenants), which they need
        // to link their data. One row per account: the sync also keeps the account number (servicenow_acct_number) as a
        // second identifier, so that's hidden and the number shown on the sys_id row instead, as that's what people can check.
        var mappings = await db.AccountIdentifiers.AsNoTracking()
            .Where(m => m.ArchivedAt == null && m.IdentifierType == ServiceNowAccountIdType)
            .ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var numbers = await GetServiceNowAccountNumbersAsync(
            mappings.Select(m => m.IdentifierValue).ToList(), ct);

        return mappings.Select(m => new ServiceNowAccountMapping
        {
            Id = m.Id.ToString(),
            ServiceNowAccountName = m.ExternalName ?? m.IdentifierValue,
            ServiceNowId = numbers.GetValueOrDefault(m.IdentifierValue, m.IdentifierValue),
            MappedAccountId = m.AccountId?.ToString(),
            MappedAccountName = m.AccountId is Guid aid && accounts.TryGetValue(aid, out var an) ? an : null,
            Status = m.MappingStatus,
            FirstSeen = m.FirstSeenAt.ToString("yyyy-MM-dd"),
            LastSeen = m.LastSeenAt.ToString("yyyy-MM-dd")
        }).ToList();
    }

    private const string ServiceNowAccountIdType = "servicenow_account_id";
    private const string ServiceNowAcctNumberType = "servicenow_acct_number";

    /// <summary>ServiceNow account numbers (ACCT...) by sys_id, from the stored ServiceNow account records.</summary>
    private async Task<Dictionary<string, string>> GetServiceNowAccountNumbersAsync(IReadOnlyCollection<string> sysIds, CancellationToken ct)
    {
        var numbers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (sysIds.Count == 0) return numbers;
        var records = await (from r in db.ConnectorRecords.AsNoTracking()
                             join c in db.PlatformConnections.AsNoTracking() on r.ConnectionId equals c.Id
                             where c.PlatformType == "ServiceNow" && r.DatasetKey == "accounts" && sysIds.Contains(r.ExternalId)
                             select new { r.ExternalId, r.PayloadJson }).ToListAsync(ct);
        foreach (var r in records)
        {
            using var doc = JsonDocument.Parse(r.PayloadJson);
            // Polled with sysparm_display_value=all, so a field may be {"value","display_value"}.
            if (!doc.RootElement.TryGetProperty("number", out var n)) continue;
            if (n.ValueKind == JsonValueKind.Object && n.TryGetProperty("value", out var v)) n = v;
            if (n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString())) numbers[r.ExternalId] = n.GetString()!.Trim();
        }
        return numbers;
    }

    public async Task<ServiceNowAccountMapping> CreateMappingAsync(ServiceNowAccountMapping mapping, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(mapping.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Guid? mappedAccountId = Guid.TryParse(mapping.MappedAccountId, out var aid) ? aid : null;
        SharedAccount? account = mappedAccountId.HasValue
            ? await db.Accounts.FirstOrDefaultAsync(a => a.Id == mappedAccountId.Value && a.ArchivedAt == null, ct)
            : null;

        var status = account is not null
            ? "Mapped"
            : (string.Equals(mapping.Status, "Ignored", StringComparison.OrdinalIgnoreCase) ? "Ignored" : "Pending");

        var entity = new SharedAccountIdentifier
        {
            Id = id,
            AccountId = account?.Id,
            IdentifierType = "servicenow_account_id",
            IdentifierValue = mapping.ServiceNowId.Trim(),
            ExternalName = string.IsNullOrWhiteSpace(mapping.ServiceNowAccountName) ? null : mapping.ServiceNowAccountName.Trim(),
            MappingStatus = status,
            FirstSeenAt = now,
            LastSeenAt = now,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        if (account is not null && string.IsNullOrWhiteSpace(account.ServicenowAccountId))
        {
            account.ServicenowAccountId = entity.IdentifierValue;
            account.UpdatedAt = now;
            account.UpdatedByUserId = actor?.Id;
        }

        db.AccountIdentifiers.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "MappingCreated", "shared", "account_identifiers", id, new { entity.IdentifierValue, entity.MappingStatus }, now);
        await db.SaveChangesAsync(ct);

        mapping.Id = id.ToString();
        mapping.MappedAccountId = account?.Id.ToString();
        mapping.MappedAccountName = account?.Name;
        mapping.Status = status;
        mapping.FirstSeen = now.ToString("yyyy-MM-dd");
        mapping.LastSeen = now.ToString("yyyy-MM-dd");
        return mapping;
    }

    public async Task<ServiceNowAccountMapping?> UpdateMappingAsync(string id, ServiceNowAccountMapping updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var mapId)) return null;
        var entity = await db.AccountIdentifiers.FirstOrDefaultAsync(m => m.Id == mapId && m.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        // ServiceNowId is only displayed (for ServiceNow it's the account number, not the sys_id this row is keyed on), so it's never saved.
        if (!string.IsNullOrWhiteSpace(updated.ServiceNowAccountName))
            entity.ExternalName = updated.ServiceNowAccountName.Trim();

        SharedAccount? account = null;
        if (updated.CreateAccount && entity.AccountId is null)
        {
            account = new SharedAccount
            {
                Id = Guid.NewGuid(),
                Name = entity.ExternalName ?? entity.IdentifierValue,
                ServicenowAccountId = entity.IdentifierType == ServiceNowAccountIdType ? entity.IdentifierValue : null,
                IsActive = true,
                CreatedAt = now,
                CreatedByUserId = actor?.Id,
                UpdatedAt = now,
                UpdatedByUserId = actor?.Id
            };
            db.Accounts.Add(account);
            AddAuditLog(actor?.Id, actorEmail, "AccountCreatedFromMapping", "shared", "accounts", account.Id, new { account.Name, entity.IdentifierValue }, now);
            // Save the customer first: the model has no relationships, so EF could otherwise write the mapping before it.
            await db.SaveChangesAsync(ct);
        }
        else if (Guid.TryParse(updated.MappedAccountId, out var aid))
        {
            account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == aid && a.ArchivedAt == null, ct);
        }

        if (account is not null)
        {
            entity.AccountId = account.Id;
            entity.MappingStatus = "Mapped";
            if (string.IsNullOrWhiteSpace(account.ServicenowAccountId))
            {
                account.ServicenowAccountId = entity.IdentifierValue;
                account.UpdatedAt = now;
                account.UpdatedByUserId = actor?.Id;
            }
        }
        else if (string.Equals(updated.Status, "Ignored", StringComparison.OrdinalIgnoreCase))
        {
            entity.AccountId = null;
            entity.MappingStatus = "Ignored";
        }
        else
        {
            entity.AccountId = null;
            entity.MappingStatus = "Pending";
        }

        entity.LastSeenAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        string? acctNumber = null;
        if (entity.IdentifierType == ServiceNowAccountIdType)
        {
            // The hidden account-number identifier follows this row, so the two never point at different customers.
            (await GetServiceNowAccountNumbersAsync([entity.IdentifierValue], ct)).TryGetValue(entity.IdentifierValue, out acctNumber);
            if (acctNumber is not null)
            {
                var aliases = await db.AccountIdentifiers
                    .Where(i => i.IdentifierType == ServiceNowAcctNumberType && i.IdentifierValue == acctNumber && i.ArchivedAt == null)
                    .ToListAsync(ct);
                foreach (var alias in aliases)
                {
                    alias.AccountId = entity.AccountId;
                    alias.MappingStatus = entity.MappingStatus;
                    alias.UpdatedAt = now;
                    alias.UpdatedByUserId = actor?.Id;
                }
            }
        }

        AddAuditLog(actor?.Id, actorEmail, "MappingUpdated", "shared", "account_identifiers", entity.Id, new { entity.IdentifierValue, entity.MappingStatus, entity.AccountId }, now);
        if (account is not null && entity.IdentifierType.StartsWith("servicenow_", StringComparison.Ordinal))
        {
            // Make the ServiceNow sync due now, so this customer's cases and contacts link up within minutes, not the hour.
            var datasets = await (from d in db.ConnectionDatasets
                                  join c in db.PlatformConnections on d.ConnectionId equals c.Id
                                  where c.PlatformType == "ServiceNow"
                                  select d).ToListAsync(ct);
            foreach (var d in datasets) d.LastPolledAt = null;
        }
        await db.SaveChangesAsync(ct);

        return new ServiceNowAccountMapping
        {
            Id = entity.Id.ToString(),
            ServiceNowAccountName = entity.ExternalName ?? entity.IdentifierValue,
            ServiceNowId = acctNumber ?? entity.IdentifierValue,
            MappedAccountId = entity.AccountId?.ToString(),
            MappedAccountName = account?.Name,
            Status = entity.MappingStatus,
            FirstSeen = entity.FirstSeenAt.ToString("yyyy-MM-dd"),
            LastSeen = entity.LastSeenAt.ToString("yyyy-MM-dd")
        };
    }

    public async Task<bool> DeleteMappingAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var mapId)) return false;
        var entity = await db.AccountIdentifiers.FirstOrDefaultAsync(m => m.Id == mapId && m.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "MappingDeleted", "shared", "account_identifiers", entity.Id, new { entity.IdentifierValue }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PageStudioStateDto> GetPageStudioAsync(CancellationToken ct = default)
    {
        var sharedOverrides = await db.SharedPageOverrides.AsNoTracking()
            .Where(o => o.AppKey == "samsync")
            .ToDictionaryAsync(
                o => o.RoutePath,
                o => new PageOverride
                {
                    RoutePath = o.RoutePath,
                    Title = o.Title,
                    Description = o.Description,
                    CustomHtml = o.CustomHtml,
                    UpdatedBy = o.UpdatedBy,
                    UpdatedAt = o.UpdatedAt.ToString("yyyy-MM-dd")
                },
                ct);

        var sharedCustomPages = await db.SharedCustomPages.AsNoTracking()
            .Where(p => p.AppKey == "samsync")
            .OrderBy(p => p.Title)
            .Select(p => new CustomPage
            {
                Slug = p.Slug,
                Title = p.Title,
                Description = p.Description,
                HtmlContent = p.HtmlContent,
                UpdatedBy = p.UpdatedBy,
                UpdatedAt = p.UpdatedAt.ToString("yyyy-MM-dd")
            })
            .ToListAsync(ct);

        if (sharedOverrides.Count > 0 || sharedCustomPages.Count > 0)
        {
            return new PageStudioStateDto(sharedOverrides, sharedCustomPages);
        }

        var overrides = await db.PageOverrides.AsNoTracking()
            .ToDictionaryAsync(
                o => o.RoutePath,
                o => new PageOverride
                {
                    RoutePath = o.RoutePath,
                    Title = o.Title,
                    Description = o.Description,
                    CustomHtml = o.CustomHtml,
                    UpdatedBy = o.UpdatedBy,
                    UpdatedAt = o.UpdatedAt.ToString("yyyy-MM-dd")
                },
                ct);

        var customPages = await db.CustomPages.AsNoTracking()
            .OrderBy(p => p.Title)
            .Select(p => new CustomPage
            {
                Slug = p.Slug,
                Title = p.Title,
                Description = p.Description,
                HtmlContent = p.HtmlContent,
                UpdatedBy = p.UpdatedBy,
                UpdatedAt = p.UpdatedAt.ToString("yyyy-MM-dd")
            })
            .ToListAsync(ct);

        return new PageStudioStateDto(overrides, customPages);
    }

    public async Task<PageOverride> SavePageOverrideAsync(PageOverride pageOverride, string actorEmail, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var routePath = pageOverride.RoutePath.Trim();
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var updatedBy = !string.IsNullOrWhiteSpace(pageOverride.UpdatedBy)
            ? pageOverride.UpdatedBy.Trim()
            : (actor?.FullName ?? actorEmail);

        var entity = await db.PageOverrides.FirstOrDefaultAsync(o => o.RoutePath == routePath, ct);
        if (entity is null)
        {
            entity = new SamPageOverride { RoutePath = routePath };
            db.PageOverrides.Add(entity);
        }

        entity.Title = pageOverride.Title ?? string.Empty;
        entity.Description = pageOverride.Description ?? string.Empty;
        entity.CustomHtml = pageOverride.CustomHtml ?? string.Empty;
        entity.UpdatedBy = updatedBy;
        entity.UpdatedAt = now;

        AddAuditLog(actor?.Id, actorEmail, "PageOverrideSaved", "samsync", "page_overrides", null, new { routePath, updatedBy }, now);
        await db.SaveChangesAsync(ct);

        return new PageOverride
        {
            RoutePath = entity.RoutePath,
            Title = entity.Title,
            Description = entity.Description,
            CustomHtml = entity.CustomHtml,
            UpdatedBy = entity.UpdatedBy,
            UpdatedAt = entity.UpdatedAt.ToString("yyyy-MM-dd")
        };
    }

    public async Task<bool> DeletePageOverrideAsync(string routePath, string actorEmail, CancellationToken ct = default)
    {
        var key = routePath.Trim();
        var entity = await db.PageOverrides.FirstOrDefaultAsync(o => o.RoutePath == key, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        db.PageOverrides.Remove(entity);
        AddAuditLog(actor?.Id, actorEmail, "PageOverrideReset", "samsync", "page_overrides", null, new { routePath = key }, now);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<CustomPage> SaveCustomPageAsync(CustomPage customPage, string actorEmail, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var slug = customPage.Slug.Trim().ToLowerInvariant();
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var updatedBy = !string.IsNullOrWhiteSpace(customPage.UpdatedBy)
            ? customPage.UpdatedBy.Trim()
            : (actor?.FullName ?? actorEmail);

        var entity = await db.CustomPages.FirstOrDefaultAsync(p => p.Slug == slug, ct);
        if (entity is null)
        {
            entity = new SamCustomPage { Slug = slug };
            db.CustomPages.Add(entity);
        }

        entity.Title = customPage.Title.Trim();
        entity.Description = customPage.Description ?? string.Empty;
        entity.HtmlContent = customPage.HtmlContent ?? string.Empty;
        entity.UpdatedBy = updatedBy;
        entity.UpdatedAt = now;

        AddAuditLog(actor?.Id, actorEmail, "CustomPageSaved", "samsync", "custom_pages", null, new { slug, entity.Title, updatedBy }, now);
        await db.SaveChangesAsync(ct);

        return new CustomPage
        {
            Slug = entity.Slug,
            Title = entity.Title,
            Description = entity.Description,
            HtmlContent = entity.HtmlContent,
            UpdatedBy = entity.UpdatedBy,
            UpdatedAt = entity.UpdatedAt.ToString("yyyy-MM-dd")
        };
    }

    public async Task<bool> DeleteCustomPageAsync(string slug, string actorEmail, CancellationToken ct = default)
    {
        var key = slug.Trim().ToLowerInvariant();
        var entity = await db.CustomPages.FirstOrDefaultAsync(p => p.Slug == key, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        db.CustomPages.Remove(entity);
        AddAuditLog(actor?.Id, actorEmail, "CustomPageDeleted", "samsync", "custom_pages", null, new { slug = key }, now);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default)
    {
        return await db.Users.AsNoTracking()
            .Where(u => u.ArchivedAt == null)
            .OrderBy(u => u.FullName)
            .Select(u => new AppUser
            {
                Id = u.Id.ToString(),
                FullName = u.FullName,
                Email = u.Email,
                Role = u.AppRole,
                TeamName = u.TeamName,
                Specialties = u.Specialties,
                ServiceNowId = u.ServicenowUserId,
                IsActive = u.IsActive
            })
            .ToListAsync(ct);
    }

    public async Task<CreateUserResult> CreateUserAsync(
        CreateUserPayload payload,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(payload.FullName))
            throw new ArgumentException("Full name is required.");

        if (string.IsNullOrWhiteSpace(payload.Email) || !payload.Email.Contains('@'))
            throw new ArgumentException("A valid email address is required.");

        var normalizedRole = Roles.All.FirstOrDefault(
            r => string.Equals(r, payload.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalizedRole is null)
            throw new ArgumentException($"Invalid role '{payload.Role}'.");

        string temporaryPassword;
        if (string.IsNullOrWhiteSpace(payload.TemporaryPassword))
        {
            var bytes = RandomNumberGenerator.GetBytes(9);
            temporaryPassword = $"S@mSync-{Convert.ToHexString(bytes)[..12]}";
        }
        else
        {
            temporaryPassword = payload.TemporaryPassword.Trim();
            if (temporaryPassword.Length < 12)
                throw new ArgumentException("Temporary password must be at least 12 characters.");
        }

        var email = payload.Email.Trim();
        var fullName = payload.FullName.Trim();
        var teamName = string.IsNullOrWhiteSpace(payload.TeamName) ? null : payload.TeamName.Trim();
        var specialties = string.IsNullOrWhiteSpace(payload.Specialties) ? null : payload.Specialties.Trim();
        var serviceNowId = string.IsNullOrWhiteSpace(payload.ServiceNowId) ? null : payload.ServiceNowId.Trim();
        var now = DateTimeOffset.UtcNow;

        var existing = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        SharedUser user;
        if (existing is not null)
        {
            if (existing.ArchivedAt == null)
                throw new InvalidOperationException("A user with this email already exists.");

            existing.FullName = fullName;
            existing.Email = email;
            existing.SessionVersion++; // brought back with a new role: nothing from before counts
            existing.AppRole = normalizedRole;
            existing.TeamName = teamName;
            existing.Specialties = specialties;
            existing.ServicenowUserId = serviceNowId;
            existing.IsActive = payload.IsActive;
            existing.ArchivedAt = null;
            existing.UpdatedAt = now;
            user = existing;
        }
        else
        {
            user = new SharedUser
            {
                Id = Guid.NewGuid(),
                FullName = fullName,
                Email = email,
                AppRole = normalizedRole,
                TeamName = teamName,
                Specialties = specialties,
                ServicenowUserId = serviceNowId,
                IsActive = payload.IsActive,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Users.Add(user);
        }

        var passwordHash = PasswordHashing.HashPassword(temporaryPassword);
        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == user.Id, ct);
        if (cred is null)
        {
            db.LocalCredentials.Add(new SharedLocalCredential
            {
                UserId = user.Id,
                PasswordHash = passwordHash,
                MustChangePassword = payload.MustChangePassword,
                FailedAttempts = 0,
                LockedUntil = null,
                PasswordUpdatedAt = now,
                UpdatedAt = now,
            });
        }
        else
        {
            cred.PasswordHash = passwordHash;
            cred.MustChangePassword = payload.MustChangePassword;
            cred.FailedAttempts = 0;
            cred.LockedUntil = null;
            cred.PasswordUpdatedAt = now;
            cred.UpdatedAt = now;
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = "UserCreated",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = user.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                email = user.Email,
                fullName = user.FullName,
                role = user.AppRole,
                teamName = user.TeamName,
                isActive = user.IsActive,
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return new CreateUserResult(
            new AppUser
            {
                Id = user.Id.ToString(),
                FullName = user.FullName,
                Email = user.Email,
                Role = user.AppRole,
                TeamName = user.TeamName,
                Specialties = user.Specialties,
                ServiceNowId = user.ServicenowUserId,
                IsActive = user.IsActive,
            },
            temporaryPassword);
    }

    public async Task<AppUser?> UpdateUserAsync(
        string id,
        UpdateUserPayload payload,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var userId)) return null;

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.ArchivedAt == null, ct);
        if (user is null) return null;

        if (string.IsNullOrWhiteSpace(payload.FullName))
            throw new ArgumentException("Full name is required.");

        if (string.IsNullOrWhiteSpace(payload.Email) || !payload.Email.Contains('@'))
            throw new ArgumentException("A valid email address is required.");

        var normalizedRole = Roles.All.FirstOrDefault(
            r => string.Equals(r, payload.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalizedRole is null)
            throw new ArgumentException($"Invalid role '{payload.Role}'.");

        var email = payload.Email.Trim();
        var duplicateEmail = await db.Users.AsNoTracking()
            .AnyAsync(u => u.Id != user.Id && u.Email == email, ct);
        if (duplicateEmail)
            throw new InvalidOperationException("Another user already uses this email address.");

        if (actorUserId.HasValue && user.Id == actorUserId.Value && !payload.IsActive)
            throw new ArgumentException("You cannot deactivate your own account.");

        if (user.AppRole == Roles.Admin && user.IsActive &&
            (normalizedRole != Roles.Admin || !payload.IsActive))
        {
            var otherActiveAdmins = await db.Users.AsNoTracking()
                .AnyAsync(u => u.Id != user.Id && u.AppRole == Roles.Admin && u.IsActive && u.ArchivedAt == null, ct);
            if (!otherActiveAdmins)
                throw new ArgumentException("Cannot remove or deactivate the last active administrator.");
        }

        var previous = new
        {
            fullName = user.FullName,
            email = user.Email,
            role = user.AppRole,
            teamName = user.TeamName,
            specialties = user.Specialties,
            serviceNowId = user.ServicenowUserId,
            isActive = user.IsActive,
        };

        var now = DateTimeOffset.UtcNow;
        if (user.AppRole != normalizedRole || (user.IsActive && !payload.IsActive)) user.SessionVersion++;
        user.FullName = payload.FullName.Trim();
        user.Email = email;
        user.AppRole = normalizedRole;
        user.TeamName = string.IsNullOrWhiteSpace(payload.TeamName) ? null : payload.TeamName.Trim();
        user.Specialties = string.IsNullOrWhiteSpace(payload.Specialties) ? null : payload.Specialties.Trim();
        user.ServicenowUserId = string.IsNullOrWhiteSpace(payload.ServiceNowId) ? null : payload.ServiceNowId.Trim();
        user.IsActive = payload.IsActive;
        user.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = "UserUpdated",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = user.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                previous,
                updated = new
                {
                    fullName = user.FullName,
                    email = user.Email,
                    role = user.AppRole,
                    teamName = user.TeamName,
                    specialties = user.Specialties,
                    serviceNowId = user.ServicenowUserId,
                    isActive = user.IsActive,
                },
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return new AppUser
        {
            Id = user.Id.ToString(),
            FullName = user.FullName,
            Email = user.Email,
            Role = user.AppRole,
            TeamName = user.TeamName,
            Specialties = user.Specialties,
            ServiceNowId = user.ServicenowUserId,
            IsActive = user.IsActive,
        };
    }

    public async Task<bool> DeleteUserAsync(string id, Guid? actorUserId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var userId)) return false;

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.ArchivedAt == null, ct);
        if (user is null) return false;

        if (actorUserId.HasValue && user.Id == actorUserId.Value)
            throw new ArgumentException("You cannot remove your own account.");

        if (user.AppRole == Roles.Admin && user.IsActive)
        {
            var otherActiveAdmins = await db.Users.AsNoTracking()
                .AnyAsync(u => u.Id != user.Id && u.AppRole == Roles.Admin && u.IsActive && u.ArchivedAt == null, ct);
            if (!otherActiveAdmins)
                throw new ArgumentException("Cannot remove the last active administrator.");
        }

        var now = DateTimeOffset.UtcNow;
        user.IsActive = false;
        user.SessionVersion++;
        user.ArchivedAt = now;
        user.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = "UserRemoved",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = user.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                email = user.Email,
                fullName = user.FullName,
                role = user.AppRole,
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<TimelineNote>> GetNotesAsync(string? entityType, string? entityId, CancellationToken ct = default)
    {
        var query = db.TimelineNotes.AsNoTracking().Where(n => n.ArchivedAt == null);
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(n => n.EntityType == entityType);
        if (Guid.TryParse(entityId, out var eid)) query = query.Where(n => n.EntityId == eid);

        var notes = await query.OrderByDescending(n => n.CreatedAt).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);

        return notes.Select(n =>
        {
            SharedUser? author = n.AuthorUserId is Guid uid && users.TryGetValue(uid, out var u) ? u : null;
            return new TimelineNote
            {
                Id = n.Id.ToString(),
                EntityType = n.EntityType,
                EntityId = n.EntityId.ToString(),
                AuthorName = author?.FullName ?? "SAMSync User",
                AuthorRole = author?.AppRole ?? "ReadOnly",
                Body = n.Body,
                CreatedAt = NoteTime(n.CreatedAt),
                Attachments = DeserializeList<NoteAttachment>(n.AttachmentsJson)
            };
        }).ToList();
    }

    // With the zone, so the browser can show it in the reader's local time.
    private static string NoteTime(DateTimeOffset at)
        => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<TimelineNote> CreateNoteAsync(TimelineNote note, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(note.Id, out var parsed) ? parsed : Guid.NewGuid();
        var entityId = Guid.TryParse(note.EntityId, out var eid) ? eid : Guid.Empty;
        var now = DateTimeOffset.UtcNow;

        db.TimelineNotes.Add(new SharedTimelineNote
        {
            Id = id,
            EntityType = string.IsNullOrWhiteSpace(note.EntityType) ? "Account" : note.EntityType,
            EntityId = entityId,
            AuthorUserId = actor?.Id,
            SourceApp = "samsync",
            Body = note.Body,
            AttachmentsJson = JsonSerializer.Serialize(note.Attachments, JsonOptions),
            CreatedAt = now,
            UpdatedAt = now
        });

        await db.SaveChangesAsync(ct);

        if (string.Equals(note.EntityType, "Case", StringComparison.OrdinalIgnoreCase)
            && await db.Cases.AsNoTracking().FirstOrDefaultAsync(c => c.Id == entityId && c.ArchivedAt == null, ct) is { } linked
            && IsInServiceNow(linked))
        {
            // work_notes, never comments: ServiceNow shows comments to the customer
            await RecordServiceNowAsync(linked, "Update", $"samsync:case:{linked.Id:N}:note:{id:N}",
                new() { ["work_notes"] = $"{actor?.FullName ?? "SAMSync user"} (SAMSync): {note.Body}" }, ct);
        }

        note.Id = id.ToString();
        note.CreatedAt = NoteTime(now);
        // Same author as GetNotesAsync will show on reload.
        note.AuthorName = actor?.FullName ?? "SAMSync User";
        note.AuthorRole = actor?.AppRole ?? "ReadOnly";
        return note;
    }

    public async Task<NoteDeleteResult> DeleteNoteAsync(string id, string actorEmail, bool canDeleteAny, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var noteId)) return NoteDeleteResult.NotFound;
        var note = await db.TimelineNotes.FirstOrDefaultAsync(n => n.Id == noteId && n.ArchivedAt == null, ct);
        if (note is null) return NoteDeleteResult.NotFound;
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        if (!canDeleteAny && (actor is null || note.AuthorUserId != actor.Id)) return NoteDeleteResult.NotAllowed;

        var now = DateTimeOffset.UtcNow;
        note.ArchivedAt = now;
        note.UpdatedAt = now;
        AddAuditLog(actor?.Id, actorEmail, "NoteDeleted", "shared", "timeline_notes", note.Id, new { note.EntityType, note.EntityId, note.AuthorUserId }, now);
        await db.SaveChangesAsync(ct);
        return NoteDeleteResult.Deleted;
    }

    public async Task<IReadOnlyList<AccountActivity>> GetActivitiesAsync(string? accountId, string? followUpDueBy, CancellationToken ct = default)
    {
        var query = LiveActivities();
        if (!string.IsNullOrWhiteSpace(accountId))
        {
            if (!Guid.TryParse(accountId, out var aid)) return [];
            query = query.Where(a => a.AccountId == aid);
        }
        if (DateOnly.TryParse(followUpDueBy, out var due))
            query = query.Where(a => !a.FollowUpDone && a.FollowUpDate != null && a.FollowUpDate <= due);

        var rows = await query.OrderByDescending(a => a.ActivityDate).ThenByDescending(a => a.CreatedAt).ToListAsync(ct);
        return await ToActivityDtosAsync(rows, ct);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetLastTouchAsync(CancellationToken ct = default)
    {
        var latest = await LiveActivities()
            .GroupBy(a => a.AccountId)
            .Select(g => new { g.Key, Date = g.Max(a => a.ActivityDate) })
            .ToListAsync(ct);
        return latest.ToDictionary(x => x.Key.ToString(), x => x.Date.ToString("yyyy-MM-dd"));
    }

    public async Task<AccountActivity?> CreateActivityAsync(AccountActivity activity, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(activity.AccountId, out var accountId)
            || !await db.Accounts.AnyAsync(a => a.Id == accountId && a.ArchivedAt == null, ct)) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var entity = new SamAccountActivity { Id = Guid.NewGuid(), AccountId = accountId, CreatedAt = now, CreatedByUserId = actor?.Id };
        ApplyActivityFields(entity, activity, actor?.Id, now);
        db.AccountActivities.Add(entity);
        AuditActivity(actor?.Id, actorEmail, "ActivityCreated", entity, now);
        await db.SaveChangesAsync(ct);
        return (await ToActivityDtosAsync([entity], ct))[0];
    }

    public async Task<AccountActivity?> GetActivityAsync(string id, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var activityId)) return null;
        var rows = await LiveActivities().Where(a => a.Id == activityId).ToListAsync(ct);
        return (await ToActivityDtosAsync(rows, ct)).FirstOrDefault();
    }

    public async Task<AccountActivity?> UpdateActivityAsync(string id, AccountActivity activity, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var activityId)) return null;
        var entity = await db.AccountActivities.FirstOrDefaultAsync(a => a.Id == activityId && a.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        ApplyActivityFields(entity, activity, actor?.Id, now);
        AuditActivity(actor?.Id, actorEmail, "ActivityUpdated", entity, now);
        await db.SaveChangesAsync(ct);
        return (await ToActivityDtosAsync([entity], ct))[0];
    }

    public async Task<bool> DeleteActivityAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var activityId)) return false;
        var entity = await db.AccountActivities.FirstOrDefaultAsync(a => a.Id == activityId && a.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AuditActivity(actor?.Id, actorEmail, "ActivityDeleted", entity, now);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private IQueryable<SamAccountActivity> LiveActivities()
        => db.AccountActivities.AsNoTracking()
            .Where(a => a.ArchivedAt == null && db.Accounts.Any(x => x.Id == a.AccountId && x.ArchivedAt == null));

    private void AuditActivity(Guid? actorId, string actorEmail, string action, SamAccountActivity a, DateTimeOffset now)
        => AddAuditLog(actorId, actorEmail, action, "samsync", "account_activities", a.Id,
            new { a.AccountId, a.ActivityType, a.ActivityDate, a.Attendees, a.Summary, a.Outcome, a.FollowUpDate, a.FollowUpOwner, a.FollowUpDone }, now);

    private static void ApplyActivityFields(SamAccountActivity entity, AccountActivity src, Guid? actorId, DateTimeOffset now)
    {
        entity.ActivityType = src.Type;
        entity.ActivityDate = DateOnly.ParseExact(src.Date, "yyyy-MM-dd");
        entity.Attendees = src.Attendees?.Trim() ?? string.Empty;
        entity.Summary = src.Summary.Trim();
        entity.Outcome = src.Outcome?.Trim() ?? string.Empty;
        entity.FollowUpDate = DateOnly.TryParse(src.FollowUpDate, out var due) ? due : null;
        entity.FollowUpOwner = NullIfBlank(src.FollowUpOwner);
        entity.FollowUpDone = src.FollowUpDone;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actorId;
    }

    private async Task<List<AccountActivity>> ToActivityDtosAsync(List<SamAccountActivity> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.CreatedByUserId).OfType<Guid>().Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        return rows.Select(r =>
        {
            var author = r.CreatedByUserId is Guid uid ? users.GetValueOrDefault(uid) : null;
            return new AccountActivity
            {
                Id = r.Id.ToString(),
                AccountId = r.AccountId.ToString(),
                Type = r.ActivityType,
                Date = r.ActivityDate.ToString("yyyy-MM-dd"),
                Attendees = r.Attendees,
                Summary = r.Summary,
                Outcome = r.Outcome,
                FollowUpDate = r.FollowUpDate?.ToString("yyyy-MM-dd"),
                FollowUpOwner = r.FollowUpOwner,
                FollowUpDone = r.FollowUpDone,
                AuthorName = author?.FullName ?? "SAMSync User",
                AuthorEmail = author?.Email ?? string.Empty,
            };
        }).ToList();
    }

    public async Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync(
        Guid? recipientUserId,
        bool unreadOnly = false,
        CancellationToken ct = default)
    {
        var query = db.Notifications.AsNoTracking().AsQueryable();
        if (recipientUserId.HasValue)
        {
            query = query.Where(n => n.RecipientUserId == recipientUserId.Value);
        }
        if (unreadOnly)
        {
            query = query.Where(n => !n.IsRead);
        }

        return await query
            .OrderByDescending(n => n.CreatedAt)
            .Take(50)
            .Select(n => new NotificationDto
            {
                Id = n.Id.ToString(),
                SourceApp = n.SourceApp,
                EventType = n.EventType,
                Title = n.Title,
                Message = n.Message,
                DeepLinkUrl = n.DeepLinkUrl,
                IsRead = n.IsRead,
                ReadAt = n.ReadAt.HasValue ? n.ReadAt.Value.ToString("O") : null,
                CreatedAt = n.CreatedAt.ToString("O")
            })
            .ToListAsync(ct);
    }

    public async Task<NotificationSummaryDto> GetNotificationSummaryAsync(
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        var query = db.Notifications.AsNoTracking().AsQueryable();
        if (recipientUserId.HasValue)
        {
            query = query.Where(n => n.RecipientUserId == recipientUserId.Value);
        }

        var total = await query.CountAsync(ct);
        var unread = await query.CountAsync(n => !n.IsRead, ct);
        return new NotificationSummaryDto(unread, total);
    }

    public async Task<bool> MarkNotificationReadAsync(
        string id,
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var nid)) return false;

        var query = db.Notifications.Where(n => n.Id == nid);
        if (recipientUserId.HasValue)
        {
            query = query.Where(n => n.RecipientUserId == recipientUserId.Value);
        }

        var item = await query.FirstOrDefaultAsync(ct);
        if (item is null) return false;

        if (!item.IsRead)
        {
            item.IsRead = true;
            item.ReadAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }

        return true;
    }

    public async Task<int> MarkAllNotificationsReadAsync(
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        if (!recipientUserId.HasValue) return 0;

        var unread = await db.Notifications
            .Where(n => n.RecipientUserId == recipientUserId.Value && !n.IsRead)
            .ToListAsync(ct);

        if (unread.Count == 0) return 0;

        var now = DateTimeOffset.UtcNow;
        foreach (var item in unread)
        {
            item.IsRead = true;
            item.ReadAt = now;
        }

        await db.SaveChangesAsync(ct);
        return unread.Count;
    }

    public async Task<NotificationPreferencesDto> GetNotificationPreferencesAsync(
        Guid? userId,
        CancellationToken ct = default)
    {
        if (!userId.HasValue)
        {
            return new NotificationPreferencesDto();
        }

        var pref = await db.UserPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId.Value, ct);
        if (pref is null)
        {
            return new NotificationPreferencesDto();
        }

        var (inApp, email, teams) = ParseChannelPreferences(pref.ChannelsJson);
        return new NotificationPreferencesDto(inApp, email, teams, pref.IsMorningSummaryEnabled);
    }

    public async Task<NotificationPreferencesDto> UpdateNotificationPreferencesAsync(
        Guid? userId,
        NotificationPreferencesDto preferences,
        CancellationToken ct = default)
    {
        if (!userId.HasValue)
        {
            return preferences;
        }

        var pref = await db.UserPreferences.FirstOrDefaultAsync(p => p.UserId == userId.Value, ct);
        var channelsJson = JsonSerializer.Serialize(new
        {
            inApp = preferences.InApp,
            email = preferences.Email,
            teams = preferences.Teams
        }, JsonOptions);

        if (pref is null)
        {
            pref = new SharedUserPreference
            {
                UserId = userId.Value,
                IsMorningSummaryEnabled = preferences.MorningSummaryEnabled,
                ChannelsJson = channelsJson,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            db.UserPreferences.Add(pref);
        }
        else
        {
            pref.IsMorningSummaryEnabled = preferences.MorningSummaryEnabled;
            pref.ChannelsJson = channelsJson;
            pref.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return preferences;
    }

    public async Task<int> DispatchDirectNotificationsAsync(
        AdminNotificationDispatch dispatch,
        CancellationToken ct = default)
    {
        var activeUsers = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null)
            .ToListAsync(ct);

        IEnumerable<SharedUser> targets = dispatch.Audience.ToLowerInvariant() switch
        {
            "all" => activeUsers,
            "users" when dispatch.RecipientUserIds is { Count: > 0 } =>
                activeUsers.Where(u => dispatch.RecipientUserIds.Contains(u.Id)),
            "roles" when dispatch.RecipientRoles is { Count: > 0 } =>
                activeUsers.Where(u => dispatch.RecipientRoles.Contains(u.AppRole, StringComparer.OrdinalIgnoreCase)),
            _ => []
        };

        var recipients = targets.DistinctBy(u => u.Id).ToList();
        if (recipients.Count == 0)
        {
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        var batchId = Guid.NewGuid().ToString("N");
        var eventType = string.Equals(dispatch.Audience, "all", StringComparison.OrdinalIgnoreCase)
            ? "samsync.admin.announcement"
            : "samsync.admin.direct";
        var logsJson = JsonSerializer.Serialize(new[]
        {
            new { channel = "in_app", status = "Delivered", at = now, sentBy = dispatch.SentByEmail }
        }, JsonOptions);

        foreach (var recipient in recipients)
        {
            db.Notifications.Add(new PlatformNotification
            {
                Id = Guid.NewGuid(),
                RecipientUserId = recipient.Id,
                SourceApp = "samsync",
                EventType = eventType,
                DedupeKey = $"admin-{batchId}-{recipient.Id:N}",
                Title = dispatch.Title,
                Message = dispatch.Message,
                DeepLinkUrl = dispatch.DeepLinkUrl,
                IsRead = false,
                DeliveryLogsJson = logsJson,
                CreatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        return recipients.Count;
    }

    private static (bool InApp, bool Email, bool Teams) ParseChannelPreferences(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (true, false, false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (true, false, false);

            var inApp = doc.RootElement.TryGetProperty("inApp", out var ia) && ia.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? ia.GetBoolean()
                : true;
            var email = doc.RootElement.TryGetProperty("email", out var em) && em.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? em.GetBoolean()
                : false;
            var teams = doc.RootElement.TryGetProperty("teams", out var tm) && tm.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? tm.GetBoolean()
                : false;

            return (inApp, email, teams);
        }
        catch
        {
            return (true, false, false);
        }
    }

    private void AddAuditLog(
        Guid? actorUserId,
        string actorEmail,
        string action,
        string entitySchema,
        string entityTable,
        Guid? entityId,
        object diff,
        DateTimeOffset now)
    {
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = entitySchema,
            EntityTable = entityTable,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail, data = diff }, JsonOptions),
            OccurredAt = now
        });
    }

    private async Task<SharedUser?> FindUserByEmailAsync(string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        return await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
    }

    private static List<T> DeserializeList<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? []; }
        catch { return []; }
    }

    private static T? DeserializeObject<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, JsonOptions); }
        catch { return null; }
    }
}
