using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Services;

/// <summary>Builds the calendar view: renewals, account renewals, consultancy bookings and stored events.</summary>
internal sealed class PostgresCalendarFeed(PlatformDbContext db, PlatformDbContext ruleDb)
{
    public async Task<IReadOnlyList<CalendarEventDto>> GetEventsAsync(
        DateOnly from,
        DateOnly to,
        string? accountId,
        string? eventType,
        CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .ToDictionaryAsync(a => a.Id, ct);

        var profiles = await db.AccountProfiles.AsNoTracking()
            .ToDictionaryAsync(p => p.AccountId, ct);

        var renewals = await db.AccountRenewals.AsNoTracking()
            .Where(r => r.ArchivedAt == null && r.EndDate >= from && r.EndDate <= to)
            .ToListAsync(ct);

        var projects = await db.ConsultancyProjects.AsNoTracking()
            .Where(p => p.ArchivedAt == null && p.BookedAt != null)
            .ToListAsync(ct);

        var projectLookup = projects.ToDictionary(p => p.Id);

        var tasks = await db.ConsultancyTasks.AsNoTracking()
            .Where(t => t.ArchivedAt == null && t.BookedAt != null)
            .ToListAsync(ct);

        var users = await db.Users.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var rules = await ruleDb.CalendarScheduleRules.AsNoTracking()
            .ToDictionaryAsync(r => r.Id, ct);

        var omittedPairs = await db.CalendarRuleAccountSettings.AsNoTracking()
            .Where(s => s.IsOmitted)
            .Select(s => new { s.RuleId, s.AccountId })
            .ToListAsync(ct);
        var omittedSet = omittedPairs.Select(x => (x.RuleId, x.AccountId)).ToHashSet();

        var storedEvents = await db.CalendarEvents.AsNoTracking()
            .Where(e => e.ScheduledDate >= from && e.ScheduledDate <= to && e.ArchivedAt == null)
            .ToListAsync(ct);

        var items = new List<CalendarEventDto>();
        var renewalKeys = new HashSet<(Guid AccountId, DateOnly EndDate)>();

        foreach (var r in renewals)
        {
            if (!accounts.TryGetValue(r.AccountId, out var acc)) continue;
            renewalKeys.Add((r.AccountId, r.EndDate));
            items.Add(new CalendarEventDto
            {
                Id = $"ren:{r.Id}",
                AccountId = r.AccountId.ToString(),
                AccountName = acc.Name,
                Title = $"{acc.Name} — License Expiry ({r.LicenseCount:N0} seats)",
                EventType = "LicenseEnd",
                Source = "Renewal",
                ScheduledDate = r.EndDate.ToString("yyyy-MM-dd"),
                Status = r.IsExpired ? "Completed" : r.IsNoticeServed ? "Confirmed" : "Planned",
                CanReschedule = false,
                CascadeSupported = false,
                LinkUrl = $"/accounts/{r.AccountId}",
                Notes = r.Note ?? string.Empty,
                OwnerName = acc.AccountManager,
                Expired = r.IsExpired,
                NoticeServed = r.IsNoticeServed,
                LicenseCount = r.LicenseCount,
                BillingSchedule = r.BillingSchedule ?? acc.BillingSchedule
            });
        }

        foreach (var p in profiles.Values)
        {
            if (p.NextRenewalDate is not DateOnly rd || rd < from || rd > to) continue;
            if (!accounts.TryGetValue(p.AccountId, out var acc)) continue;
            if (renewalKeys.Contains((p.AccountId, rd))) continue;

            items.Add(new CalendarEventDto
            {
                Id = $"acc-ren:{p.AccountId}",
                AccountId = p.AccountId.ToString(),
                AccountName = acc.Name,
                Title = $"{acc.Name} — Account Renewal",
                EventType = "Renewal",
                Source = "Account",
                ScheduledDate = rd.ToString("yyyy-MM-dd"),
                Status = "Planned",
                CanReschedule = false,
                CascadeSupported = false,
                LinkUrl = $"/accounts/{p.AccountId}",
                Notes = string.Empty,
                OwnerName = acc.AccountManager,
                BillingSchedule = acc.BillingSchedule
            });
        }

        foreach (var p in projects)
        {
            var booked = DateOnly.FromDateTime(p.BookedAt!.Value.UtcDateTime);
            if (booked < from || booked > to) continue;
            if (!accounts.TryGetValue(p.AccountId, out var acc)) continue;
            var consultant = p.ConsultantUserId is Guid cid && users.TryGetValue(cid, out var cn) ? cn : null;

            items.Add(new CalendarEventDto
            {
                Id = $"prj:{p.Id}",
                AccountId = p.AccountId.ToString(),
                AccountName = acc.Name,
                Title = p.ProjectName,
                EventType = "Consultancy",
                Source = "ConsultancyProject",
                ScheduledDate = booked.ToString("yyyy-MM-dd"),
                Status = p.StatusCode,
                CanReschedule = false,
                CascadeSupported = false,
                LinkUrl = $"/consultancy/{p.Id}",
                Notes = p.Description ?? string.Empty,
                OwnerName = consultant,
                WorkType = p.WorkTypeCode
            });
        }

        foreach (var t in tasks)
        {
            var booked = DateOnly.FromDateTime(t.BookedAt!.Value.UtcDateTime);
            if (booked < from || booked > to) continue;
            if (t.ProjectId is not Guid pid || !projectLookup.TryGetValue(pid, out var parent)) continue;
            if (!accounts.TryGetValue(parent.AccountId, out var acc)) continue;
            var assignee = t.AssignedUserId is Guid uid && users.TryGetValue(uid, out var un) ? un : null;

            items.Add(new CalendarEventDto
            {
                Id = $"tsk:{t.Id}",
                AccountId = parent.AccountId.ToString(),
                AccountName = acc.Name,
                Title = $"{t.TaskName} ({parent.ProjectName})",
                EventType = "ConsultancyTask",
                Source = "ConsultancyTask",
                ScheduledDate = booked.ToString("yyyy-MM-dd"),
                Status = t.StatusCode,
                CanReschedule = false,
                CascadeSupported = false,
                LinkUrl = "/tasks",
                Notes = string.Empty,
                OwnerName = assignee,
                WorkType = parent.WorkTypeCode
            });
        }

        foreach (var ce in storedEvents)
        {
            if (ce.RuleId is Guid rid && omittedSet.Contains((rid, ce.AccountId))) continue;
            if (!accounts.TryGetValue(ce.AccountId, out var acc)) continue;
            string? ruleName = ce.RuleId is Guid rGuid && rules.TryGetValue(rGuid, out var rule) ? rule.Name : null;

            items.Add(new CalendarEventDto
            {
                Id = ce.Id.ToString(),
                RuleId = ce.RuleId?.ToString(),
                RuleName = ruleName,
                AccountId = ce.AccountId.ToString(),
                AccountName = acc.Name,
                Title = ce.Title,
                EventType = ce.EventType,
                Source = ce.RuleId.HasValue ? "Preplanned" : "Manual",
                ScheduledDate = ce.ScheduledDate.ToString("yyyy-MM-dd"),
                OccurrenceIndex = ce.OccurrenceIndex,
                Status = ce.Status,
                IsDateOverridden = ce.IsDateOverridden,
                CanReschedule = true,
                CascadeSupported = ce.RuleId.HasValue,
                LinkUrl = $"/accounts/{ce.AccountId}",
                Notes = ce.Notes,
                OwnerName = ce.OrganiserUserId is Guid oid && users.TryGetValue(oid, out var organiser) ? organiser : acc.AccountManager,
                StartTime = UkTime.Clock(ce.StartsAt),
                DurationMinutes = ce.DurationMinutes,
                Attendees = ce.Attendees,
                JoinUrl = ce.JoinUrl
            });
        }

        IEnumerable<CalendarEventDto> filtered = items;
        if (!string.IsNullOrWhiteSpace(accountId))
        {
            filtered = filtered.Where(x => string.Equals(x.AccountId, accountId.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(eventType))
        {
            filtered = filtered.Where(x => string.Equals(x.EventType, eventType.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        return filtered
            .OrderBy(x => x.ScheduledDate, StringComparer.Ordinal)
            .ThenBy(x => x.AccountName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
