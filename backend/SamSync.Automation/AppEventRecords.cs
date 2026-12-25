using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>Issue #30: builds the record a rule run is about, from an event or (manual run) from the record as it is now,
/// and raises the events that come from time passing rather than from a save.</summary>
public static class AppEventRecords
{
    private static readonly int[] RenewalMilestones = [7, 14, 30, 60, 90];

    public static async Task<RuleRecord> FromEventAsync(PlatformDbContext db, PlatformAppEvent evt, CancellationToken ct)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        using (var doc = JsonDocument.Parse(evt.PayloadJson))
        {
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                values[p.Name] = p.Value.ValueKind switch
                {
                    JsonValueKind.String => p.Value.GetString(),
                    JsonValueKind.Number => p.Value.GetDouble(),
                    JsonValueKind.True or JsonValueKind.False => p.Value.GetBoolean(),
                    _ => null
                };
            }
        }

        var accountId = evt.AccountId;
        // A note on a case belongs to the case's customer
        if (accountId is null && values.GetValueOrDefault("about") as string == "Case" && Guid.TryParse(values.GetValueOrDefault("aboutId") as string, out var caseId))
            accountId = await db.Cases.AsNoTracking().Where(c => c.Id == caseId).Select(c => c.AccountId).FirstOrDefaultAsync(ct);

        values["customer"] = accountId is { } a ? await db.Accounts.AsNoTracking().Where(x => x.Id == a).Select(x => x.Name).FirstOrDefaultAsync(ct) : null;
        var owner = Guid.TryParse(values.GetValueOrDefault("ownerUserId") as string, out var userId)
            ? await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        values[evt.EventType == AppEvents.NoteAdded ? "author" : "owner"] = owner;
        return new RuleRecord(evt.EventType, evt.EntityId, accountId, values);
    }

    /// <summary>The record as it is now, as if the event had just happened: for "run now for one record". Null when there is no such record.
    /// A case can be given by its number.</summary>
    public static async Task<RuleRecord?> ForRecordAsync(PlatformDbContext db, string eventType, string reference, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var hasId = Guid.TryParse(reference.Trim(), out var id);
        (Guid Id, Dictionary<string, object?> Values)? found = eventType switch
        {
            AppEvents.CaseCreated or AppEvents.CaseUpdated or AppEvents.CaseClosed =>
                await db.Cases.AsNoTracking().FirstOrDefaultAsync(c => (hasId && c.Id == id) || c.CaseNumber == reference.Trim(), ct) is { } c
                    ? (c.Id, AppEvents.Snapshot(c)) : null,
            AppEvents.RenewalDue or AppEvents.RenewalExpired when hasId =>
                await db.AccountRenewals.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) is { } r ? (r.Id, AppEvents.Snapshot(r, today)) : null,
            AppEvents.CustomerHot when hasId =>
                await db.AccountProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.AccountId == id, ct) is { } p ? (p.AccountId, AppEvents.Snapshot(p)) : null,
            AppEvents.DocumentSigned when hasId =>
                await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct) is { } d ? (d.Id, AppEvents.Snapshot(d)) : null,
            AppEvents.TaskOverdue when hasId =>
                await db.ConsultancyTasks.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct) is { } t
                    ? (t.Id, AppEvents.Snapshot(t, await ProjectAccountAsync(db, t.ProjectId, ct), today)) : null,
            AppEvents.NoteAdded when hasId =>
                await db.TimelineNotes.AsNoTracking().FirstOrDefaultAsync(n => n.Id == id, ct) is { } n ? (n.Id, AppEvents.Snapshot(n)) : null,
            AppEvents.OrbitHealthChanged when hasId =>
                (await OrbitChangesAsync(db, today.AddDays(-90), id, ct)).Select(c => ((Guid, Dictionary<string, object?>)?)(c.AccountId, c.Values)).FirstOrDefault(),
            _ => null
        };
        if (found is not { } f) return null;
        if (eventType == AppEvents.CaseUpdated) f.Values["changed"] = "";
        // Through the same path as a stored event, so a manual run sees exactly what an event run would
        return await FromEventAsync(db, AppEventCapture.New(eventType, f.Id, f.Values), ct);
    }

    private static async Task<Guid?> ProjectAccountAsync(PlatformDbContext db, Guid? projectId, CancellationToken ct)
        => projectId is null ? null : await db.ConsultancyProjects.AsNoTracking().Where(p => p.Id == projectId).Select(p => (Guid?)p.AccountId).FirstOrDefaultAsync(ct);

    /// <summary>Issue #545: each account's latest ORBIT reading (on or after <paramref name="since"/>) against the one before it.</summary>
    private static async Task<List<(Guid AccountId, DateOnly Date, Dictionary<string, object?> Values)>> OrbitChangesAsync(
        PlatformDbContext db, DateOnly since, Guid? account, CancellationToken ct)
    {
        await using var orbit = OrbitDbContext.On(db);
        var readings = orbit.AccountMetricsDaily.AsNoTracking()
            .Where(m => m.SourcePlatform == "SnowAtlas" && m.HealthJson != null && (account == null || m.AccountId == account));
        // Dates first, so only the two readings compared are loaded, not every day's whole reading
        var pairs = (await readings.Where(m => m.MetricDate >= since.AddDays(-14)).Select(m => new { m.Id, m.AccountId, m.MetricDate }).ToListAsync(ct))
            .GroupBy(m => m.AccountId)
            .Select(g => g.OrderByDescending(m => m.MetricDate).Take(2).ToList())
            .Where(d => d.Count == 2 && d[0].MetricDate >= since)
            .ToList();
        var ids = pairs.SelectMany(d => d.Select(m => m.Id)).ToList();
        var json = await readings.Where(m => ids.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.HealthJson, ct);
        return pairs.Select(d => (d[0].AccountId, d[0].MetricDate, AppEvents.Snapshot(d[0].AccountId, json[d[1].Id], json[d[0].Id]))).ToList();
    }

    /// <summary>
    /// Raises renewal due (at 90, 60, 30, 14 and 7 days left), renewal expired (in its first week) and task overdue (in its first 30 days),
    /// each once, and ORBIT health changed (#545) once per new ORBIT reading of yesterday or today whose band changed or score fell,
    /// for the event types an enabled rule listens to. Windows keep a first scan from raising years of old records.
    /// </summary>
    public static async Task<int> RaiseTimeEventsAsync(PlatformDbContext db, IReadOnlySet<string> listened, DateOnly today, CancellationToken ct)
    {
        var raised = new List<PlatformAppEvent>();
        if (listened.Contains(AppEvents.RenewalDue) || listened.Contains(AppEvents.RenewalExpired))
        {
            var from = today.AddDays(-7);
            var to = today.AddDays(RenewalMilestones[^1]);
            var renewals = await db.AccountRenewals.AsNoTracking()
                .Where(r => r.ArchivedAt == null && r.Outcome == "Open" && r.EndDate >= from && r.EndDate <= to)
                .ToListAsync(ct);
            foreach (var r in renewals)
            {
                var daysLeft = r.EndDate.DayNumber - today.DayNumber;
                if (daysLeft >= 0 && !r.IsExpired && listened.Contains(AppEvents.RenewalDue))
                    raised.Add(AppEventCapture.New(AppEvents.RenewalDue, r.Id, AppEvents.Snapshot(r, today),
                        dedupeKey: $"{r.EndDate:yyyy-MM-dd}/{RenewalMilestones.First(m => daysLeft <= m)}"));
                else if (daysLeft < 0 && listened.Contains(AppEvents.RenewalExpired))
                    raised.Add(AppEventCapture.New(AppEvents.RenewalExpired, r.Id, AppEvents.Snapshot(r, today), dedupeKey: $"{r.EndDate:yyyy-MM-dd}"));
            }
        }

        if (listened.Contains(AppEvents.TaskOverdue))
        {
            var start = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var since = start.AddDays(-30);
            var tasks = await db.ConsultancyTasks.AsNoTracking()
                .Where(t => t.ArchivedAt == null && t.StatusCode != "Completed" && t.BookedAt != null && t.BookedAt < start && t.BookedAt >= since)
                .ToListAsync(ct);
            var projectIds = tasks.Where(t => t.ProjectId != null).Select(t => t.ProjectId!.Value).Distinct().ToList();
            var accounts = await db.ConsultancyProjects.AsNoTracking().Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.AccountId, ct);
            foreach (var t in tasks)
            {
                Guid? account = t.ProjectId is { } pid && accounts.TryGetValue(pid, out var acc) ? acc : null;
                raised.Add(AppEventCapture.New(AppEvents.TaskOverdue, t.Id, AppEvents.Snapshot(t, account, today),
                    dedupeKey: $"{DateOnly.FromDateTime(t.BookedAt!.Value.UtcDateTime):yyyy-MM-dd}"));
            }
        }

        if (listened.Contains(AppEvents.OrbitHealthChanged))
        {
            foreach (var (account, date, values) in await OrbitChangesAsync(db, today.AddDays(-1), null, ct))
                if (AppEvents.IsOrbitHealthChange(values))
                    raised.Add(AppEventCapture.New(AppEvents.OrbitHealthChanged, account, values,
                        dedupeKey: $"{date:yyyy-MM-dd}/{values["newBand"]}/{values["newScore"]}"));
        }

        if (raised.Count == 0) return 0;
        var ids = raised.Select(e => e.EntityId).Distinct().ToList();
        var types = raised.Select(e => e.EventType).Distinct().ToList();
        var seen = (await db.AppEvents.AsNoTracking()
                .Where(e => e.DedupeKey != null && types.Contains(e.EventType) && ids.Contains(e.EntityId))
                .Select(e => new { e.EventType, e.EntityId, e.DedupeKey })
                .ToListAsync(ct))
            .Select(e => (e.EventType, e.EntityId, e.DedupeKey))
            .ToHashSet();
        var fresh = raised.Where(e => !seen.Contains((e.EventType, e.EntityId, e.DedupeKey))).ToList();
        db.AppEvents.AddRange(fresh);
        await db.SaveChangesAsync(ct);
        return fresh.Count;
    }
}
