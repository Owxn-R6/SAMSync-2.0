using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #150. Set on the "escalations.check" automation rule's conditions; a missing or out-of-range value uses the default.
/// Hours are working hours (<see cref="WorkingTime"/>). AutomatedUsers are ServiceNow user names whose journal entries are
/// not a response; the connection's own sign-in user is always added.
/// </summary>
public sealed record EscalationThresholds(
    double P1Hours = 4, double P2Hours = WorkingTime.HoursPerDay, double P3Hours = 3 * WorkingTime.HoursPerDay, double P4Hours = 3 * WorkingTime.HoursPerDay)
{
    public static readonly string[] DefaultAutomatedUsers = ["system", "guest"];

    public string[] AutomatedUsers { get; init; } = DefaultAutomatedUsers;

    /// <summary>The case's limit; a HOT customer's cases get half.</summary>
    public double HoursFor(string? priority, bool hot)
    {
        var hours = Regex.Match(priority ?? "", "[1-5]").Value switch { "1" => P1Hours, "2" => P2Hours, "3" => P3Hours, _ => P4Hours };
        return hot ? hours / 2 : hours;
    }

    public static EscalationThresholds Parse(string? conditionsJson)
    {
        var result = new EscalationThresholds();
        if (string.IsNullOrWhiteSpace(conditionsJson)) return result;
        try
        {
            using var doc = JsonDocument.Parse(conditionsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
            double Read(string name, double fallback) =>
                doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
                && v.TryGetDouble(out var hours) && hours is >= 0.25 and <= 2000 ? hours : fallback;
            var users = doc.RootElement.TryGetProperty("automatedUsers", out var u) && u.ValueKind == JsonValueKind.Array
                ? u.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!.Trim())
                    .Where(s => s.Length is > 0 and <= 100).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToArray()
                : result.AutomatedUsers;
            return new(Read("p1Hours", result.P1Hours), Read("p2Hours", result.P2Hours), Read("p3Hours", result.P3Hours), Read("p4Hours", result.P4Hours))
            {
                AutomatedUsers = users
            };
        }
        catch (JsonException)
        {
            return result;
        }
    }
}

/// <summary>
/// An open ServiceNow case past its limit with no response. LastResponse is the last journal entry by our team (CaseResponses), or when it
/// opened; until its journal has been read (JournalRead false) it is ServiceNow's last update.
/// </summary>
public sealed record EscalationItem(
    Guid Id, Guid AccountId, string AccountName, string Title, string? Priority, bool IsHot, string Source,
    Guid? OwnerUserId, string OwnerName, string? OwnerTeam, DateTimeOffset LastResponse, bool JournalRead,
    double HoursQuiet, double LimitHours, int IdleDays, string Link,
    DateTimeOffset? EscalatedAt, DateTimeOffset? AcknowledgedAt, string? AcknowledgedBy, string? AcknowledgementNote, string? SlaPolicy = null)
{
    /// <summary>Kept for rule filters saved when HOT customers were listed too.</summary>
    public string Kind => "Case";

    public bool IsAcknowledged => AcknowledgedAt is { } a && (EscalatedAt is null || a >= EscalatedAt);

    public string State => IsAcknowledged ? "Acknowledged" : EscalatedAt is not null ? "Escalated to Leads" : "Not yet notified";

    /// <summary>Not yet sent, or acknowledged and then quiet for a whole limit again.</summary>
    public bool NeedsNotice(DateTimeOffset now) => EscalatedAt is null && AcknowledgedAt is null
        || IsAcknowledged && WorkingTime.HoursBetween(AcknowledgedAt!.Value, now) >= LimitHours;
}

/// <summary>
/// The one place that decides which cases have gone without a response, used by the automation engine and the Lead view.
/// What was sent and acknowledged is read from the audit log: a row older than the case's last response no longer counts,
/// so a response clears the escalation, a closed case drops off, and either can be raised again later.
/// </summary>
public static class Escalations
{
    public const string JobKey = "escalations.check";
    public const string LeadNotified = "EscalationLeadNotified";
    public const string Acknowledged = "EscalationAcknowledged";

    /// <summary>
    /// A managed service customer whose contract picked an SLA policy (issue #547) uses that policy's limits; every other case uses
    /// <paramref name="thresholds"/>. <paramref name="policies"/> defaults to those saved in <paramref name="db"/>: pass live's in demo mode.
    /// <paramref name="atShare"/> below 1 also returns cases that far towards their limit (Home's "near SLA", issue #655).
    /// </summary>
    public static async Task<IReadOnlyList<EscalationItem>> ReadAsync(
        SamSyncDbContext db, EscalationThresholds thresholds, DateTimeOffset now, CancellationToken ct, IReadOnlyList<SlaPolicy>? policies = null,
        double atShare = 1)
    {
        policies ??= await SlaPolicy.ReadAsync(db, ct);
        var byId = policies.ToDictionary(p => p.Id);
        Dictionary<Guid, SlaPolicy> contract = byId.Count == 0 ? [] : (await db.AccountProfiles.AsNoTracking()
                .Where(p => p.IsManagedService && p.SlaPolicyId != null && p.ArchivedAt == null)
                .Select(p => new { p.AccountId, p.SlaPolicyId }).ToListAsync(ct))
            .Where(p => byId.ContainsKey(p.SlaPolicyId!.Value))
            .ToDictionary(p => p.AccountId, p => byId[p.SlaPolicyId!.Value]);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.RetiredAt == null)
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null)
            .ToDictionaryAsync(u => u.Id, u => (u.FullName, u.TeamName), ct);
        var hot = (await db.AccountProfiles.AsNoTracking().Where(p => p.IsHotCustomer && p.ArchivedAt == null)
            .Select(p => p.AccountId).ToListAsync(ct)).ToHashSet();

        // ServiceNow cases only: vendor cases (Flexera) have no ServiceNow journal (owner decision, 24 Dec)
        var cases = await db.Cases.AsNoTracking()
            .Where(c => c.ArchivedAt == null && c.AccountId != null && c.IsActive && !c.IsVendorCase && c.ServicenowCaseId != null)
            .Select(c => new
            {
                c.Id, c.AccountId, c.CaseNumber, c.ShortDescription, c.Priority, c.CaseSource, c.State, c.IsActive,
                c.AssignedUserId, c.ServicenowAssignedToName, c.OpenedAt, c.ServicenowUpdatedAt, c.LastHumanResponseAt, c.HumanResponseCheckedAt
            })
            .ToListAsync(ct);

        var found = new List<EscalationItem>();
        foreach (var c in cases.Where(c => Entities.SharedCase.ActiveFor(c.State, c.IsActive) && accounts.ContainsKey(c.AccountId!.Value)))
        {
            var journalRead = c.HumanResponseCheckedAt is not null;
            // Not UpdatedAt: every sync moves it
            var response = journalRead ? c.LastHumanResponseAt : c.ServicenowUpdatedAt;
            var since = response is { } r && r > c.OpenedAt ? r : c.OpenedAt;
            var isHot = hot.Contains(c.AccountId!.Value);
            var policy = contract.GetValueOrDefault(c.AccountId!.Value);
            var limit = (policy?.Thresholds ?? thresholds).HoursFor(c.Priority, isHot);
            var quiet = WorkingTime.HoursBetween(since, now);
            if (quiet < limit * atShare) continue;
            var owner = c.AssignedUserId is { } o && users.TryGetValue(o, out var u) ? u : default;
            found.Add(new(c.Id, c.AccountId!.Value, accounts[c.AccountId!.Value], $"{c.CaseNumber} {c.ShortDescription}".Trim(), c.Priority, isHot,
                c.CaseSource, owner.FullName is null ? null : c.AssignedUserId, owner.FullName ?? c.ServicenowAssignedToName ?? "Unassigned", owner.TeamName,
                since, journalRead, Math.Round(quiet, 1), limit, (int)(now - since).TotalDays, $"/cases/{c.Id}", null, null, null, null, policy?.Name));
        }

        var ids = found.Select(i => (Guid?)i.Id).ToList();
        var rows = await db.AuditLogs.AsNoTracking()
            .Where(a => (a.Action == LeadNotified || a.Action == Acknowledged) && ids.Contains(a.EntityId))
            .Select(a => new { a.Action, a.EntityId, a.OccurredAt, a.DiffJson })
            .ToListAsync(ct);
        return found.Select(i =>
        {
            var spell = rows.Where(a => a.EntityId == i.Id && a.OccurredAt >= i.LastResponse).ToList();
            var sent = spell.Where(a => a.Action == LeadNotified).MaxBy(a => a.OccurredAt);
            var ack = spell.Where(a => a.Action == Acknowledged).MaxBy(a => a.OccurredAt);
            return i with
            {
                EscalatedAt = sent?.OccurredAt,
                AcknowledgedAt = ack?.OccurredAt,
                AcknowledgedBy = ack is null ? null : Text(ack.DiffJson, "by"),
                AcknowledgementNote = ack is null ? null : Text(ack.DiffJson, "note")
            };
        }).OrderByDescending(i => i.HoursQuiet / i.LimitHours).ToList();
    }

    /// <summary>The Leads of the owner's team; every Lead when the owner has no team or it has no Lead (owner decision, 24 Dec).</summary>
    public static IReadOnlyList<Guid> LeadsFor(EscalationItem item, IReadOnlyList<(Guid Id, string? Team)> leads)
    {
        var team = leads.Where(l => item.OwnerTeam is { Length: > 0 } t && string.Equals(l.Team?.Trim(), t.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(l => l.Id).ToList();
        return team.Count > 0 ? team : leads.Select(l => l.Id).ToList();
    }

    private static string? Text(string diffJson, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(diffJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>SAM Support owns the customer: the list entry (matched to a user by name), else the older user id.</summary>
    public static (Guid? Id, string? Name) OwnerOf(
        Entities.SamAccountProfile p, IReadOnlyDictionary<Guid, string> lookups, IReadOnlyDictionary<Guid, string> users)
        => PersonOf(p.SamSupportLookupId, p.SamSupportUserId, lookups, users);

    /// <summary>One of the account's people fields: the list entry (matched to a user by name), else the older user id.</summary>
    public static (Guid? Id, string? Name) PersonOf(
        Guid? lookupId, Guid? userId, IReadOnlyDictionary<Guid, string> lookups, IReadOnlyDictionary<Guid, string> users)
    {
        var name = lookupId is { } l && lookups.TryGetValue(l, out var n) ? n : null;
        var id = name is null ? userId
            : users.Where(u => Plain(u.Value) == Plain(name)).Select(u => (Guid?)u.Key).FirstOrDefault();
        return (id, name);
    }

    // "Sam Lee (Contractor)" in the list is the user "Sam Lee"
    private static string Plain(string name) => name.Split('(')[0].Trim().ToUpperInvariant();
}
