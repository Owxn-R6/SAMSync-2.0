using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using Q = SamSync.Api.Data.QuarterlyFigures;

namespace SamSync.Api.Data;

/// <summary>Reads what <see cref="QuarterlyFigures"/> needs: one query per kind of record, archived rows left out.</summary>
public static class QuarterlyReader
{
    public static async Task<Q.Input> ReadAsync(SamSyncDbContext db, Q.Quarter quarter, CancellationToken ct)
    {
        // Eight quarters of trend, and the one before the first
        var from = quarter.Add(-8).Start;
        var since = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1);

        var accounts = await db.Accounts.AsNoTracking().Where(a => a.ArchivedAt == null)
            .Select(a => new { a.Id, a.Name, a.RetiredAt, a.RetiredReason }).ToListAsync(ct);
        var profiles = (await db.AccountProfiles.AsNoTracking()
            .Select(p => new { p.AccountId, p.CjtContactUserId, p.SamSupportUserId, p.IntelAnalystUserId, p.IsManagedService }).ToListAsync(ct))
            .ToDictionary(p => p.AccountId);
        // A connector's readings list the customer's own licences (Microsoft, Adobe and so on), not what they buy from us
        var renewals = await db.AccountRenewals.AsNoTracking().Where(r => r.ArchivedAt == null && r.Source != "connector")
            .Select(r => new Q.Contract(r.Id, r.AccountId, r.StartDate, r.EndDate, r.RenewalValue, r.IsNoticeServed, r.OwnerUserId, r.Outcome, r.Answer)).ToListAsync(ct);
        var links = (await db.RenewalProducts.AsNoTracking().Select(l => new { l.RenewalId, l.AccountProductId }).ToListAsync(ct))
            .ToLookup(l => l.AccountProductId, l => l.RenewalId);
        var products = await (from a in db.AccountProducts.AsNoTracking()
                              join p in db.Products on a.ProductId equals p.Id
                              where a.ArchivedAt == null && a.Source == null
                              select new { a.Id, a.AccountId, p.ProductName, a.EndedAt }).ToListAsync(ct);
        var hot = await db.HotCustomerPeriods.AsNoTracking()
            .Select(h => new Q.Hot(h.AccountId, h.StartedAt, h.EndedAt, h.LevelAtStart, h.Reason)).ToListAsync(ct);
        var activities = await db.AccountActivities.AsNoTracking().Where(a => a.ArchivedAt == null)
            .Select(a => new Q.Activity(a.AccountId, a.ActivityDate, a.ActivityType == AccountPlans.Qbr || a.ActivityType == AccountPlans.ReviewPack && a.SourceApp == "orbit")).ToListAsync(ct);
        var cases = await db.Cases.AsNoTracking().Where(c => c.ArchivedAt == null && (c.OpenedAt >= since || c.ClosedAt >= since || c.ResolvedAt >= since))
            .Select(c => new Q.Case(c.Id, c.AccountId, c.AssignedUserId, c.CaseNumber ?? "", c.ShortDescription, c.Category, c.OpenedAt, c.ClosedAt ?? c.ResolvedAt)).ToListAsync(ct);
        var surveys = await (from s in db.ContactSurveyResponses.AsNoTracking()
                             join c in db.Contacts on s.ContactId equals (Guid?)c.Id into contact
                             from c in contact.DefaultIfEmpty()
                             where s.ArchivedAt == null && s.RespondedOn >= @from
                             select new { Account = s.AccountId ?? (Guid?)c.AccountId, s.SurveyType, s.Score, s.RespondedOn }).ToListAsync(ct);
        var projects = await db.ConsultancyProjects.AsNoTracking().Where(p => p.ArchivedAt == null)
            .Select(p => new Q.Project(p.Id, p.AccountId, p.ConsultantUserId, p.CjtUserId, p.ProjectName, p.StatusCode, p.IsChargeable, p.IsInvoiced, p.Revenue, p.GrossProfit,
                p.EstimatedHours, p.BookedAt, p.DueOn, p.CompletedAt)).ToListAsync(ct);
        var tasks = await db.ConsultancyTasks.AsNoTracking().Where(t => t.ArchivedAt == null && t.ProjectId != null)
            .Select(t => new Q.ProjectTask(t.ProjectId!.Value, t.AssignedUserId, t.EstimatedHours, t.ActualHours, t.BookedAt)).ToListAsync(ct);
        // Project time entries of any age can stand in for a project's hours
        var time = await db.TimeEntries.AsNoTracking().Where(t => t.ArchivedAt == null && (t.EntryDate >= from || t.ProjectId != null))
            .Select(t => new Q.TimeEntry(t.UserId, t.AccountId, t.ProjectId, t.EntryDate, t.Hours)).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => u.ArchivedAt == null && u.IsActive)
            .Select(u => new Q.Person(u.Id, u.FullName, u.TeamName)).ToListAsync(ct);

        return new Q.Input(
            [.. accounts.Select(a =>
            {
                var p = profiles.GetValueOrDefault(a.Id);
                return new Q.Customer(a.Id, a.Name, a.RetiredAt is not null, a.RetiredReason, p?.CjtContactUserId, p?.SamSupportUserId, p?.IntelAnalystUserId, p?.IsManagedService ?? false);
            })],
            renewals,
            [.. products.Select(p => new Q.Product(p.AccountId, p.ProductName, p.EndedAt, [.. links[p.Id]]))],
            hot, activities, cases,
            [.. surveys.Where(s => s.Account is not null).Select(s => new Q.Survey(s.Account!.Value, s.SurveyType, s.Score, s.RespondedOn))],
            projects, tasks, time, users);
    }
}
