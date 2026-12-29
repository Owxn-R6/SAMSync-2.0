using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #580: an Admin exports everything held about a contact, anonymises a contact, or anonymises all the people data of an
/// account whose customer left and asked for deletion (contacts, survey answers, activity attendees and notes, meetings, case
/// free text), keeping the account's stats. A legal hold on the account blocks all of it and pauses the nightly retention job.
/// Works on whichever database Sync shows (live or demo). Each action needs a reason and is audited without the person's details.
/// </summary>
[ApiController]
[Route("api/personal-data")]
[Authorize(Policy = AuthorizationPolicies.PersonalDataManage)]
public sealed class PersonalDataController(IServiceProvider services) : ControllerBase
{
    public sealed record ReasonInput(string? Reason);
    public sealed record LegalHoldInput(bool OnHold, string? Reason);

    private const string NoDatabase = "This needs the database.";
    private const string OnHold = "This customer is under legal hold. Take the hold off first.";

    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();

    [HttpPost("contacts/{id:guid}/export")]
    public async Task<IActionResult> ExportContact(Guid id, [FromBody] ReasonInput input, CancellationToken ct)
    {
        if (Reason(input.Reason) is not { } reason) return BadRequest(new { error = "Give a reason (up to 500 characters)." });
        if (Db is not { } db) return Conflict(new { error = NoDatabase });
        if (await Retention.ExportContactAsync(db, id, ct) is not { } json) return NotFound(new { error = "Contact not found." });
        db.AuditLogs.Add(await AuditAsync(db, "PersonalDataExported", "contacts", id, new { reason }, ct));
        await db.SaveChangesAsync(ct);
        return File(Encoding.UTF8.GetBytes(json), "application/json", $"contact-{id}.json");
    }

    [HttpPost("contacts/{id:guid}/anonymise")]
    public async Task<IActionResult> AnonymiseContact(Guid id, [FromBody] ReasonInput input, CancellationToken ct)
    {
        if (Reason(input.Reason) is not { } reason) return BadRequest(new { error = "Give a reason (up to 500 characters)." });
        if (Db is not { } db) return Conflict(new { error = NoDatabase });
        var contact = await db.Contacts.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.AccountId }).FirstOrDefaultAsync(ct);
        if (contact is null) return NotFound(new { error = "Contact not found." });
        if (await Retention.OnLegalHoldAsync(db, contact.AccountId, ct)) return Conflict(new { error = OnHold });

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await Retention.AnonymiseContactsAsync(db, [id], ct);
            await tx.CommitAsync(ct);
        }
        // After, so the anonymiser's clearing of this contact's audit details doesn't take the reason with it
        db.AuditLogs.Add(await AuditAsync(db, "ContactAnonymised", "contacts", id, new { reason }, ct));
        await db.SaveChangesAsync(ct);
        return Ok(new { anonymised = true, id });
    }

    [HttpGet("accounts/{id:guid}")]
    public async Task<IActionResult> AccountStatus(Guid id, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = NoDatabase });
        var account = await db.Accounts.AsNoTracking().Where(a => a.Id == id).Select(a => new { a.LegalHold }).FirstOrDefaultAsync(ct);
        return account is null ? NotFound(new { error = "Customer not found." }) : Ok(new { legalHold = account.LegalHold });
    }

    [HttpPut("accounts/{id:guid}/legal-hold")]
    public async Task<IActionResult> SetLegalHold(Guid id, [FromBody] LegalHoldInput input, CancellationToken ct)
    {
        if (Reason(input.Reason) is not { } reason) return BadRequest(new { error = "Give a reason (up to 500 characters)." });
        if (Db is not { } db) return Conflict(new { error = NoDatabase });
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (account is null) return NotFound(new { error = "Customer not found." });
        if (account.LegalHold != input.OnHold)
        {
            account.LegalHold = input.OnHold;
            db.AuditLogs.Add(await AuditAsync(db, "LegalHoldChanged", "accounts", id, new { onHold = input.OnHold, reason }, ct));
            await db.SaveChangesAsync(ct);
        }
        return Ok(new { legalHold = account.LegalHold });
    }

    [HttpPost("accounts/{id:guid}/anonymise")]
    public async Task<IActionResult> AnonymiseAccount(Guid id, [FromBody] ReasonInput input, CancellationToken ct)
    {
        if (Reason(input.Reason) is not { } reason) return BadRequest(new { error = "Give a reason (up to 500 characters)." });
        if (Db is not { } db) return Conflict(new { error = NoDatabase });
        if (!await db.Accounts.AnyAsync(a => a.Id == id, ct)) return NotFound(new { error = "Customer not found." });
        if (await Retention.OnLegalHoldAsync(db, id, ct)) return Conflict(new { error = OnHold });

        Dictionary<string, int> counts;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            counts = await Retention.AnonymiseAccountAsync(db, id, ct);
            await tx.CommitAsync(ct);
        }
        db.AuditLogs.Add(await AuditAsync(db, "AccountPeopleDataAnonymised", "accounts", id, new { reason, counts }, ct));
        await db.SaveChangesAsync(ct);
        return Ok(new { anonymised = true, counts });
    }

    private static string? Reason(string? reason) => reason?.Trim() is { Length: > 0 and <= 500 } r ? r : null;

    private async Task<SharedAuditLog> AuditAsync(SamSyncDbContext db, string action, string table, Guid entityId, object diff, CancellationToken ct)
    {
        var email = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        var actorId = email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        return new SharedAuditLog
        {
            Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = "samsync", Action = action, EntitySchema = "shared", EntityTable = table,
            EntityId = entityId, OccurredAt = DateTimeOffset.UtcNow, DiffJson = JsonSerializer.Serialize(diff, JsonSerializerOptions.Web),
        };
    }
}
