using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #553: NPS and CSAT answers per contact, typed in on the account page (the Admin console import brings in more).
/// The account's NPS over the last 12 months and each contact's latest answer. Sync sends no surveys and no email: a
/// contact who opted out of mailings (db/114-115) is flagged, for any sending later. ORBIT shows the summary next to its
/// score and never scores it. Every change is in the audit log.
/// </summary>
[ApiController]
[Route("api/contact-surveys")]
[Authorize]
public sealed class ContactSurveysController(IServiceProvider services) : ControllerBase
{
    public sealed record ResponseInput(Guid? ContactId, string? SurveyType, int? Score, string? Comment, DateOnly? RespondedOn);

    public sealed record Summary(int NpsResponses, int Promoters, int Detractors, int? Nps, int CsatResponses, decimal? CsatAverage, DateOnly? LastResponseOn);

    private const int MaxComment = 2000;
    private PlatformDbContext? Db => services.GetService<PlatformDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>
    /// The last 12 months (365 days) of live answers. NPS is promoters (9-10) minus detractors (0-6) as a whole percentage
    /// of every NPS answer, so it runs from -100 to 100. KEEP IN STEP with the view shared.account_survey_summary (db/138),
    /// which ORBIT reads; Postgres rounds halves away from zero.
    /// </summary>
    public static Summary Summarise(IEnumerable<SharedContactSurveyResponse> answers, DateOnly today)
    {
        var live = answers.Where(a => a.ArchivedAt == null && a.RespondedOn > today.AddDays(-365)).ToList();
        var nps = live.Where(a => a.SurveyType == "NPS").ToList();
        var csat = live.Where(a => a.SurveyType == "CSAT").ToList();
        var (promoters, detractors) = (nps.Count(a => a.Score >= 9), nps.Count(a => a.Score <= 6));
        return new Summary(nps.Count, promoters, detractors,
            nps.Count == 0 ? null : (int)Math.Round(100m * (promoters - detractors) / nps.Count, MidpointRounding.AwayFromZero),
            csat.Count, csat.Count == 0 ? null : Math.Round((decimal)csat.Average(a => a.Score), 1, MidpointRounding.AwayFromZero),
            live.Count == 0 ? null : live.Max(a => a.RespondedOn));
    }

    [HttpGet("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Get(Guid accountId, CancellationToken ct)
    {
        if (Db is not { } db) return NotFound();
        if (!await db.Accounts.AnyAsync(a => a.Id == accountId && a.ArchivedAt == null, ct)) return NotFound();
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpPost("{accountId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> Create(Guid accountId, [FromBody] ResponseInput input, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Survey answers need the database." });
        if (!await db.Accounts.AnyAsync(a => a.Id == accountId && a.ArchivedAt == null, ct)) return NotFound();
        if (input.ContactId is not Guid contactId
            || !await db.Contacts.AnyAsync(c => c.Id == contactId && c.AccountId == accountId && c.ArchivedAt == null, ct))
            return BadRequest(new { error = "Pick one of this customer's contacts." });
        if (SharedContactSurveyResponse.ScoreError(input.SurveyType, input.Score) is { } scoreError) return BadRequest(new { error = scoreError });
        if (input.RespondedOn is not DateOnly on || on > Today) return BadRequest(new { error = "Give the day they answered, today or earlier." });
        if (input.Comment is { Length: > MaxComment }) return BadRequest(new { error = $"The comment must be {MaxComment} characters or fewer." });

        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        var item = new SharedContactSurveyResponse
        {
            Id = Guid.NewGuid(), ContactId = contactId, SurveyType = input.SurveyType!, Score = input.Score!.Value,
            Comment = string.IsNullOrWhiteSpace(input.Comment) ? null : input.Comment.Trim(), RespondedOn = on, Source = "Manual",
            CreatedAt = now, CreatedByUserId = actorId, UpdatedAt = now, UpdatedByUserId = actorId,
        };
        db.ContactSurveyResponses.Add(item);
        Audit(db, actorId, "ContactSurveyResponseCreated", item.Id, new { accountId, item.ContactId, item.SurveyType, item.Score, item.Comment, item.RespondedOn, item.Source }, now);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(db, accountId, ct));
    }

    [HttpDelete("{accountId:guid}/{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsDelete)]
    public async Task<IActionResult> Delete(Guid accountId, Guid id, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Survey answers need the database." });
        var item = await db.ContactSurveyResponses.FirstOrDefaultAsync(r => r.Id == id && r.ArchivedAt == null
            && (db.Contacts.Any(c => c.Id == r.ContactId && c.AccountId == accountId) || (r.ContactId == null && r.AccountId == accountId)), ct);
        if (item is null) return NotFound();
        var (actorId, now) = (await ActorIdAsync(db, ct), DateTimeOffset.UtcNow);
        item.ArchivedAt = item.UpdatedAt = now;
        item.UpdatedByUserId = actorId;
        Audit(db, actorId, "ContactSurveyResponseDeleted", item.Id, new { accountId, item.ContactId, item.SurveyType, item.Score, item.RespondedOn, item.Source }, now);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<Guid?> ActorIdAsync(PlatformDbContext db, CancellationToken ct)
    {
        var email = ActorEmail;
        return email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }

    private void Audit(PlatformDbContext db, Guid? actorId, string action, Guid entityId, object diff, DateTimeOffset now)
        => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = "shared",
            EntityTable = "contact_survey_responses",
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail = ActorEmail, data = diff }, JsonSerializerOptions.Web),
            OccurredAt = now,
        });

    private static async Task<object> DetailAsync(PlatformDbContext db, Guid accountId, CancellationToken ct)
    {
        var contacts = await db.Contacts.AsNoTracking().Where(c => c.AccountId == accountId && c.ArchivedAt == null)
            .OrderBy(c => c.FullName).Select(c => new { c.Id, c.FullName, c.Email }).ToListAsync(ct);
        var ids = contacts.Select(c => (Guid?)c.Id).ToList();
        var answers = await db.ContactSurveyResponses.AsNoTracking().Where(r => (ids.Contains(r.ContactId) || (r.ContactId == null && r.AccountId == accountId)) && r.ArchivedAt == null).ToListAsync(ct);
        var emails = contacts.Select(c => c.Email?.Trim().ToLowerInvariant()).OfType<string>().Where(e => e.Length > 0).Distinct().ToList();
        var suppressed = await MailingListController.SuppressedAsync(db, emails, ct);
        var names = contacts.ToDictionary(c => c.Id, c => c.FullName);
        object? Latest(Guid contactId, string type) => answers.Where(a => a.ContactId == contactId && a.SurveyType == type)
            .OrderByDescending(a => a.RespondedOn).ThenByDescending(a => a.CreatedAt).Select(a => new { score = a.Score, respondedOn = a.RespondedOn }).FirstOrDefault();
        return new
        {
            accountId,
            summary = Summarise(answers, Today),
            contacts = contacts.Select(c => new
            {
                contactId = c.Id,
                fullName = c.FullName,
                // Opted out of mailings (db/114-115): never to be sent a survey, if Sync ever sends them
                suppressed = c.Email is { } e && suppressed.Contains(e.Trim().ToLowerInvariant()),
                latestNps = Latest(c.Id, "NPS"),
                latestCsat = Latest(c.Id, "CSAT"),
            }),
            responses = answers.OrderByDescending(a => a.RespondedOn).ThenByDescending(a => a.CreatedAt).Select(a => new
            {
                id = a.Id,
                contactId = a.ContactId,
                // Issue #580: an anonymised answer has no contact any more (db/140); KEEP IN STEP with account_survey_summary
                contactName = a.ContactId is { } who ? names.GetValueOrDefault(who) ?? "" : Retention.RemovedContact,
                surveyType = a.SurveyType,
                score = a.Score,
                comment = a.Comment,
                respondedOn = a.RespondedOn,
                source = a.Source,
            }),
        };
    }
}
