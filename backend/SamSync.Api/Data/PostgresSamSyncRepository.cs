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

public sealed partial class PostgresSamSyncRepository(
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

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
