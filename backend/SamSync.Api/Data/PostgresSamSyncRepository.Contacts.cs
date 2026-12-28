using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Account contacts, including main/backup and lead flags.
public sealed partial class PostgresSamSyncRepository
{
    public Task<IReadOnlyList<AccountContact>> GetContactsAsync(CancellationToken ct = default) => ListContactsAsync(db.Contacts, ct);

    public async Task<IReadOnlyList<AccountContact>> GetAccountContactsAsync(string accountId, CancellationToken ct = default)
        => Guid.TryParse(accountId, out var id) ? await ListContactsAsync(db.Contacts.Where(c => c.AccountId == id), ct) : [];

    private async Task<IReadOnlyList<AccountContact>> ListContactsAsync(IQueryable<SharedContact> query, CancellationToken ct)
    {
        var contacts = await query.AsNoTracking()
            .Where(c => c.ArchivedAt == null)
            .OrderBy(c => c.FullName)
            .ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var dtos = contacts.Select(c => ToContactDto(c, now)).ToList();
        // Issue #556: a removed (archived) manager reads as none
        var live = dtos.Select(d => d.Id).ToHashSet();
        foreach (var d in dtos.Where(d => !live.Contains(d.ReportsToContactId))) d.ReportsToContactId = string.Empty;
        await MarkMainAndBackupAsync(contacts, dtos, ct);
        await SetLastSpokeToAsync(dtos, ct);
        return dtos;
    }

    /// <summary>Issue #180: the latest live activity each contact was picked on.</summary>
    private async Task SetLastSpokeToAsync(List<AccountContact> dtos, CancellationToken ct)
    {
        var ids = dtos.Select(d => Guid.Parse(d.Id)).ToList();
        var latest = await db.ActivityContacts.AsNoTracking()
            .Where(l => ids.Contains(l.ContactId))
            .Join(db.AccountActivities.Where(a => a.ArchivedAt == null), l => l.ActivityId, a => a.Id, (l, a) => new { l.ContactId, a.ActivityDate })
            .GroupBy(x => x.ContactId)
            .Select(g => new { g.Key, Date = g.Max(x => x.ActivityDate) })
            .ToDictionaryAsync(x => x.Key, x => x.Date, ct);
        foreach (var d in dtos)
            d.LastSpokeTo = latest.TryGetValue(Guid.Parse(d.Id), out var day) ? day.ToString("yyyy-MM-dd") : string.Empty;
    }

    /// <summary>
    /// Issue #180: archives the contact, never deletes it, so its history and activity links stay. A champion or decision maker removed
    /// here alerts the account's owner on the automation engine's next stakeholder check.
    /// </summary>
    public async Task<bool> RemoveContactAsync(string id, string? reason, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var contactId)) return false;
        var entity = await db.Contacts.FirstOrDefaultAsync(c => c.Id == contactId && c.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        entity.IsLeadContact = false;
        AddAuditLog(actor?.Id, actorEmail, "ContactRemoved", "shared", "contacts", entity.Id,
            new { entity.FullName, entity.AccountId, entity.StakeholderRole, reason = NullIfBlank(reason) }, now);
        await db.SaveChangesAsync(ct);
        return true;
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
        AddAuditLog(actor?.Id, actorEmail, "ContactUpdated", "shared", "contacts", entity.Id, new { entity.FullName, entity.AccountPermission, entity.StakeholderRole, entity.Influence, entity.ReportsToContactId }, now);
        await db.SaveChangesAsync(ct);
        var dto = ToContactDto(entity, now);
        await SetLastSpokeToAsync([dto], ct);
        return new ContactMutationResult(AccountItemMutationStatus.Success, dto);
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
        entity.ReportsToContactId = Guid.TryParse(src.ReportsToContactId, out var manager) ? manager : null;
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
        Influence = c.Influence ?? string.Empty,
        ReportsToContactId = c.ReportsToContactId?.ToString() ?? string.Empty
    };
}
