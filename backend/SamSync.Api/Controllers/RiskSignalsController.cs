using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #682: the plain factors behind a renewal's risk (<see cref="RiskSignals"/>), and marking one as known. They are
/// about the account, so every renewal of it shows the same ones. ORBIT shows the same from the same tables.
/// </summary>
[ApiController]
[Route("api/renewals/risk")]
[Authorize(Policy = AuthorizationPolicies.RenewalsRead)]
[Authorize(Policy = AuthorizationPolicies.AccountsRead)]
[Authorize(Policy = AuthorizationPolicies.CasesRead)]
public sealed class RiskSignalsController(ISamSyncRepository repo, IServiceProvider services) : ControllerBase
{
    public sealed record KnownInput(Guid AccountId, string? Factor, string? Reason);

    /// <summary>KEEP IN STEP with the reason check in db/155.</summary>
    public const int MaxReasonLength = 500;

    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();

    [HttpGet]
    public async Task<ActionResult<IEnumerable<RiskFactor>>> Get([FromQuery] string accountId, CancellationToken ct)
    {
        if (await FactorsAsync(accountId, ct) is not { } factors) return NotFound();
        if (Db is not { } db || !Guid.TryParse(accountId, out var account)) return Ok(factors);
        var known = await ReadAsync(db.RiskFactorsKnown.AsNoTracking().Where(k => k.AccountId == account), ct);
        return Ok(factors.Where(f => !known.Any(k => k.Factor == f.Key && k.Facts == f.Facts)).ToList());
    }

    [HttpPost("known")]
    [Authorize(Policy = AuthorizationPolicies.RenewalsWrite)]
    public async Task<IActionResult> MarkKnown([FromBody] KnownInput input, CancellationToken ct)
    {
        var reason = input.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > MaxReasonLength) return BadRequest(new { error = $"Say why, in {MaxReasonLength} characters or fewer." });
        if (Db is not { } db) return Conflict(new { error = "Marking a factor as known needs the database." });
        if (await FactorsAsync(input.AccountId.ToString(), ct) is not { } factors) return NotFound();
        // The facts are the server's own, never the page's
        if (factors.FirstOrDefault(f => f.Key == input.Factor) is not { } factor) return Conflict(new { error = "That factor no longer applies." });

        var email = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        var actorId = email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var row = await db.RiskFactorsKnown.FirstOrDefaultAsync(k => k.AccountId == input.AccountId && k.Factor == factor.Key, ct);
        if (row is null) db.RiskFactorsKnown.Add(row = new SharedRiskFactorKnown { AccountId = input.AccountId, Factor = factor.Key });
        (row.Facts, row.Reason, row.MarkedByUserId, row.MarkedAt) = (factor.Facts, reason, actorId, now);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "samsync",
            Action = "RenewalRiskFactorKnown",
            EntitySchema = "shared",
            EntityTable = "risk_factors_known",
            EntityId = input.AccountId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail = email, data = new { factor = factor.Key, facts = factor.Facts, reason } }, JsonSerializerOptions.Web),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Null when there's no such account.</summary>
    private async Task<List<RiskFactor>?> FactorsAsync(string id, CancellationToken ct)
    {
        var account = (await repo.GetAccountsAsync(ct)).FirstOrDefault(a => a.Id == id);
        if (account is null) return null;
        var settings = HealthScoreSettings.Parse(await repo.GetAppSettingAsync(HealthScoreSettings.Key, ct));
        var orbit = OrbitIndicatorReader.Map(OrbitIndicatorReader.ById(await repo.GetOrbitIndicatorRowsAsync(ct))(id)).TechnicalHealth;
        var lastTouch = (await repo.GetLastTouchAsync(ct)).GetValueOrDefault(id);
        var today = LondonClock.Today();

        List<SharedLicenceDrift> drift = [];
        ContactSurveysController.Summary? survey = null;
        if (Db is { } db && Guid.TryParse(id, out var accountId))
        {
            drift = await ReadAsync(db.LicenceDrift.AsNoTracking().Where(d => d.AccountId == accountId), ct);
            // Live contacts' answers only, as the view ORBIT reads counts them (db/138), so both apps state the same facts
            var contactIds = db.Contacts.Where(c => c.AccountId == accountId && c.ArchivedAt == null).Select(c => (Guid?)c.Id);
            survey = ContactSurveysController.Summarise(await ReadAsync(db.ContactSurveyResponses.AsNoTracking()
                .Where(r => contactIds.Contains(r.ContactId)), ct), today);
        }
        return RiskSignals.Compute(await repo.GetCasesAsync(accountId: id, ct: ct), lastTouch, await repo.GetAccountContactsAsync(id, ct), drift, survey,
            orbit, settings, today);
    }

    /// <summary>Nothing when the script that makes the table hasn't run.</summary>
    private static async Task<List<T>> ReadAsync<T>(IQueryable<T> query, CancellationToken ct)
    {
        try { return await query.ToListAsync(ct); }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e)) { return []; }
    }
}
