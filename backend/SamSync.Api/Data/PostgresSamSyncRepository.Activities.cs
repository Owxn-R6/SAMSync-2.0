using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Account activities (meetings, calls, follow-ups) and last-touch dates.
public sealed partial class PostgresSamSyncRepository
{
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
        entity.CaseId = Guid.TryParse(activity.CaseId, out var caseId) ? caseId : null;
        entity.ConsultancyProjectId = Guid.TryParse(activity.ConsultancyProjectId, out var projectId) ? projectId : null;
        await ApplyActivityFieldsAsync(entity, activity, actor?.Id, now, ct);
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
        await ApplyActivityFieldsAsync(entity, activity, actor?.Id, now, ct);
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

    private async Task ApplyActivityFieldsAsync(SamAccountActivity entity, AccountActivity src, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        entity.ActivityType = src.Type;
        entity.ActivityDate = DateOnly.ParseExact(src.Date, "yyyy-MM-dd");
        entity.Attendees = src.Attendees?.Trim() ?? string.Empty;
        entity.Summary = src.Summary.Trim();
        entity.Outcome = src.Outcome?.Trim() ?? string.Empty;
        entity.FollowUpDate = DateOnly.TryParse(src.FollowUpDate, out var due) ? due : null;
        // Issue #486: the owner is a user, and the name follows them. A name from before that matched nobody stays while it's sent back unchanged
        var ownerId = UserIdOf(src.FollowUpOwnerUserId);
        var keepOldName = ownerId is null && entity.FollowUpOwnerUserId is null && src.FollowUpOwner == entity.FollowUpOwner;
        entity.FollowUpOwner = ownerId is null ? (keepOldName ? entity.FollowUpOwner : null) : NullIfBlank(await UserNameAsync(ownerId, ct));
        entity.FollowUpOwnerUserId = ownerId;
        entity.FollowUpDone = src.FollowUpDone;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actorId;

        // Issue #180: only the account's own current contacts; the saved list replaces the old one
        var wanted = src.ContactIds.Select(id => Guid.TryParse(id, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Distinct().ToList();
        var keep = await db.Contacts.Where(c => wanted.Contains(c.Id) && c.AccountId == entity.AccountId && c.ArchivedAt == null).Select(c => c.Id).ToListAsync(ct);
        db.ActivityContacts.RemoveRange(await db.ActivityContacts.Where(l => l.ActivityId == entity.Id).ToListAsync(ct));
        db.ActivityContacts.AddRange(keep.Select(id => new SamActivityContact { ActivityId = entity.Id, ContactId = id }));
    }

    private async Task<List<AccountActivity>> ToActivityDtosAsync(List<SamAccountActivity> rows, CancellationToken ct)
    {
        var ids = rows.SelectMany(r => new[] { r.CreatedByUserId, r.FollowUpOwnerUserId }).OfType<Guid>().Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.FullName, u.Email }).ToDictionaryAsync(u => u.Id, ct);
        var activityIds = rows.Select(r => r.Id).ToList();
        var links = (await db.ActivityContacts.AsNoTracking().Where(l => activityIds.Contains(l.ActivityId)).ToListAsync(ct))
            .ToLookup(l => l.ActivityId, l => l.ContactId.ToString());
        return rows.Select(r =>
        {
            var author = r.CreatedByUserId is Guid uid ? users.GetValueOrDefault(uid) : null;
            return new AccountActivity
            {
                Id = r.Id.ToString(),
                AccountId = r.AccountId.ToString(),
                CaseId = r.CaseId?.ToString(),
                ConsultancyProjectId = r.ConsultancyProjectId?.ToString(),
                Type = r.ActivityType,
                Date = r.ActivityDate.ToString("yyyy-MM-dd"),
                Attendees = r.Attendees,
                Summary = r.Summary,
                Outcome = r.Outcome,
                FollowUpDate = r.FollowUpDate?.ToString("yyyy-MM-dd"),
                FollowUpOwner = r.FollowUpOwnerUserId is Guid owner && users.TryGetValue(owner, out var o) ? o.FullName : r.FollowUpOwner,
                FollowUpOwnerUserId = r.FollowUpOwnerUserId?.ToString(),
                FollowUpDone = r.FollowUpDone,
                ContactIds = links[r.Id].ToList(),
                AuthorName = author?.FullName ?? "Sync User",
                AuthorEmail = author?.Email ?? string.Empty,
                SourceApp = r.SourceApp,
            };
        }).ToList();
    }
}
