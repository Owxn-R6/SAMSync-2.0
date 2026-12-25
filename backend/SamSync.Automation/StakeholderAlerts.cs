using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace SamSync.Automation;

/// <summary>A champion or decision maker at risk, for the account's owner (null: the Leads). Reason is one of the StakeholderAlerts reasons.</summary>
public sealed record StakeholderAlert(Guid ContactId, Guid AccountId, Guid? OwnerUserId, string Reason, DateTimeOffset Since, string Title, string Message);

/// <summary>
/// Issue #180: tells an account's owner (the SAM Support person, as in the weekly digest; the Leads when there's none, owner decision) when a champion or decision maker is removed,
/// goes inactive in ServiceNow, or hasn't used the application for the admin's "inactive after" days. Once per spell: what was sent is in
/// the audit log, and a row from before the spell began (the last activity, the removal, ServiceNow's change) no longer counts.
/// Warning signs only: ORBIT's health score is never touched.
/// </summary>
public static class StakeholderAlerts
{
    public const string JobKey = "stakeholders.check";
    public const string Sent = "StakeholderAlertSent";
    /// <summary>Written once, on the first run: what was already at risk then is recorded as sent without alerting anyone (owner decision).</summary>
    public const string Baseline = "StakeholderAlertBaseline";
    public const string Removed = "Removed", ServiceNowInactive = "ServiceNowInactive", Quiet = "Quiet";
    public static readonly string[] KeyRoles = ["Champion", "Decision maker"];

    // A removal older than this is history, so the first run doesn't alert about every champion ever removed
    private const int RemovedWithinDays = 30;

    public static async Task<IReadOnlyList<StakeholderAlert>> FindAsync(PlatformDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.RetiredAt == null)
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null)
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        var owners = (await db.AccountProfiles.AsNoTracking().Where(p => p.ArchivedAt == null).ToListAsync(ct))
            .Select(p => (p.AccountId, Owner: Escalations.OwnerOf(p, lookups, users).Id))
            .Where(x => x.Owner is { } id && users.ContainsKey(id))
            .GroupBy(x => x.AccountId)
            .ToDictionary(g => g.Key, g => g.First().Owner!.Value);
        var settings = HealthScoreSettings.Parse((await db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Key == HealthScoreSettings.Key, ct))?.Value);

        var removedAfter = now.AddDays(-RemovedWithinDays);
        var contacts = (await db.Contacts.AsNoTracking()
                .Where(c => c.StakeholderRole != null && KeyRoles.Contains(c.StakeholderRole) && (c.ArchivedAt == null || c.ArchivedAt >= removedAfter))
                .ToListAsync(ct))
            .Where(c => accounts.ContainsKey(c.AccountId))
            .ToList();

        var snIds = contacts.Where(c => c.ArchivedAt == null && !string.IsNullOrWhiteSpace(c.ServicenowContactId)).Select(c => c.ServicenowContactId!).Distinct().ToList();
        var snInactive = (await db.ConnectorRecords.AsNoTracking()
                .Where(r => r.PlatformType == "ServiceNow" && r.DatasetKey == "contacts" && r.ArchivedAt == null && snIds.Contains(r.ExternalId))
                .Select(r => new { r.ExternalId, r.PayloadJson, r.SourceUpdatedAt, r.SyncedAt })
                .ToListAsync(ct))
            .GroupBy(r => r.ExternalId)
            .Select(g => g.OrderByDescending(r => r.SyncedAt).First())
            .Where(r => IsInactive(r.PayloadJson))
            .ToDictionary(r => r.ExternalId, r => r.SourceUpdatedAt ?? r.SyncedAt);

        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var found = new List<StakeholderAlert>();
        foreach (var c in contacts)
        {
            var who = $"{c.FullName} ({c.StakeholderRole}) at {accounts[c.AccountId]}";
            var title = $"{c.StakeholderRole} at risk";
            void Add(string reason, DateTimeOffset since, string what)
                => found.Add(new(c.Id, c.AccountId, owners.TryGetValue(c.AccountId, out var o) ? o : null, reason, since, title, $"{who} {what}."));

            if (c.ArchivedAt is { } removed)
            {
                Add(Removed, removed, "was removed from the account's contacts");
                continue;
            }
            if (c.ServicenowContactId is { } sn && snInactive.TryGetValue(sn, out var changed))
                Add(ServiceNowInactive, changed, "is inactive in ServiceNow");
            if (c.ApplicationLastActiveAt is { } last
                && today.DayNumber - DateOnly.FromDateTime(last.UtcDateTime).DayNumber is var days && days >= settings.ChampionQuietDays)
                Add(Quiet, last, $"hasn't used the application for {days} days");
        }

        var ids = found.Select(a => (Guid?)a.ContactId).Distinct().ToList();
        var sent = await db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == Sent && ids.Contains(a.EntityId))
            .Select(a => new { a.EntityId, a.OccurredAt, a.DiffJson })
            .ToListAsync(ct);
        return found.Where(f => !sent.Any(s => s.EntityId == f.ContactId && s.OccurredAt >= f.Since && ReasonOf(s.DiffJson) == f.Reason)).ToList();
    }

    // ServiceNow sends "false" as a string; a boolean is read too. Only when "active" was chosen for the contacts dataset.
    private static bool IsInactive(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("active", out var a)
                && (a.ValueKind == JsonValueKind.False || a.ValueKind == JsonValueKind.String && string.Equals(a.GetString(), "false", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ReasonOf(string diffJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(diffJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String
                ? r.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
