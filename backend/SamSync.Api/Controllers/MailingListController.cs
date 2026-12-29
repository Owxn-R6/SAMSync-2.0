using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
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
/// Staff can also opt a contact out when they ask by phone or email (same store); only an Admin can remove one of those.
/// </summary>
[ApiController]
[Route("api/mailing-list")]
[Authorize]
public sealed class MailingListController(IServiceProvider services, IConfiguration config) : ControllerBase
{
    public sealed record ListFilter(
        string? Search,
        bool LeadOnly = false,
        string? Platform = null,
        string? AgentVersion = null,
        string? PlatformLocation = null,
        string? CustomerType = null,
        bool ManagedServiceOnly = false);
    public sealed record UnsubscribeInput(string? Token, string? Email);
    public sealed record OptOutInput(string? Channel, string? Note);
    public sealed record RemoveOptOutInput(string? Reason);
    public static readonly string[] OptOutChannels = ["Phone", "Email", "In person", "Other"];
    public const string Staff = "Staff";

    public const string ExportedAction = "MailingListExported";
    public const int MaxRecipients = 1000;
    public const int ExportsPerHour = 10;
    public const string Unsubscribed = "Unsubscribed";
    public const string UnsubscribeAnswer =
        "Done. If that address was on the mailing list this link came with, it won't be on any Sync mailing list again.";

    public sealed record Row(Guid ContactId, string Name, string? Email, string AccountName, string Platform = "");

    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();
    private SamSyncDbContext? RefDb => services.GetReferenceSamSyncDb() ?? Db;
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    /// <summary>Distinct non-empty filter values present across active accounts.</summary>
    [HttpGet("filters")]
    [Authorize(Policy = AuthorizationPolicies.MailingListsExport)]
    public async Task<IActionResult> Filters(CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Mailing lists need the database." });
        var activeIds = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.RetiredAt == null)
            .Select(a => a.Id)
            .ToListAsync(ct);
        if (activeIds.Count == 0)
            return Ok(new { platforms = Array.Empty<string>(), agentVersions = Array.Empty<string>(), platformLocations = Array.Empty<string>(), customerTypes = Array.Empty<string>() });

        var profiles = await db.AccountProfiles.AsNoTracking()
            .Where(p => p.ArchivedAt == null && activeIds.Contains(p.AccountId))
            .Select(p => new { p.PlatformLookupId, p.PlatformLocationLookupId, p.CustomerType })
            .ToListAsync(ct);
        var others = await db.AccountPlatforms.AsNoTracking().Where(x => !x.IsMain && activeIds.Contains(x.AccountId)).ToListAsync(ct);

        var lookupIds = profiles.SelectMany(p => new[] { p.PlatformLookupId, p.PlatformLocationLookupId }).OfType<Guid>().Distinct().ToList();
        var lookups = lookupIds.Count == 0
            ? []
            : await (RefDb ?? db).LookupCatalog.AsNoTracking()
                .Where(l => lookupIds.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);

        var platforms = DistinctSorted(profiles.Select(p => p.PlatformLookupId is Guid id && lookups.TryGetValue(id, out var v) ? v : null)
            .Concat(others.Select(x => x.Platform)));
        var platformLocations = DistinctSorted(profiles.Select(p => p.PlatformLocationLookupId is Guid id && lookups.TryGetValue(id, out var v) ? v : null)
            .Concat(others.Select(x => x.Location)));
        var customerTypes = DistinctSorted(profiles.Select(p => p.CustomerType));
        var agentVersions = DistinctSorted((await AgentVersionsByAccountAsync(db, activeIds, ct)).Values.SelectMany(v => v));

        return Ok(new { platforms, agentVersions, platformLocations, customerTypes });
    }

    /// <summary>Who would be on the list, and who is left out and why. Excluded rows never show an address.</summary>
    [HttpPost("preview")]
    [Authorize(Policy = AuthorizationPolicies.MailingListsExport)]
    public async Task<IActionResult> Preview([FromBody] ListFilter filter, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Mailing lists need the database." });
        var (recipients, excluded) = await BuildAsync(db, filter, ct, RefDb);
        return Ok(new
        {
            recipients = recipients.Select(r => new { contactId = r.ContactId, name = r.Name, email = r.Email, accountName = r.AccountName, platform = r.Platform }),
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
        var actorId = await ActorIdAsync(db, ct);
        // shortcut: count then write isn't atomic, so two exports at the same moment can both pass; fine for a handful of Admins
        var recent = await db.AuditLogs.CountAsync(l => l.Action == ExportedAction && l.ActorUserId == actorId && l.OccurredAt > now.AddHours(-1), ct);
        if (actorId is null || recent >= ExportsPerHour)
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = $"You can export {ExportsPerHour} mailing lists an hour. Try again later." });

        var (recipients, excluded) = await BuildAsync(db, filter, ct, RefDb);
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
        if (token.Demo || services.GetLiveSamSyncDb() is not { } db) return Ok(new { message = UnsubscribeAnswer });

        var export = await db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(l => l.Id == token.ExportId && l.Action == ExportedAction, ct);
        var contactIds = export is null ? [] : ContactIds(export.DiffJson);
        var contactId = await db.Contacts.AsNoTracking()
            .Where(c => contactIds.Contains(c.Id) && c.Email != null && c.Email.Trim().ToLower() == email)
            .Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        if (contactId is null || await db.ContactSuppressions.AnyAsync(s => s.Email == email || s.Email == Retention.HashEmail(email), ct)) return Ok(new { message = UnsubscribeAnswer });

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

    /// <summary>Whether this contact's address is opted out of mailing lists, since when and by whom.</summary>
    [HttpGet("opt-out/{contactId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> OptOutStatus(Guid contactId, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Mailing lists need the database." });
        var email = await ContactEmailAsync(db, contactId, ct);
        return email is null ? NotFound() : Ok(await StatusAsync(db, email, ct));
    }

    /// <summary>Staff record that the contact asked to be taken off mailing lists. Every contact with the address drops out.</summary>
    [HttpPost("opt-out/{contactId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.ContactsOptOut)]
    public async Task<IActionResult> OptOut(Guid contactId, [FromBody] OptOutInput input, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Mailing lists need the database." });
        if (!OptOutChannels.Contains(input.Channel)) return BadRequest(new { error = "Choose how the contact asked: Phone, Email, In person or Other." });
        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        if (note?.Length > 500) return BadRequest(new { error = "Keep the note to 500 characters." });
        var email = await ContactEmailAsync(db, contactId, ct);
        if (email is null) return NotFound();
        if (email.Length == 0) return BadRequest(new { error = "This contact has no valid email address to opt out." });
        var actorId = await ActorIdAsync(db, ct);
        if (actorId is null) return StatusCode(StatusCodes.Status403Forbidden, new { error = "Your Sync user wasn't found." });

        if (!await db.ContactSuppressions.AnyAsync(s => s.Email == email || s.Email == Retention.HashEmail(email), ct))
        {
            var now = DateTimeOffset.UtcNow;
            db.ContactSuppressions.Add(new SharedContactSuppression
            {
                Email = email, ContactId = contactId, Source = Staff, Channel = input.Channel, Note = note, CreatedBy = actorId, CreatedAt = now,
            });
            db.AuditLogs.Add(Audit("ContactOptedOut", contactId, actorId, now, new { channel = input.Channel, note }));
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Opted out by someone else (or the link) at the same moment: it's suppressed either way
                db.ChangeTracker.Clear();
            }
        }
        return Ok(await StatusAsync(db, email, ct));
    }

    /// <summary>Admins remove a staff opt-out recorded by mistake. Unsubscribe-link opt-outs can't be removed: there is no way back in.</summary>
    [HttpPost("opt-out/{contactId:guid}/remove")]
    [Authorize(Policy = AuthorizationPolicies.ContactsOptOutRemove)]
    public async Task<IActionResult> RemoveOptOut(Guid contactId, [FromBody] RemoveOptOutInput input, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "Mailing lists need the database." });
        var reason = input.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > 500) return BadRequest(new { error = "Give a reason (up to 500 characters)." });
        var email = await ContactEmailAsync(db, contactId, ct);
        if (email is null) return NotFound();
        var row = email.Length == 0 ? null : await db.ContactSuppressions.FirstOrDefaultAsync(s => s.Email == email || s.Email == Retention.HashEmail(email), ct);
        if (row is null) return NotFound(new { error = "This contact isn't opted out." });
        if (row.Source != Staff) return Conflict(new { error = "They unsubscribed with the link in an email, so they can't be put back on mailing lists." });
        var actorId = await ActorIdAsync(db, ct);
        if (actorId is null) return StatusCode(StatusCodes.Status403Forbidden, new { error = "Your Sync user wasn't found." });

        db.ContactSuppressions.Remove(row);
        db.AuditLogs.Add(Audit("ContactOptOutRemoved", contactId, actorId, DateTimeOffset.UtcNow,
            new { reason, optedOut = new { row.Channel, row.Note, row.CreatedBy, row.CreatedAt } }));
        await db.SaveChangesAsync(ct);
        return Ok(await StatusAsync(db, email, ct));
    }

    /// <summary>The contact's address as stored in suppressions (trimmed, lower case); empty if it has none or it isn't valid; null if no such contact.</summary>
    private static async Task<string?> ContactEmailAsync(SamSyncDbContext db, Guid contactId, CancellationToken ct)
    {
        var contact = await db.Contacts.AsNoTracking().Where(c => c.Id == contactId).Select(c => new { c.Email }).FirstOrDefaultAsync(ct);
        if (contact is null) return null;
        var email = contact.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        return MailAddress.TryCreate(email, out var parsed) && parsed.Address == email ? email : string.Empty;
    }

    private static async Task<object> StatusAsync(SamSyncDbContext db, string email, CancellationToken ct)
    {
        var row = email.Length == 0 ? null : await db.ContactSuppressions.AsNoTracking().FirstOrDefaultAsync(s => s.Email == email || s.Email == Retention.HashEmail(email), ct);
        if (row is null) return new { optedOut = false, hasEmail = email.Length > 0 };
        var by = row.CreatedBy is { } id ? await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
        return new { optedOut = true, hasEmail = true, source = row.Source, channel = row.Channel, note = row.Note, createdAt = row.CreatedAt, by };
    }

    private Task<Guid?> ActorIdAsync(SamSyncDbContext db, CancellationToken ct)
        => db.Users.AsNoTracking().Where(u => u.Email == ActorEmail).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);

    private SharedAuditLog Audit(string action, Guid contactId, Guid? actorId, DateTimeOffset now, object data) => new()
    {
        Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = "samsync", Action = action, EntitySchema = "shared", EntityTable = "contacts",
        EntityId = contactId, OccurredAt = now,
        DiffJson = JsonSerializer.Serialize(new { actorEmail = ActorEmail, data }, JsonSerializerOptions.Web),
    };

    /// <summary>Active contacts on active accounts, deduplicated by address; suppressed, missing and bad addresses are excluded.</summary>
    public static async Task<(List<Row> Recipients, List<(Row Row, string Reason)> Excluded)> BuildAsync(
        SamSyncDbContext db, ListFilter filter, CancellationToken ct, SamSyncDbContext? refDb = null)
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
        var candidates = await query.OrderBy(x => x.a.Name).ThenBy(x => x.c.FullName)
            .Select(x => new { x.c.Id, x.c.FullName, x.c.Email, AccountId = x.a.Id, AccountName = x.a.Name }).ToListAsync(ct);

        if (candidates.Count == 0) return ([], []);

        var accountIds = candidates.Select(x => x.AccountId).Distinct().ToList();
        var profiles = await db.AccountProfiles.AsNoTracking()
            .Where(p => p.ArchivedAt == null && accountIds.Contains(p.AccountId))
            .Select(p => new { p.AccountId, p.PlatformLookupId, p.PlatformLocationLookupId, p.CustomerType, p.IsManagedService })
            .ToDictionaryAsync(p => p.AccountId, ct);

        var lookupIds = profiles.Values
            .SelectMany(p => new[] { p.PlatformLookupId, p.PlatformLocationLookupId })
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var lookups = lookupIds.Count == 0
            ? []
            : await (refDb ?? db).LookupCatalog.AsNoTracking()
                .Where(l => lookupIds.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);

        var others = (await db.AccountPlatforms.AsNoTracking().Where(x => !x.IsMain && accountIds.Contains(x.AccountId)).ToListAsync(ct))
            .ToLookup(x => x.AccountId);

        var platformFilter = filter.Platform?.Trim();
        var locationFilter = filter.PlatformLocation?.Trim();
        var customerTypeFilter = filter.CustomerType?.Trim();
        var agentFilter = filter.AgentVersion?.Trim();
        var agentVersions = string.IsNullOrEmpty(agentFilter)
            ? null
            : await AgentVersionsByAccountAsync(db, accountIds, ct);

        var rows = new List<Row>();
        foreach (var item in candidates)
        {
            profiles.TryGetValue(item.AccountId, out var profile);
            var platform = profile?.PlatformLookupId is Guid plId && lookups.TryGetValue(plId, out var pl) ? pl.Trim() : string.Empty;
            var location = profile?.PlatformLocationLookupId is Guid locId && lookups.TryGetValue(locId, out var loc) ? loc.Trim() : string.Empty;
            var customerType = profile?.CustomerType?.Trim() ?? string.Empty;

            // Any of the customer's platforms; with both filters, the same one must match both
            var on = others[item.AccountId].Select(x => (x.Platform, Location: x.Location ?? "")).Prepend((platform, location));
            if (!on.Any(x => (string.IsNullOrEmpty(platformFilter) || string.Equals(x.Item1, platformFilter, StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrEmpty(locationFilter) || string.Equals(x.Item2, locationFilter, StringComparison.OrdinalIgnoreCase)))) continue;
            if (!string.IsNullOrEmpty(customerTypeFilter) && !string.Equals(customerType, customerTypeFilter, StringComparison.OrdinalIgnoreCase)) continue;
            if (filter.ManagedServiceOnly && profile?.IsManagedService != true) continue;
            if (!string.IsNullOrEmpty(agentFilter) && (agentVersions is null || !agentVersions.TryGetValue(item.AccountId, out var versions) || !versions.Contains(agentFilter))) continue;

            rows.Add(new Row(item.Id, item.FullName, item.Email, item.AccountName, platform));
        }

        var addresses = rows.Where(r => r.Email != null).Select(r => r.Email!.Trim().ToLower()).Distinct().ToList();
        var suppressed = await SuppressedAsync(db, addresses, ct);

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

    /// <summary>
    /// Which of these (trimmed, lower-case) addresses are opted out, also when the opt-out is kept only as a hash because the
    /// contact was anonymised (issue #580, <see cref="Retention.HashEmail"/>).
    /// </summary>
    public static async Task<HashSet<string>> SuppressedAsync(SamSyncDbContext db, IReadOnlyCollection<string> addresses, CancellationToken ct)
    {
        var hashes = addresses.ToDictionary(Retention.HashEmail, a => a);
        var keys = addresses.Concat(hashes.Keys).ToList();
        var found = await db.ContactSuppressions.AsNoTracking().Where(s => keys.Contains(s.Email)).Select(s => s.Email).ToListAsync(ct);
        return found.Select(f => hashes.GetValueOrDefault(f, f)).ToHashSet();
    }

    private static string[] DistinctSorted(IEnumerable<string?> values) =>
        values.Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>Agent versions from each account's latest platform check per source; empty when orbit.platform_checks isn't set up.</summary>
    private static async Task<Dictionary<Guid, HashSet<string>>> AgentVersionsByAccountAsync(
        SamSyncDbContext db, IReadOnlyCollection<Guid> accountIds, CancellationToken ct)
    {
        if (accountIds.Count == 0) return [];
        try
        {
            await using var orbit = OrbitDbContext.On(db);
            var latestIds = (await orbit.PlatformChecks.AsNoTracking()
                    .Where(c => accountIds.Contains(c.AccountId))
                    .Select(c => new { c.Id, c.AccountId, c.SourcePlatform, c.CheckedAt })
                    .ToListAsync(ct))
                .GroupBy(c => (c.AccountId, c.SourcePlatform))
                .Select(g => g.OrderByDescending(c => c.CheckedAt).First().Id)
                .ToList();
            if (latestIds.Count == 0) return [];

            var checks = await orbit.PlatformChecks.AsNoTracking()
                .Where(c => latestIds.Contains(c.Id))
                .Select(c => new { c.AccountId, c.CheckedAt, c.DetailJson })
                .ToListAsync(ct);

            var result = new Dictionary<Guid, HashSet<string>>();
            foreach (var check in checks)
            {
                var reading = SnowAtlasReader.Map(new OrbitPlatformCheck { CheckedAt = check.CheckedAt, DetailJson = check.DetailJson }, null);
                if (reading.Agents.Count == 0) continue;
                if (!result.TryGetValue(check.AccountId, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    result[check.AccountId] = set;
                }
                foreach (var agent in reading.Agents) set.Add(agent.Version);
            }
            return result;
        }
        catch (Exception e) when (SnowAtlasReader.NotSetUp(e))
        {
            return [];
        }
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
