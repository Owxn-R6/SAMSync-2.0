using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #138: an Admin picks customer contacts and copies a deduplicated BCC list to send from their own mail client.
/// Sync never sends these emails. Unsubscribed addresses (shared.contact_suppressions) are left out of every list and
/// can't be put back in. Each export is audited with the contacts on it, and gets one signed unsubscribe link for the
/// message: a recipient opens it, types their address, and if it was on that export it is suppressed at once, no sign-in.
/// </summary>
[ApiController]
[Route("api/mailing-list")]
[Authorize]
public sealed class MailingListController(IServiceProvider services, IConfiguration config) : ControllerBase
{
    public sealed record ListFilter(string? Search, bool LeadOnly = false);
    public sealed record UnsubscribeInput(string? Token, string? Email);

    public const string ExportedAction = "MailingListExported";
    public const int MaxRecipients = 1000;
    public const int ExportsPerHour = 10;
    public const string Unsubscribed = "Unsubscribed";
    public const string UnsubscribeAnswer =
        "Done. If that address was on the mailing list this link came with, it won't be on any Sync mailing list again.";

    public sealed record Row(Guid ContactId, string Name, string? Email, string AccountName);

    private PlatformDbContext? Db => services.GetService<PlatformDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    /// <summary>Who would be on the list, and who is left out and why. Excluded rows never show an address.</summary>
    [HttpPost("preview")]
    [Authorize(Policy = AuthorizationPolicies.MailingListsExport)]
    public async Task<IActionResult> Preview([FromBody] ListFilter filter, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Mailing lists need the database." });
        var (recipients, excluded) = await BuildAsync(db, filter, ct);
        return Ok(new
        {
            recipients = recipients.Select(r => new { contactId = r.ContactId, name = r.Name, email = r.Email, accountName = r.AccountName }),
            excluded = excluded.Select(x => new { contactId = x.Row.ContactId, name = x.Row.Name, accountName = x.Row.AccountName, reason = x.Reason }),
            maxRecipients = MaxRecipients,
        });
    }

    /// <summary>The BCC list and the unsubscribe link for one message. Audited; limited per Admin per hour.</summary>
    [HttpPost("export")]
    [Authorize(Policy = AuthorizationPolicies.MailingListsExport)]
    public async Task<IActionResult> Export([FromBody] ListFilter filter, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Mailing lists need the database." });
        var site = AccountLinks.SiteUrl(config);
        if (site is null) return Conflict(new { error = $"Sync's web address ({AccountLinks.SiteUrlSetting}) isn't set, so no unsubscribe link can be made." });
        if (SigningKey() is not { } key) return Conflict(new { error = "Sync's signing key isn't set, so no unsubscribe link can be made." });

        var now = DateTimeOffset.UtcNow;
        var actorId = await db.Users.AsNoTracking().Where(u => u.Email == ActorEmail).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        // shortcut: count then write isn't atomic, so two exports at the same moment can both pass; fine for a handful of Admins
        var recent = await db.AuditLogs.CountAsync(l => l.Action == ExportedAction && l.ActorUserId == actorId && l.OccurredAt > now.AddHours(-1), ct);
        if (actorId is null || recent >= ExportsPerHour)
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = $"You can export {ExportsPerHour} mailing lists an hour. Try again later." });

        var (recipients, excluded) = await BuildAsync(db, filter, ct);
        if (recipients.Count == 0) return BadRequest(new { error = "Nobody on this list can be emailed." });
        if (recipients.Count > MaxRecipients)
            return BadRequest(new { error = $"That's {recipients.Count} people. Narrow the list to {MaxRecipients} or fewer." });

        var exportId = Guid.NewGuid();
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = exportId, ActorUserId = actorId, SourceApp = "samsync", Action = ExportedAction,
            EntitySchema = "shared", EntityTable = "contacts", OccurredAt = now,
            DiffJson = JsonSerializer.Serialize(new
            {
                actorEmail = ActorEmail,
                data = new { filter, contactIds = recipients.Select(r => r.ContactId), excluded = excluded.Count },
            }, JsonSerializerOptions.Web),
        });
        await db.SaveChangesAsync(ct);

        var demo = services.GetService<ActiveDataMode>() is { IsResolved: true, IsDemo: true };
        return Ok(new
        {
            count = recipients.Count,
            excludedCount = excluded.Count,
            bcc = string.Join("; ", recipients.Select(r => r.Email)),
            unsubscribeUrl = $"{site}/unsubscribe#t={MakeToken(key, demo, exportId)}",
        });
    }

    /// <summary>
    /// The public unsubscribe page posts here. Always the same answer, so it never says whether an address is known.
    /// Live exports are always looked up in the live database, so an opt-out still lands while Sync shows demo data.
    /// </summary>
    [HttpPost("/api/unsubscribe")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimits.Login)]
    public async Task<IActionResult> Unsubscribe([FromBody] UnsubscribeInput input, CancellationToken ct)
    {
        if (SigningKey() is not { } key || ReadToken(key, input.Token) is not { } token)
            return BadRequest(new { error = "This unsubscribe link isn't complete. Open it again from the email." });
        var email = input.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (email.Length is 0 or > 320 || !MailAddress.TryCreate(email, out _))
            return BadRequest(new { error = "Enter the email address the message was sent to." });

        // Demo exports hold only made-up people, so there is nothing real to opt out
        if (token.Demo || services.GetLivePlatformDb() is not { } db) return Ok(new { message = UnsubscribeAnswer });

        var export = await db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(l => l.Id == token.ExportId && l.Action == ExportedAction, ct);
        var contactIds = export is null ? [] : ContactIds(export.DiffJson);
        var contactId = await db.Contacts.AsNoTracking()
            .Where(c => contactIds.Contains(c.Id) && c.Email != null && c.Email.Trim().ToLower() == email)
            .Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        if (contactId is null || await db.ContactSuppressions.AnyAsync(s => s.Email == email, ct)) return Ok(new { message = UnsubscribeAnswer });

        var now = DateTimeOffset.UtcNow;
        db.ContactSuppressions.Add(new SharedContactSuppression { Email = email, ContactId = contactId, CreatedAt = now });
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(), SourceApp = "samsync", Action = "ContactUnsubscribed", EntitySchema = "shared", EntityTable = "contacts",
            EntityId = contactId, OccurredAt = now,
            DiffJson = JsonSerializer.Serialize(new { data = new { exportId = token.ExportId, source = "Unsubscribe link" } }, JsonSerializerOptions.Web),
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The same address unsubscribed at the same moment: it's suppressed either way
        }
        return Ok(new { message = UnsubscribeAnswer });
    }

    /// <summary>Active contacts on active accounts, deduplicated by address; suppressed, missing and bad addresses are excluded.</summary>
    public static async Task<(List<Row> Recipients, List<(Row Row, string Reason)> Excluded)> BuildAsync(PlatformDbContext db, ListFilter filter, CancellationToken ct)
    {
        var search = filter.Search?.Trim().ToLower();
        var query = from c in db.Contacts.AsNoTracking()
                    join a in db.Accounts.AsNoTracking() on c.AccountId equals a.Id
                    where c.ArchivedAt == null && a.ArchivedAt == null && a.RetiredAt == null
                    select new { c, a };
        if (filter.LeadOnly) query = query.Where(x => x.c.IsLeadContact);
        if (!string.IsNullOrEmpty(search))
            query = query.Where(x => x.c.FullName.ToLower().Contains(search) || (x.c.Email != null && x.c.Email.ToLower().Contains(search))
                || x.a.Name.ToLower().Contains(search));
        var rows = await query.OrderBy(x => x.a.Name).ThenBy(x => x.c.FullName)
            .Select(x => new Row(x.c.Id, x.c.FullName, x.c.Email, x.a.Name)).ToListAsync(ct);

        var addresses = rows.Where(r => r.Email != null).Select(r => r.Email!.Trim().ToLower()).Distinct().ToList();
        var suppressed = (await db.ContactSuppressions.AsNoTracking().Where(s => addresses.Contains(s.Email)).Select(s => s.Email).ToListAsync(ct)).ToHashSet();

        var recipients = new List<Row>();
        var excluded = new List<(Row, string)>();
        var seen = new HashSet<string>();
        foreach (var row in rows)
        {
            var email = row.Email?.Trim().ToLower() ?? string.Empty;
            var reason = email.Length == 0 ? "No email address"
                : !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email ? "Email address isn't valid"
                : suppressed.Contains(email) ? Unsubscribed
                : !seen.Add(email) ? "Same address as another contact on this list"
                : null;
            if (reason is null) recipients.Add(row with { Email = email });
            else excluded.Add((row, reason));
        }
        return (recipients, excluded);
    }

    // No expiry: a link in a sent email has to keep working for as long as someone might open it
    private static string MakeToken(byte[] key, bool demo, Guid exportId)
    {
        var payload = $"{(demo ? "d" : "l")}.{exportId:N}";
        return $"{payload}.{Base64Url(TokenKeys.Sign(key, TokenKeys.Unsubscribe, payload))}";
    }

    private static (bool Demo, Guid ExportId)? ReadToken(byte[] key, string? token)
    {
        var parts = token?.Trim().Split('.') ?? [];
        if (parts.Length != 3 || parts[0] is not ("l" or "d") || !Guid.TryParseExact(parts[1], "N", out var exportId)) return null;
        byte[] signature;
        try { signature = Convert.FromBase64String(parts[2].Replace('-', '+').Replace('_', '/') + new string('=', (4 - parts[2].Length % 4) % 4)); }
        catch (FormatException) { return null; }
        return TokenKeys.Verify(key, TokenKeys.Unsubscribe, $"{parts[0]}.{parts[1]}", signature, acceptLegacy: false) ? (parts[0] == "d", exportId) : null;
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private byte[]? SigningKey() => config["AUTH_SIGNING_KEY"] is { Length: >= 32 } k ? Encoding.UTF8.GetBytes(k) : null;

    private static List<Guid> ContactIds(string diffJson)
    {
        try { return JsonDocument.Parse(diffJson).RootElement.GetProperty("data").GetProperty("contactIds").Deserialize<List<Guid>>() ?? []; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return []; }
    }
}
