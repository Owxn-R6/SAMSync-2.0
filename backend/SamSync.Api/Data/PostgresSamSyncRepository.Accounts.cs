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

        var others = (await db.AccountPlatforms.AsNoTracking().Where(x => accountIds.Contains(x.AccountId) && !x.IsMain)
                .OrderBy(x => x.Platform).ThenBy(x => x.Location)
                .ToListAsync(ct))
            .ToLookup(x => x.AccountId, x => new AccountPlatform(x.Platform, x.Location ?? "", false));

        var lookupIds = profiles.Values
            .SelectMany(p => new[] { p.PlatformLookupId, p.PlatformLocationLookupId, p.SamSupportLookupId, p.IntelAnalystLookupId, p.L3EscalationLookupId })
            .OfType<Guid>().Distinct().ToList();
        var lookups = await refDb.LookupCatalog.AsNoTracking()
            .Where(l => lookupIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);

        var userIds = profiles.Values
            .SelectMany(p => new[] { p.SamSupportUserId, p.IntelAnalystUserId, p.L3EscalationUserId, p.CjtContactUserId })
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
        // Issue #556: a deleted parent reads as none
        var live = accounts.Select(a => a.Id).ToHashSet();

        return accounts.Select(a =>
        {
            profiles.TryGetValue(a.Id, out var p);
            var account = new Account
            {
                Id = a.Id.ToString(),
                Name = a.Name,
                CustomerType = p?.CustomerType ?? "Platform",
                Platform = p?.PlatformLookupId is Guid plId && lookups.TryGetValue(plId, out var pl) ? pl : string.Empty,
                PlatformLocation = p?.PlatformLocationLookupId is Guid locId && lookups.TryGetValue(locId, out var loc) ? loc : string.Empty,
                IsManagedService = p?.IsManagedService ?? false,
                ManagedServiceType = p?.ManagedServiceType,
                SlaPolicyId = p?.SlaPolicyId?.ToString() ?? string.Empty,
                ParentAccountId = a.ParentAccountId is Guid parent && live.Contains(parent) ? parent.ToString() : string.Empty,
                RenewalDate = p?.NextRenewalDate?.ToString("yyyy-MM-dd"),
                DeviceCount = p?.DeviceCount,
                DeviceCountSource = p?.DeviceCount is null ? null : p.DeviceCountSource,
                DeviceCountSetAt = p?.DeviceCount is null ? null : p.DeviceCountSetAt?.ToString("o"),
                ServiceNowId = a.ServicenowAccountId,
                IsHotCustomer = p?.IsHotCustomer ?? false,
                HotEscalationLevel = p?.HotLevelCode,
                HotSince = p?.IsHotCustomer == true && openSpells.TryGetValue(a.Id, out var hs) ? HotCustomerRules.SinceValue(hs.StartedAt) : null,
                HotReason = p?.IsHotCustomer == true && openSpells.TryGetValue(a.Id, out var hr) ? hr.Reason : null,
                SamSupportOwner = PersonName(p?.SamSupportLookupId, p?.SamSupportUserId, lookups, users),
                SamSupportOwnerUserId = p?.SamSupportUserId?.ToString() ?? string.Empty,
                IntelligenceAnalyst = PersonName(p?.IntelAnalystLookupId, p?.IntelAnalystUserId, lookups, users),
                IntelligenceAnalystUserId = p?.IntelAnalystUserId?.ToString() ?? string.Empty,
                L3Escalation = PersonName(p?.L3EscalationLookupId, p?.L3EscalationUserId, lookups, users),
                L3EscalationUserId = p?.L3EscalationUserId?.ToString() ?? string.Empty,
                ItxmSpecialist = p?.ItxmSpecialist ?? string.Empty,
                AccountManager = a.AccountManager ?? string.Empty,
                AccountManagerSetLocallyAt = a.AccountManagerSetLocallyAt?.ToString("o"),
                CjtContact = p?.CjtContactUserId is Guid cjt && users.TryGetValue(cjt, out var cjtName) ? cjtName : null,
                BillingSchedule = a.BillingSchedule ?? string.Empty,
                Vendors = p is not null ? string.Join(", ", DeserializeList<string>(p.IntelVendorsJson)) : string.Empty,
                IsRetired = a.RetiredAt is not null,
                RetiredAt = a.RetiredAt?.ToString("o"),
                RetiredBy = a.RetiredByUserId is Guid rb && users.TryGetValue(rb, out var rbName) ? rbName : null,
                RetiredReason = a.RetiredReason,
                Platforms = [.. others[a.Id]]
            };
            account.Platforms = account.AllPlatforms();
            return account;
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
            ParentAccountId = Guid.TryParse(account.ParentAccountId, out var parentId) ? parentId : null,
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
            ItxmSpecialist = string.IsNullOrWhiteSpace(account.ItxmSpecialist) ? null : account.ItxmSpecialist.Trim(),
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
            DiffJson = JsonSerializer.Serialize(new { account.Name, entity.ParentAccountId }, JsonOptions),
            OccurredAt = now
        });

        // Issue #28: publishing saves, so the change and its outbox event are written together
        await bus.PublishAsync("samsync", "samsync.account.created", new
        {
            accountId = id,
            name = account.Name,
            recipientUserId = actor?.Id,
            // Issue #492: no signed-in user to tell, so the Admins and Leads, asked for by name
            recipientRoles = actor is null ? new[] { "Admin", "Lead" } : null,
            title = "New Customer Created",
            message = $"Customer '{account.Name}' was added in Sync.",
            deepLinkUrl = $"/accounts/{id}"
        }, ct: ct);
        await db.SaveChangesAsync(ct);
        if (account.Platforms is not null)
        {
            await SaveOtherPlatformsAsync(id, account, now, ct);
            await db.SaveChangesAsync(ct);
        }
        account.Platforms = await SavedPlatformsAsync(id, account, ct);

        account.Id = id.ToString();
        account.AccountManager = await SavedAccountManagerAsync(id, ct);
        (account.SamSupportOwnerUserId, account.SamSupportOwner) = await SavedPersonAsync(profile.SamSupportUserId, null, ct);
        (account.IntelligenceAnalystUserId, account.IntelligenceAnalyst) = await SavedPersonAsync(profile.IntelAnalystUserId, null, ct);
        (account.L3EscalationUserId, account.L3Escalation) = await SavedPersonAsync(profile.L3EscalationUserId, null, ct);
        account.ItxmSpecialist = await SavedItxmSpecialistAsync(id, ct);
        account.DeviceCountSource = null;
        account.DeviceCountSetAt = profile.DeviceCountSetAt?.ToString("o");
        return account;
    }

    public async Task<Account?> UpdateAccountAsync(string id, Account updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var accountId)) return null;
        // The profile and the other platforms are two statements (db/161), so they need one transaction
        if (db.Database.IsRelational() && db.Database.CurrentTransaction is null)
        {
            Account? saved = null;
            await InTransactionAsync(async () => (saved = await UpdateAccountAsync(id, updated, actorEmail, ct)) is not null, ct);
            return saved;
        }
        var entity = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        entity.Name = updated.Name;
        entity.ServicenowAccountId = updated.ServiceNowId;
        // A hand edit wins over ServiceNow from now on (owner decision, 22 Dec; see ConnectorUpsertPipeline)
        // Only a different name counts: db/099 stores case and spacing variants as the listed spelling anyway
        if (AccountFieldOptions.AccountManagerKey(entity.AccountManager) != AccountFieldOptions.AccountManagerKey(updated.AccountManager))
            entity.AccountManagerSetLocallyAt = now;
        entity.AccountManager = updated.AccountManager;
        entity.BillingSchedule = updated.BillingSchedule;
        var parent = Guid.TryParse(updated.ParentAccountId, out var parentId) ? parentId : (Guid?)null;
        if (parent != entity.ParentAccountId)
        {
            AddAuditLog(actor?.Id, actorEmail, "AccountParentChanged", "shared", "accounts", accountId, new { from = entity.ParentAccountId, to = parent }, now);
            entity.ParentAccountId = parent;
        }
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
        var platformsBefore = await SavedPlatformsAsync(accountId, new Account
        {
            Platform = await LookupNameAsync(profile.PlatformLookupId, ct), PlatformLocation = await LookupNameAsync(profile.PlatformLocationLookupId, ct)
        }, ct);
        profile.PlatformLookupId = await ResolveLookupIdAsync(PlatformCategory, updated.Platform, now, ct);
        profile.PlatformLocationLookupId = await ResolveLookupIdAsync(PlatformLocationCategory, updated.PlatformLocation, now, ct);
        if (SetsPerson(updated.SamSupportOwnerUserId, updated.SamSupportOwner, out var sam)) (profile.SamSupportUserId, profile.SamSupportLookupId) = (sam, null);
        if (SetsPerson(updated.IntelligenceAnalystUserId, updated.IntelligenceAnalyst, out var intel)) (profile.IntelAnalystUserId, profile.IntelAnalystLookupId) = (intel, null);
        if (SetsPerson(updated.L3EscalationUserId, updated.L3Escalation, out var l3)) (profile.L3EscalationUserId, profile.L3EscalationLookupId) = (l3, null);
        // Only a different name is written, and it replaces the old user / list columns db/108 copied it from
        if (AccountFieldOptions.AccountManagerKey(profile.ItxmSpecialist) != AccountFieldOptions.AccountManagerKey(updated.ItxmSpecialist))
            (profile.ItxmSpecialist, profile.ItxmSpecialistUserId, profile.ItxmSpecialistLookupId) = (string.IsNullOrWhiteSpace(updated.ItxmSpecialist) ? null : updated.ItxmSpecialist.Trim(), null, null);
        profile.IntelVendorsJson = JsonSerializer.Serialize(
            (updated.Vendors ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            JsonOptions);
        profile.IsManagedService = updated.IsManagedService;
        profile.ManagedServiceType = updated.ManagedServiceType;
        profile.SlaPolicyId = Guid.TryParse(updated.SlaPolicyId, out var sla) ? sla : null;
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
        if (updated.Platforms is not null) await SaveOtherPlatformsAsync(accountId, updated, now, ct);
        await db.SaveChangesAsync(ct);
        updated.Platforms = await SavedPlatformsAsync(accountId, updated, ct);
        if (!updated.Platforms.SameAs(platformsBefore))
        {
            AddAuditLog(actor?.Id, actorEmail, "AccountPlatformsChanged", "shared", "accounts", accountId, new { from = platformsBefore, to = updated.Platforms }, now);
            await db.SaveChangesAsync(ct);
        }
        updated.Id = id;
        updated.ParentAccountId = entity.ParentAccountId?.ToString() ?? string.Empty;
        updated.AccountManager = await SavedAccountManagerAsync(accountId, ct);
        (updated.SamSupportOwnerUserId, updated.SamSupportOwner) = await SavedPersonAsync(profile.SamSupportUserId, updated.SamSupportOwner, ct);
        (updated.IntelligenceAnalystUserId, updated.IntelligenceAnalyst) = await SavedPersonAsync(profile.IntelAnalystUserId, updated.IntelligenceAnalyst, ct);
        (updated.L3EscalationUserId, updated.L3Escalation) = await SavedPersonAsync(profile.L3EscalationUserId, updated.L3Escalation, ct);
        updated.ItxmSpecialist = await SavedItxmSpecialistAsync(accountId, ct);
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
            account.HotSince = HotCustomerRules.SinceValue(open.StartedAt);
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

    // What db/099's trigger stored (tidied, in the listed spelling), so the page shows that rather than what was typed
    private async Task<string> SavedAccountManagerAsync(Guid accountId, CancellationToken ct)
        => await db.Accounts.AsNoTracking().Where(a => a.Id == accountId).Select(a => a.AccountManager).FirstOrDefaultAsync(ct) ?? string.Empty;

    public async Task<IReadOnlyList<string>> GetAccountManagersAsync(CancellationToken ct = default)
        => await db.Database.SqlQuery<string>($"SELECT name AS \"Value\" FROM shared.account_managers ORDER BY name_key").ToListAsync(ct);

    // What db/108's trigger stored (tidied, in the listed spelling)
    private async Task<string> SavedItxmSpecialistAsync(Guid accountId, CancellationToken ct)
        => await db.AccountProfiles.AsNoTracking().Where(p => p.AccountId == accountId).Select(p => p.ItxmSpecialist).FirstOrDefaultAsync(ct) ?? string.Empty;

    public async Task<IReadOnlyList<string>> GetItxmSpecialistsAsync(CancellationToken ct = default)
        => await db.Database.SqlQuery<string>($"SELECT name AS \"Value\" FROM samsync.itxm_specialists ORDER BY name_key").ToListAsync(ct);

    public Task<IReadOnlyList<HotCustomerPeriod>> GetHotHistoryAsync(CancellationToken ct = default) => ListHotHistoryAsync(db.HotCustomerPeriods, ct);

    public async Task<IReadOnlyList<HotCustomerPeriod>> GetAccountHotHistoryAsync(string accountId, CancellationToken ct = default)
        => Guid.TryParse(accountId, out var id) ? await ListHotHistoryAsync(db.HotCustomerPeriods.Where(h => h.AccountId == id), ct) : [];

    private async Task<IReadOnlyList<HotCustomerPeriod>> ListHotHistoryAsync(IQueryable<SamHotCustomerPeriod> query, CancellationToken ct)
    {
        var periods = await query.AsNoTracking().ToListAsync(ct);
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
        var account = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == id && a.ArchivedAt == null)
            .Select(a => new { a.IsActive, a.IsLapsed, a.RetiredAt })
            .FirstOrDefaultAsync(ct);
        if (account is null) return null;
        var indicators = await OrbitIndicatorReader.ReadAsync(db.Database.GetDbConnection(), id, ct);
        if (indicators.Status != OrbitIndicatorReader.Unavailable && account.IsActive && !account.IsLapsed && account.RetiredAt is null)
        {
            indicators.CustomerJourneyStage = await ComputeJourneyStageAsync(id, indicators.TechnicalHealth is not null, ct);
        }
        return indicators;
    }

    private async Task<OrbitCustomerJourneyStage?> ComputeJourneyStageAsync(Guid accountId, bool hasHealth, CancellationToken ct)
    {
        try
        {
            var todayUk = CustomerJourneyStage.UkToday(DateTimeOffset.UtcNow);
            var cutoff = todayUk.AddDays(-CustomerJourneyStage.RenewingDays);

            var projects = (await db.ConsultancyProjects.AsNoTracking()
                    .Where(p => p.AccountId == accountId && p.ArchivedAt == null)
                    .OrderByDescending(p => p.CreatedAt)
                    .Select(p => new { p.StatusCode, p.WorkTypeCode, p.CompletedAt })
                    .ToListAsync(ct))
                .Select(p => new CustomerJourneyStage.ProjectInput(
                    p.StatusCode,
                    p.WorkTypeCode,
                    p.CompletedAt is { } done ? CustomerJourneyStage.UkDate(done) : null))
                .ToList();

            var renewals = await db.AccountRenewals.AsNoTracking()
                .Where(r => r.AccountId == accountId && r.ArchivedAt == null && !r.IsExpired && r.EndDate >= cutoff)
                .OrderBy(r => r.EndDate).ThenBy(r => r.Id)
                .Take(12)
                .Select(r => new { r.Id, r.EndDate, r.ServiceId, r.ToldOn, r.Answer })
                .ToListAsync(ct);

            var serviceIds = renewals.Select(r => r.ServiceId).OfType<Guid>().Distinct().ToList();
            var services = serviceIds.Count == 0
                ? []
                : await db.Services.AsNoTracking()
                    .Where(s => s.ArchivedAt == null && serviceIds.Contains(s.Id))
                    .ToDictionaryAsync(s => s.Id, ct);

            var deals = renewals.Select(r =>
            {
                var svc = r.ServiceId is Guid sid && services.TryGetValue(sid, out var found) ? found : null;
                return new CustomerJourneyStage.DealInput(
                    r.Id.ToString(),
                    r.EndDate,
                    svc?.Id.ToString(),
                    svc?.IfSilent,
                    svc is null ? null : CustomerJourneyStage.DecideBy(r.EndDate, svc.NoticeAmount, svc.NoticeUnit),
                    r.ToldOn,
                    r.Answer);
            }).ToList();

            var accountRenewal = await db.AccountProfiles.AsNoTracking()
                .Where(p => p.AccountId == accountId)
                .Select(p => p.NextRenewalDate)
                .FirstOrDefaultAsync(ct);

            return CustomerJourneyStage.Compute(hasHealth, projects, deals, accountRenewal, todayUk);
        }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e))
        {
            return null;
        }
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
                .Where(c => c.ArchivedAt == null && c.AccountId == id && c.PlatformType == "SnowAtlas")
                .ToListAsync(ct);
            await using var orbit = OrbitDbContext.On(db);
            var latest = await orbit.PlatformChecks.AsNoTracking()
                .Where(c => c.AccountId == id && c.SourcePlatform == "SnowAtlas")
                .OrderByDescending(c => c.CheckedAt)
                .FirstOrDefaultAsync(ct);
            return SnowAtlasReader.Build(connections, latest, await LicencePositionsAsync(id, ct));
        }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e))
        {
            return new SnowAtlasSummary { Status = SnowAtlasReader.Unavailable };
        }
    }

    public async Task<SnowSlmSummary?> GetSnowSlmAsync(string accountId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(accountId, out var id)) return null;
        if (!await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == id && a.ArchivedAt == null, ct)) return null;
        try
        {
            var connections = await db.PlatformConnections.AsNoTracking()
                .Where(c => c.ArchivedAt == null && c.PlatformType == "SnowSLM" && (c.AccountId == id || c.IsSpeShared))
                .ToListAsync(ct);
            await using var orbit = OrbitDbContext.On(db);
            var latest = await orbit.PlatformChecks.AsNoTracking()
                .Where(c => c.AccountId == id && c.SourcePlatform == "SnowSLM")
                .OrderByDescending(c => c.CheckedAt)
                .FirstOrDefaultAsync(ct);
            // Only show a shared SPE connection as "no-reading" when there's an account-specific check or direct link
            var ownConnections = connections.Where(c => c.AccountId == id || (latest is not null && c.Id == latest.ConnectionId)).ToList();
            return SnowSlmReader.Build(ownConnections, latest);
        }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e))
        {
            return new SnowSlmSummary { Status = SnowSlmReader.Unavailable };
        }
    }

    // Issue #548: the last LicenceDays days of licence positions. Empty, not a failure, until db/128 has been run
    private async Task<List<SharedLicencePosition>> LicencePositionsAsync(Guid id, CancellationToken ct)
    {
        var from = LondonClock.Today().AddDays(-SnowAtlasReader.LicenceDays);
        try
        {
            return await db.LicencePositions.AsNoTracking().Where(p => p.AccountId == id && p.SnapshotDate >= from).ToListAsync(ct);
        }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e))
        {
            return [];
        }
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetOptionListsAsync(CancellationToken ct = default)
        => OptionLists.OfferedAsync(refDb, ct);

    private Task SaveOtherPlatformsAsync(Guid accountId, Account account, DateTimeOffset now, CancellationToken ct) =>
        AccountPlatformRows.SetExtrasAsync(db, accountId, account.AllPlatforms().Where(p => !p.IsMain).Select(p => (p.Platform, p.Location ?? "")).ToList(), now, ct);

    /// <summary>The main platform from <paramref name="main"/>'s two fields, then the saved others.</summary>
    private async Task<List<AccountPlatform>> SavedPlatformsAsync(Guid accountId, Account main, CancellationToken ct)
    {
        var others = await db.AccountPlatforms.AsNoTracking().Where(x => x.AccountId == accountId && !x.IsMain)
            .OrderBy(x => x.Platform).ThenBy(x => x.Location).ToListAsync(ct);
        return new Account
        {
            Platform = main.Platform, PlatformLocation = main.PlatformLocation,
            Platforms = others.Select(x => new AccountPlatform(x.Platform, x.Location ?? "", false)).ToList()
        }.AllPlatforms();
    }

    private async Task<string> LookupNameAsync(Guid? id, CancellationToken ct) =>
        id is null ? "" : await refDb.LookupCatalog.AsNoTracking().Where(l => l.Id == id).Select(l => l.DisplayName).FirstOrDefaultAsync(ct) ?? "";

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
