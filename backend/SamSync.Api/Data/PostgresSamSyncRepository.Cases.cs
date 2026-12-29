using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Api.Data;

// Support cases, AI summary requests and ServiceNow requests kept for review (never sent).
public sealed partial class PostgresSamSyncRepository
{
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
        return await ToCaseDtosAsync(query, ct);
    }

    public async Task<SupportCase?> GetCaseAsync(string id, CancellationToken ct = default)
        => Guid.TryParse(id, out var caseId)
            ? (await ToCaseDtosAsync(db.Cases.AsNoTracking().Where(c => c.Id == caseId && c.ArchivedAt == null), ct)).SingleOrDefault()
            : null;

    private async Task<IReadOnlyList<SupportCase>> ToCaseDtosAsync(IQueryable<SharedCase> query, CancellationToken ct)
    {
        var cases = await query
            .OrderByDescending(c => c.OpenedAt)
            .ToListAsync(ct);
        // Look up only the names these cases use, not whole tables.
        var accountIds = cases.Where(c => c.AccountId != null).Select(c => c.AccountId!.Value).Distinct().ToList();
        var contactIds = cases.Where(c => c.ContactId != null).Select(c => c.ContactId!.Value).Distinct().ToList();
        var userIds = cases.Where(c => c.AssignedUserId != null).Select(c => c.AssignedUserId!.Value).Distinct().ToList();
        var caseIds = cases.Select(c => c.Id).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var contacts = await db.Contacts.AsNoTracking().Where(c => contactIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, ct);
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var summaries = await db.CaseSummaries.AsNoTracking().Where(s => caseIds.Contains(s.CaseId)).ToDictionaryAsync(s => s.CaseId, ct);
        var links = (await db.VendorCaseLinks.AsNoTracking()
                .Where(l => caseIds.Contains(l.VendorCaseId) || caseIds.Contains(l.CustomerCaseId))
                .Select(l => new { l.VendorCaseId, l.CustomerCaseId })
                .ToListAsync(ct))
            .SelectMany(l => new[] { (Case: l.VendorCaseId, Other: l.CustomerCaseId), (Case: l.CustomerCaseId, Other: l.VendorCaseId) })
            .ToLookup(l => l.Case, l => l.Other.ToString());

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
            AssignedUserId = c.AssignedUserId?.ToString(),
            IsActive = c.IsActive,
            Priority = c.Priority ?? "P3",
            State = c.State,
            ShortDescription = c.ShortDescription ?? string.Empty,
            Description = c.CaseSource == CaseRules.Internal ? c.Description ?? string.Empty : null,
            ConsultancyProjectId = c.ConsultancyProjectId?.ToString(),
            OpenedAt = c.OpenedAt.ToString("yyyy-MM-dd"),
            IsVendorCase = c.IsVendorCase,
            CaseSource = c.CaseSource,
            RaisedVia = CaseOrigin.Shown(c),
            UpdatedOnSn = c.IsVendorCase || c.ServicenowUpdatedAt is null
                ? string.Empty
                : c.ServicenowUpdatedAt.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm"),
            LastUpdatedAt = LastActioned(c),
            ClosedAt = ClosedOn(c),
            Category = c.Category,
            Subcategory = c.Subcategory,
            CategorySetBy = c.CategorySetBy,
            AiSummary = summaries.TryGetValue(c.Id, out var s) ? ToAiSummary(c, s) : null,
            LinkedCaseIds = links[c.Id].ToList()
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

    public Task<bool> IsAiPausedAsync(CancellationToken ct = default) => AiSpend.IsPausedAsync(db, DateTimeOffset.UtcNow, ct);

    public async Task<SummaryRequestResult> RequestCaseSummaryAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var caseId)) return new(404);
        var c = await db.Cases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId && x.ArchivedAt == null, ct);
        if (c is null) return new(404);
        if (c.CaseSource != "ServiceNow" || c.ServicenowCaseId is null) return new(400, "Only ServiceNow cases can be summarised for now.");
        var mode = await db.AppSettings.AsNoTracking().Where(x => x.Key == AiSummaries.ModeKey).Select(x => x.Value).FirstOrDefaultAsync(ct);
        if (mode is null or "off") return new(409, "AI summaries are switched off.");

        var now = DateTimeOffset.UtcNow;
        if (await AiSpend.IsPausedAsync(db, now, ct)) return new(429, AiSpend.PausedMessage);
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

    public async Task<SummaryRequestResult> SetVendorCaseLinkAsync(string id, string otherId, bool linked, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var a) || !Guid.TryParse(otherId, out var b)) return new(404);
        var pair = await db.Cases.AsNoTracking().Where(c => (c.Id == a || c.Id == b) && c.ArchivedAt == null)
            .Select(c => new { c.Id, c.IsVendorCase, c.CaseNumber, c.VendorCaseRef }).ToListAsync(ct);
        if (a == b || pair.Count != 2) return new(404);
        var vendor = pair.FirstOrDefault(c => c.IsVendorCase);
        var customer = pair.FirstOrDefault(c => !c.IsVendorCase);
        if (vendor is null || customer is null) return new(400, "Link a vendor case to a customer case.");

        var existing = await db.VendorCaseLinks.FirstOrDefaultAsync(l => l.VendorCaseId == vendor.Id && l.CustomerCaseId == customer.Id, ct);
        if (linked == (existing is not null)) return new(200);
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        if (existing is null)
            db.VendorCaseLinks.Add(new SharedVendorCaseLink { VendorCaseId = vendor.Id, CustomerCaseId = customer.Id, CreatedAt = now, CreatedByUserId = actor?.Id });
        else
            db.VendorCaseLinks.Remove(existing);
        AddAuditLog(actor?.Id, actorEmail, linked ? "VendorCaseLinked" : "VendorCaseUnlinked", "shared", "cases", vendor.Id,
            new { vendorCase = vendor.CaseNumber ?? vendor.VendorCaseRef, customerCase = customer.CaseNumber, customerCaseId = customer.Id }, now);
        await db.SaveChangesAsync(ct);
        return new(200);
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
        // A project's case is for the project's customer, by id: names needn't be unique
        Guid? projectId = Guid.TryParse(supportCase.ConsultancyProjectId, out var pid) ? pid : null;
        if (projectId is not null)
            accountId = await db.ConsultancyProjects.Where(x => x.Id == projectId).Select(x => (Guid?)x.AccountId).FirstOrDefaultAsync(ct);

        var assignedUserId = UserIdOf(supportCase.AssignedUserId);

        var caseNumber = string.IsNullOrWhiteSpace(supportCase.CaseNumber)
            ? $"CS-{LondonClock.Today():yyyyMMdd}-{Random.Shared.Next(1000, 9999)}"
            : supportCase.CaseNumber.Trim();
        var state = string.IsNullOrWhiteSpace(supportCase.State) ? "Open" : supportCase.State.Trim();

        var entity = new SharedCase
        {
            Id = id,
            AccountId = accountId,
            ConsultancyProjectId = projectId,
            AssignedUserId = assignedUserId,
            // A case raised in SAMSync. Its ServiceNow ID comes back from the ServiceNow sync, never from the request (CaseRules).
            CaseSource = CaseRules.Internal,
            RaisedVia = CaseOrigin.SamSync,
            CaseNumber = caseNumber,
            IsVendorCase = supportCase.IsVendorCase,
            ServicenowCaseId = null,
            IsActive = SharedCase.ActiveFor(state, supportCase.IsActive),
            Priority = string.IsNullOrWhiteSpace(supportCase.Priority) ? "P3" : supportCase.Priority.Trim(),
            State = state,
            ShortDescription = supportCase.ShortDescription,
            Description = supportCase.Description,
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
        supportCase.AssignedUserId = assignedUserId?.ToString();
        supportCase.AssignedUser = await UserNameAsync(assignedUserId, ct);
        supportCase.CaseSource = entity.CaseSource;
        supportCase.RaisedVia = CaseOrigin.Shown(entity);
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

        entity.AssignedUserId = UserIdOf(updated.AssignedUserId);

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
        if (entity.CaseSource == CaseRules.Internal && updated.Description is not null) entity.Description = updated.Description;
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
        updated.ConsultancyProjectId = entity.ConsultancyProjectId?.ToString();
        updated.Description = entity.CaseSource == CaseRules.Internal ? entity.Description ?? string.Empty : null;
        updated.AssignedUser = entity.AssignedUserId is null ? entity.ServicenowAssignedToName ?? string.Empty : await UserNameAsync(entity.AssignedUserId, ct);
        updated.CustomerReference = entity.CustomerReference ?? string.Empty;
        updated.IsActive = entity.IsActive;
        updated.IsVendorCase = entity.IsVendorCase;
        updated.CaseSource = entity.CaseSource;
        updated.RaisedVia = CaseOrigin.Shown(entity);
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
        var codes = await refDb.ServiceNowCodeMappings.AsNoTracking().ToListAsync(ct);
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
}
