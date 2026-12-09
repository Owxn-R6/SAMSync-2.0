using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Api.Data;

public sealed class PostgresSamSyncRepository(PlatformDbContext db, IMessageBus bus) : ISamSyncRepository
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
                SamSupportOwner = p?.SamSupportUserId is Guid ssId && users.TryGetValue(ssId, out var ss) ? ss : string.Empty,
                IntelligenceAnalyst = p?.IntelAnalystUserId is Guid iaId && users.TryGetValue(iaId, out var ia) ? ia : string.Empty,
                ItxmSpecialist = p?.ItxmSpecialistUserId is Guid ixId && users.TryGetValue(ixId, out var ix) ? ix : string.Empty,
                AccountManager = a.AccountManager ?? string.Empty,
                BillingSchedule = a.BillingSchedule ?? string.Empty,
                Vendors = p is not null ? string.Join(", ", DeserializeList<string>(p.IntelVendorsJson)) : string.Empty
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

        var profile = new SamAccountProfile
        {
            AccountId = id,
            CustomerType = string.IsNullOrWhiteSpace(account.CustomerType) ? "Platform" : account.CustomerType,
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

        db.Accounts.Add(entity);
        db.AccountProfiles.Add(profile);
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

        await db.SaveChangesAsync(ct);
        await bus.PublishAsync("samsync", "samsync.account.created", new
        {
            accountId = id,
            name = account.Name,
            recipientUserId = actor?.Id,
            title = "New Account Created",
            message = $"Account '{account.Name}' was added in SAMSync 2.0.",
            deepLinkUrl = $"/accounts/{id}"
        }, ct: ct);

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
        if (profile is not null)
        {
            profile.CustomerType = string.IsNullOrWhiteSpace(updated.CustomerType) ? profile.CustomerType : updated.CustomerType;
            profile.IsManagedService = updated.IsManagedService;
            profile.ManagedServiceType = updated.ManagedServiceType;
            profile.IsHotCustomer = updated.IsHotCustomer;
            profile.HotLevelCode = updated.HotEscalationLevel;
            profile.DeviceCount = updated.DeviceCount;
            profile.NextRenewalDate = DateOnly.TryParse(updated.RenewalDate, out var rd) ? rd : profile.NextRenewalDate;
            profile.UpdatedAt = now;
            profile.UpdatedByUserId = actor?.Id;
        }

        await db.SaveChangesAsync(ct);
        updated.Id = id;
        return updated;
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
            ApplicableProductIds = renewalProducts.Where(rp => rp.RenewalId == r.Id).Select(rp => rp.AccountProductId.ToString()).ToList()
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
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        db.AccountRenewals.Add(entity);
        await db.SaveChangesAsync(ct);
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
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        entity.UpdatedByUserId = actor?.Id;

        await db.SaveChangesAsync(ct);
        updated.Id = id;
        return updated;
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
        await db.SaveChangesAsync(ct);
        await bus.PublishAsync("samsync", "samsync.consultancy.project_created", new
        {
            projectId = id,
            projectName = project.ProjectName,
            recipientUserId = actor?.Id,
            title = "Consultancy Project Created",
            message = $"Project '{project.ProjectName}' was created.",
            deepLinkUrl = $"/consultancy/{id}"
        }, ct: ct);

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

    public async Task<IReadOnlyList<SamDocument>> GetDocumentsAsync(CancellationToken ct = default)
    {
        var docs = await db.Documents.AsNoTracking().Where(d => d.ArchivedAt == null).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var projects = await db.ConsultancyProjects.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.ProjectName, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return docs.Select(d => new SamDocument
        {
            Id = d.Id.ToString(),
            DocumentName = d.DocumentName,
            AccountId = d.AccountId.ToString(),
            AccountName = accounts.TryGetValue(d.AccountId, out var an) ? an : string.Empty,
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
            Sections = DeserializeObject<DocumentSections>(d.SectionFlagsJson) ?? new DocumentSections()
        }).ToList();
    }

    public async Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default)
    {
        var servers = await db.MasterServers.AsNoTracking().Where(s => s.ArchivedAt == null).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        return servers.Select(s => new MasterServer
        {
            Id = s.Id.ToString(),
            ServerName = s.ServerName,
            AccountName = s.AccountId is Guid aid && accounts.TryGetValue(aid, out var an) ? an : string.Empty,
            Owner = s.ServerOwner,
            Purpose = s.ServerPurpose,
            ApplicationVersion = s.AppVersion ?? string.Empty,
            OperatingSystem = s.OperatingSystem ?? string.Empty,
            CpuSpec = s.CpuSpec ?? string.Empty,
            RamGb = s.RamGb,
            BackupMethod = s.BackupMethod ?? string.Empty,
            HardwareSpecStatus = s.HwSpecRag,
            ApplicationVersionStatus = s.AppVersionRag,
            CpuUsagePercent = (int)Math.Round(s.LatestCpuUsagePct ?? 0),
            RamUsageGb = (double)(s.LatestRamUsageGb ?? 0),
            Drives = DeserializeList<ServerDrive>(s.DrivesJson),
            Services = DeserializeList<ServerService>(s.ServicesJson),
            Automations = DeserializeList<ServerAutomation>(s.AutomationsJson)
        }).ToList();
    }

    public async Task<IReadOnlyList<SupportCase>> GetCasesAsync(CancellationToken ct = default)
    {
        var cases = await db.Cases.AsNoTracking()
            .Where(c => c.ArchivedAt == null)
            .OrderByDescending(c => c.OpenedAt)
            .ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var contacts = await db.Contacts.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.FullName, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return cases.Select(c => new SupportCase
        {
            Id = c.Id.ToString(),
            CaseNumber = c.CaseNumber ?? c.VendorCaseRef ?? string.Empty,
            ServiceNowId = c.ServicenowCaseId ?? string.Empty,
            AccountName = c.AccountId is Guid aid && accounts.TryGetValue(aid, out var an) ? an : string.Empty,
            ContactName = c.ContactId is Guid cid && contacts.TryGetValue(cid, out var cn) ? cn : string.Empty,
            AssignedUser = c.AssignedUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : string.Empty,
            IsActive = c.IsActive,
            Priority = c.Priority ?? "P3",
            State = c.State,
            ShortDescription = c.ShortDescription ?? string.Empty,
            OpenedAt = c.OpenedAt.ToString("yyyy-MM-dd")
        }).ToList();
    }

    public async Task<IReadOnlyList<ServiceNowAccountMapping>> GetMappingsAsync(CancellationToken ct = default)
    {
        var mappings = await db.AccountIdentifiers.AsNoTracking()
            .Where(m => m.ArchivedAt == null)
            .ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        return mappings.Select(m => new ServiceNowAccountMapping
        {
            Id = m.Id.ToString(),
            ServiceNowAccountName = m.ExternalName ?? m.IdentifierValue,
            ServiceNowId = m.IdentifierValue,
            MappedAccountId = m.AccountId?.ToString(),
            MappedAccountName = m.AccountId is Guid aid && accounts.TryGetValue(aid, out var an) ? an : null,
            Status = m.MappingStatus,
            FirstSeen = m.FirstSeenAt.ToString("yyyy-MM-dd"),
            LastSeen = m.LastSeenAt.ToString("yyyy-MM-dd")
        }).ToList();
    }

    public async Task<IReadOnlyList<BugReport>> GetBugsAsync(CancellationToken ct = default)
    {
        var items = await db.FeedbackItems.AsNoTracking()
            .Where(f => f.ItemType == "Bug" && f.ArchivedAt == null)
            .OrderByDescending(f => f.CreatedAt)
            .ToListAsync(ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return items.Select(f => new BugReport
        {
            Id = f.Id.ToString(),
            Title = f.Title,
            Description = f.Description,
            Repeatable = f.IsRepeatable,
            Severity = f.SeverityOrPriority,
            CreatedBy = f.CreatedByUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : "System",
            CreatedOn = f.CreatedAt.ToString("yyyy-MM-dd")
        }).ToList();
    }

    public async Task<BugReport> CreateBugAsync(BugReport bug, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(bug.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        db.FeedbackItems.Add(new SamFeedbackItem
        {
            Id = id,
            ItemType = "Bug",
            Title = bug.Title,
            Description = bug.Description,
            IsRepeatable = bug.Repeatable,
            SeverityOrPriority = string.IsNullOrWhiteSpace(bug.Severity) ? "Medium" : bug.Severity,
            CreatedByUserId = actor?.Id,
            CreatedAt = now,
            UpdatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await bus.PublishAsync("samsync", "samsync.feedback.bug_logged", new
        {
            bugId = id,
            title = $"Bug Logged: {bug.Title}",
            message = bug.Description,
            recipientUserId = actor?.Id,
            deepLinkUrl = "/bugs-features"
        }, ct: ct);

        bug.Id = id.ToString();
        bug.CreatedOn = now.ToString("yyyy-MM-dd");
        return bug;
    }

    public async Task<IReadOnlyList<FeatureRequest>> GetFeaturesAsync(CancellationToken ct = default)
    {
        var items = await db.FeedbackItems.AsNoTracking()
            .Where(f => f.ItemType == "Feature" && f.ArchivedAt == null)
            .OrderByDescending(f => f.CreatedAt)
            .ToListAsync(ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return items.Select(f => new FeatureRequest
        {
            Id = f.Id.ToString(),
            Title = f.Title,
            Description = f.Description,
            Priority = f.SeverityOrPriority,
            RequestedBy = f.CreatedByUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : "System",
            CreatedOn = f.CreatedAt.ToString("yyyy-MM-dd")
        }).ToList();
    }

    public async Task<FeatureRequest> CreateFeatureAsync(FeatureRequest feature, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(feature.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        db.FeedbackItems.Add(new SamFeedbackItem
        {
            Id = id,
            ItemType = "Feature",
            Title = feature.Title,
            Description = feature.Description,
            IsRepeatable = false,
            SeverityOrPriority = string.IsNullOrWhiteSpace(feature.Priority) ? "Medium" : feature.Priority,
            CreatedByUserId = actor?.Id,
            CreatedAt = now,
            UpdatedAt = now
        });

        await db.SaveChangesAsync(ct);
        await bus.PublishAsync("samsync", "samsync.feedback.feature_logged", new
        {
            featureId = id,
            title = $"Feature Requested: {feature.Title}",
            message = feature.Description,
            recipientUserId = actor?.Id,
            deepLinkUrl = "/bugs-features"
        }, ct: ct);

        feature.Id = id.ToString();
        feature.CreatedOn = now.ToString("yyyy-MM-dd");
        return feature;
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
                CreatedAt = n.CreatedAt.ToString("yyyy-MM-dd HH:mm"),
                Attachments = DeserializeList<NoteAttachment>(n.AttachmentsJson)
            };
        }).ToList();
    }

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
        note.Id = id.ToString();
        note.CreatedAt = now.ToString("yyyy-MM-dd HH:mm");
        return note;
    }

    public async Task<bool> DeleteNoteAsync(string id, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var noteId)) return false;
        var note = await db.TimelineNotes.FirstOrDefaultAsync(n => n.Id == noteId && n.ArchivedAt == null, ct);
        if (note is null) return false;
        note.ArchivedAt = DateTimeOffset.UtcNow;
        note.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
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
