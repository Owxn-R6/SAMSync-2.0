using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData;

/// <summary>Issue #150. Set on the "escalations.check" automation rule's conditions; anything missing or below 1 uses the default.</summary>
public sealed record EscalationThresholds(int CaseStaleDays = 14, int HotNoteDays = 14, int EscalateAfterDays = 7)
{
    public static EscalationThresholds Parse(string? conditionsJson)
    {
        var result = new EscalationThresholds();
        if (string.IsNullOrWhiteSpace(conditionsJson)) return result;
        try
        {
            using var doc = JsonDocument.Parse(conditionsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
            int Read(string name, int fallback) =>
                doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
                && v.TryGetInt32(out var days) && days is >= 1 and <= 3650 ? days : fallback;
            return new(
                Read("caseStaleDays", result.CaseStaleDays),
                Read("hotNoteDays", result.HotNoteDays),
                Read("escalateAfterDays", result.EscalateAfterDays));
        }
        catch (JsonException)
        {
            return result;
        }
    }
}

/// <summary>An open case or HOT customer that has gone quiet. Kind is "Case" or "HOT customer".</summary>
public sealed record EscalationItem(
    string Kind, Guid Id, Guid AccountId, string AccountName, string Title, string? Priority, string Source,
    Guid? OwnerUserId, string OwnerName, DateTimeOffset LastUpdate, int IdleDays, string Link,
    DateTimeOffset? OwnerNotifiedAt, DateTimeOffset? EscalatedAt)
{
    public string State => EscalatedAt is not null ? "Escalated to Leads" : OwnerNotifiedAt is not null ? "Owner notified" : "Not yet notified";
}

/// <summary>
/// The one place that decides what has gone quiet, used by the automation engine and the Lead view.
/// What was already sent is read from the audit log: a row older than the item's last update no longer counts,
/// so a fresh update clears the escalation and it can be raised again later.
/// </summary>
public static class Escalations
{
    public const string JobKey = "escalations.check";
    public const string OwnerNotified = "EscalationOwnerNotified";
    public const string LeadNotified = "EscalationLeadNotified";

    public static async Task<IReadOnlyList<EscalationItem>> ReadAsync(
        PlatformDbContext db, EscalationThresholds thresholds, DateTimeOffset now, CancellationToken ct, PlatformDbContext? lookupDb = null)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.RetiredAt == null)
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null)
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var notes = await db.TimelineNotes.AsNoTracking()
            .Where(n => n.ArchivedAt == null)
            .GroupBy(n => n.EntityId)
            .Select(g => new { g.Key, At = g.Max(n => n.CreatedAt) })
            .ToDictionaryAsync(n => n.Key, n => n.At, ct);
        DateTimeOffset Latest(DateTimeOffset since, Guid id) => notes.TryGetValue(id, out var at) && at > since ? at : since;

        var cases = await db.Cases.AsNoTracking()
            .Where(c => c.ArchivedAt == null && c.AccountId != null)
            .Select(c => new
            {
                c.Id, c.AccountId, c.CaseNumber, c.ShortDescription, c.Priority, c.CaseSource, c.State, c.IsActive, c.IsVendorCase,
                c.AssignedUserId, c.ServicenowAssignedToName, c.OpenedAt, c.ServicenowUpdatedAt
            })
            .ToListAsync(ct);

        var found = new List<EscalationItem>();
        void Add(string kind, Guid id, Guid accountId, string title, string? priority, string source,
            Guid? owner, string? ownerName, DateTimeOffset since, int threshold, string link)
        {
            var idle = (int)(now - since).TotalDays;
            if (idle < threshold) return;
            var known = owner is { } o && users.ContainsKey(o);
            found.Add(new(kind, id, accountId, accounts[accountId], title, priority, source,
                known ? owner : null, known ? users[owner!.Value] : ownerName ?? "Unassigned", since, idle, link, null, null));
        }

        // Vendor cases are left out: nothing tells SAMSync when the vendor last replied.
        foreach (var c in cases.Where(c => !c.IsVendorCase && Entities.SharedCase.ActiveFor(c.State, c.IsActive) && accounts.ContainsKey(c.AccountId!.Value)))
        {
            // Not UpdatedAt: every sync moves it
            var since = c.ServicenowUpdatedAt is { } sn && sn > c.OpenedAt ? sn : c.OpenedAt;
            Add("Case", c.Id, c.AccountId!.Value, $"{c.CaseNumber} {c.ShortDescription}".Trim(), c.Priority, c.CaseSource,
                c.AssignedUserId, c.ServicenowAssignedToName, Latest(since, c.Id), thresholds.CaseStaleDays, $"/cases/{c.Id}");
        }

        var hot = await db.AccountProfiles.AsNoTracking().Where(p => p.IsHotCustomer && p.ArchivedAt == null).ToListAsync(ct);
        var spells = await db.HotCustomerPeriods.AsNoTracking().Where(h => h.EndedAt == null).ToListAsync(ct);
        var lookups = await (lookupDb ?? db).LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        foreach (var p in hot.Where(p => accounts.ContainsKey(p.AccountId)))
        {
            var spell = spells.FirstOrDefault(h => h.AccountId == p.AccountId);
            var since = Latest(spell?.StartedAt ?? spell?.CreatedAt ?? p.CreatedAt, p.AccountId);
            foreach (var c in cases.Where(c => c.AccountId == p.AccountId)) since = Latest(since, c.Id);

            var (owner, name) = OwnerOf(p, lookups, users);
            Add("HOT customer", p.AccountId, p.AccountId, "No note on this HOT customer", null, Entities.CaseOrigin.SamSync,
                owner, name, since, thresholds.HotNoteDays, $"/accounts/{p.AccountId}");
        }

        var ids = found.Select(i => (Guid?)i.Id).ToList();
        var sent = await db.AuditLogs.AsNoTracking()
            .Where(a => (a.Action == OwnerNotified || a.Action == LeadNotified) && ids.Contains(a.EntityId))
            .Select(a => new { a.Action, a.EntityId, a.OccurredAt })
            .ToListAsync(ct);
        return found.Select(i =>
        {
            DateTimeOffset? Sent(string action) => sent
                .Where(a => a.Action == action && a.EntityId == i.Id && a.OccurredAt >= i.LastUpdate)
                .Select(a => (DateTimeOffset?)a.OccurredAt).Min();
            return i with { OwnerNotifiedAt = Sent(OwnerNotified), EscalatedAt = Sent(LeadNotified) };
        }).OrderByDescending(i => i.IdleDays).ToList();
    }

    /// <summary>SAM Support owns the customer: the list entry (matched to a user by name), else the older user id.</summary>
    public static (Guid? Id, string? Name) OwnerOf(
        Entities.SamAccountProfile p, IReadOnlyDictionary<Guid, string> lookups, IReadOnlyDictionary<Guid, string> users)
    {
        var name = p.SamSupportLookupId is { } l && lookups.TryGetValue(l, out var n) ? n : null;
        var id = name is null ? p.SamSupportUserId
            : users.Where(u => Plain(u.Value) == Plain(name)).Select(u => (Guid?)u.Key).FirstOrDefault();
        return (id, name);
    }

    // "Sam Lee (Contractor)" in the list is the user "Sam Lee"
    private static string Plain(string name) => name.Split('(')[0].Trim().ToUpperInvariant();
}
