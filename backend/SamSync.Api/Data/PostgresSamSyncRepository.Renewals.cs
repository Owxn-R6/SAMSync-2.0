using SamSyncOrbit.SharedData;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Account renewals and the products each renewal covers.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<AccountRenewal>> GetRenewalsAsync(string? accountId, CancellationToken ct = default)
    {
        var query = db.AccountRenewals.AsNoTracking().Where(r => r.ArchivedAt == null);
        if (Guid.TryParse(accountId, out var aid))
        {
            query = query.Where(r => r.AccountId == aid);
        }

        var renewals = await query.OrderBy(r => r.EndDate).ToListAsync(ct);
        var accountIds = renewals.Select(r => r.AccountId).Distinct().ToList();
        var accountNames = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var renewalIds = renewals.Select(r => r.Id).ToList();
        // A lookup, not a scan per renewal: the data quality page reads every renewal at once (#177).
        var renewalProducts = (await db.RenewalProducts.AsNoTracking().Where(rp => renewalIds.Contains(rp.RenewalId)).ToListAsync(ct)).ToLookup(rp => rp.RenewalId);
        var ownerIds = renewals.Select(r => r.OwnerUserId).OfType<Guid>().Distinct().ToList();
        var userNames = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        // Put-away services too: a customer can still be on one
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, ct);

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
            NoticeServedAt = r.NoticeServedAt is { } served ? NoteTime(served) : string.Empty,
            Note = r.Note ?? string.Empty,
            ApplicableProductIds = renewalProducts[r.Id].Select(rp => rp.AccountProductId.ToString()).ToList(),
            OwnerUserId = r.OwnerUserId?.ToString() ?? string.Empty,
            OwnerName = r.OwnerUserId is Guid o && userNames.TryGetValue(o, out var on) ? on : string.Empty,
            NextAction = r.NextAction ?? string.Empty,
            NextActionDue = r.NextActionDue?.ToString("yyyy-MM-dd") ?? string.Empty,
            Outcome = r.Outcome,
            ServiceId = r.ServiceId?.ToString() ?? string.Empty,
            ToldOn = r.ToldOn?.ToString("yyyy-MM-dd") ?? string.Empty,
            Answer = r.Answer ?? string.Empty,
            AnsweredOn = r.AnsweredOn?.ToString("yyyy-MM-dd") ?? string.Empty,
            RenewalValue = r.RenewalValue,
            FromConnector = r.Source == "connector",
            DecideBy = r.ServiceId is Guid sid && services.TryGetValue(sid, out var bought) ? CalendarScheduleCalculator.DecideBy(r.EndDate, bought)?.ToString("yyyy-MM-dd") ?? string.Empty : string.Empty,
            ProductAllocations = renewalProducts[r.Id].Where(rp => rp.LicenseCount is not null)
                .Select(rp => new RenewalProductAllocation { ProductId = rp.AccountProductId.ToString(), LicenseCount = rp.LicenseCount!.Value }).ToList()
        }).ToList();
    }

    public async Task<IReadOnlyList<ServiceOption>> GetServicesAsync(CancellationToken ct = default)
        => await db.Services.AsNoTracking().Where(s => s.ArchivedAt == null).OrderBy(s => s.Name)
            .Select(s => new ServiceOption(s.Id.ToString(), s.Name, s.IfSilent, s.NoticeAmount, s.NoticeUnit, s.ReviewMonths)).ToListAsync(ct);

    /// <summary>What they bought and what they've said, from the form. ORBIT changes the same columns: KEEP IN STEP with JourneyWork.cs.</summary>
    private static void SetAnswer(SharedAccountRenewal entity, AccountRenewal from, SharedUser? actor)
    {
        entity.ServiceId = Guid.TryParse(from.ServiceId, out var service) ? service : null;
        var told = DateOnly.TryParseExact(from.ToldOn, "yyyy-MM-dd", out var day) ? day : (DateOnly?)null;
        if (told != entity.ToldOn) (entity.ToldOn, entity.ToldByUserId) = (told, told is null ? null : actor?.Id);
        var answer = string.IsNullOrEmpty(from.Answer) ? null : from.Answer;
        if (answer != entity.Answer) (entity.Answer, entity.AnsweredOn) = (answer, answer is null ? null : LondonClock.Today());
    }

    public async Task<AccountRenewal> CreateRenewalAsync(AccountRenewal renewal, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(renewal.Id, out var parsed) ? parsed : Guid.NewGuid();
        // Issue #410: the controller has checked the account; never attach the renewal to some other one.
        var accountId = Guid.Parse(renewal.AccountId);
        var now = DateTimeOffset.UtcNow;

        var entity = new SharedAccountRenewal
        {
            Id = id,
            AccountId = accountId,
            BillingSchedule = renewal.BillingSchedule,
            DealLength = renewal.DealLength,
            StartDate = DateOnly.TryParse(renewal.StartDate, out var sd) ? sd : LondonClock.Today(),
            EndDate = DateOnly.TryParse(renewal.EndDate, out var ed) ? ed : LondonClock.Today().AddYears(1),
            LicenseCount = renewal.LicenseCount,
            IsExpired = renewal.Expired,
            IsNoticeServed = renewal.NoticeServed,
            Note = renewal.Note,
            OwnerUserId = Guid.TryParse(renewal.OwnerUserId, out var owner) ? owner : null,
            NextAction = string.IsNullOrWhiteSpace(renewal.NextAction) ? null : renewal.NextAction.Trim(),
            NextActionDue = DateOnly.TryParseExact(renewal.NextActionDue, "yyyy-MM-dd", out var due) ? due : null,
            Outcome = string.IsNullOrEmpty(renewal.Outcome) ? "Open" : renewal.Outcome,
            RenewalValue = renewal.RenewalValue,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };
        SetAnswer(entity, renewal, actor);

        // EF knows no relationship between the two tables, so the renewal is saved before its product links.
        // A transaction of our own has to run inside the retrying execution strategy, or Npgsql refuses it.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            db.AccountRenewals.Add(entity);
            await db.SaveChangesAsync(ct);
            await SetRenewalProductsAsync(id, renewal, ct, keepExisting: true);
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        });
        renewal.Id = id.ToString();
        renewal.AccountId = accountId.ToString();
        // With any the database carried forward (db/163)
        renewal.ApplicableProductIds = (await db.RenewalProducts.AsNoTracking().Where(rp => rp.RenewalId == id).Select(rp => rp.AccountProductId).ToListAsync(ct))
            .Select(x => x.ToString()).ToList();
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
        var before = new { entity.OwnerUserId, entity.NextAction, entity.NextActionDue, entity.Outcome, entity.ServiceId, entity.ToldOn, entity.Answer, entity.RenewalValue };
        entity.RenewalValue = updated.RenewalValue;
        entity.OwnerUserId = Guid.TryParse(updated.OwnerUserId, out var owner) ? owner : null;
        entity.NextAction = string.IsNullOrWhiteSpace(updated.NextAction) ? null : updated.NextAction.Trim();
        entity.NextActionDue = DateOnly.TryParseExact(updated.NextActionDue, "yyyy-MM-dd", out var due) ? due : null;
        var outcome = string.IsNullOrEmpty(updated.Outcome) ? entity.Outcome : updated.Outcome;
        if (outcome != entity.Outcome) entity.OutcomeAt = now;
        entity.Outcome = outcome;
        SetAnswer(entity, updated, actor);
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        var after = new { entity.OwnerUserId, entity.NextAction, entity.NextActionDue, entity.Outcome, entity.ServiceId, entity.ToldOn, entity.Answer, entity.RenewalValue };
        // Issue #136: ownership, follow-up and outcome changes are audited; #549: and the value.
        if (!before.Equals(after))
            AddAuditLog(actor?.Id, actorEmail, "RenewalFollowUpChanged", "shared", "account_renewals", entity.Id, new { from = before, to = after }, now);
        await SetRenewalProductsAsync(renewalId, updated, ct);

        await db.SaveChangesAsync(ct);
        updated.Id = id;
        updated.Outcome = entity.Outcome;
        updated.AnsweredOn = entity.AnsweredOn?.ToString("yyyy-MM-dd") ?? string.Empty;
        updated.DecideBy = entity.ServiceId is Guid sid && await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid, ct) is { } bought
            ? CalendarScheduleCalculator.DecideBy(entity.EndDate, bought)?.ToString("yyyy-MM-dd") ?? string.Empty : string.Empty;
        updated.OwnerName = entity.OwnerUserId is Guid o
            ? await db.Users.AsNoTracking().Where(u => u.Id == o).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? string.Empty
            : string.Empty;
        return updated;
    }

    /// <summary>Makes the renewal's product links and allocations match what was sent. The caller saves.</summary>
    private async Task SetRenewalProductsAsync(Guid renewalId, AccountRenewal renewal, CancellationToken ct, bool keepExisting = false)
    {
        var allocations = renewal.ProductAllocations.ToDictionary(a => Guid.Parse(a.ProductId), a => a.LicenseCount);
        var wanted = renewal.ApplicableProductIds.Select(Guid.Parse).ToHashSet();
        foreach (var link in await db.RenewalProducts.Where(rp => rp.RenewalId == renewalId).ToListAsync(ct))
        {
            if (wanted.Remove(link.AccountProductId))
                link.LicenseCount = allocations.TryGetValue(link.AccountProductId, out var n) ? n : null;
            else if (!keepExisting)   // on a new renewal, the only links already there are the database's (db/163)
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
}
