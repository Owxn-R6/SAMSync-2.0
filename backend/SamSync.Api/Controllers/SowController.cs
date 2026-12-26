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
/// What a customer agreed to in a project's statement of work, and its history (db/141). Lines can be added and nothing else:
/// there is no way here to change or delete one, and the database refuses it too. A mistake is put right with a "Taken back"
/// line that says why. ORBIT reads the same lines and compares them with what Snow Atlas says is there.
/// </summary>
[ApiController]
[Route("api/consultancy/{projectId:guid}/sow")]
[Authorize]
public sealed class SowController(IServiceProvider services) : ControllerBase
{
    public sealed record LineInput(string? Kind, string? ItemType, string? Item, int? Quantity, string? Reason, DateOnly? HappenedOn, Guid? AgreedByContactId, Guid? TakesBackId);
    public sealed record AddInput(LineInput[]? Lines);

    private const int MaxItem = 200, MaxReason = 500, MaxLines = 100, MaxQuantity = 10_000_000;
    private static readonly string[] WholeSow = [SamSowLine.Signed, SamSowLine.SignedOff, SamSowLine.TakenBack];
    // These are only worth keeping when they say who at the customer agreed
    private static readonly string[] NeedsContact = [SamSowLine.Signed, SamSowLine.Added, SamSowLine.LeftOut, SamSowLine.SignedOff];
    private PlatformDbContext? Db => services.GetService<PlatformDbContext>();
    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    /// <summary>Lines that still count: not a "Taken back" line, and not one that was taken back.</summary>
    public static List<SamSowLine> Live(IReadOnlyCollection<SamSowLine> lines)
    {
        var gone = lines.Select(l => l.TakesBackId).OfType<Guid>().ToHashSet();
        return lines.Where(l => l.Kind != SamSowLine.TakenBack && !gone.Contains(l.Id)).ToList();
    }

    private static bool SameItem(SamSowLine a, SamSowLine b) => a.ItemType == b.ItemType && string.Equals(a.Item, b.Item, StringComparison.OrdinalIgnoreCase);

    /// <summary>What's wrong with a new line, given everything already there. Null when it's fine.</summary>
    public static string? Problem(SamSowLine n, IReadOnlyCollection<SamSowLine> all, DateOnly today)
    {
        var live = Live(all);
        if (!SamSowLine.Kinds.Contains(n.Kind)) return "Say what happened: Signed, Agreed, Added, Left out, Not included, Signed off or Taken back.";
        if (n.HappenedOn == default || n.HappenedOn > today) return "Give the day it happened, today or earlier.";
        if (n.Reason.Length > MaxReason) return $"The reason must be {MaxReason} characters or fewer.";
        if (n.Item.Length > MaxItem) return $"A name must be {MaxItem} characters or fewer.";
        if (NeedsContact.Contains(n.Kind) && n.AgreedByContactId is null) return "Pick which of the customer's contacts agreed it.";
        if (n.Kind == SamSowLine.TakenBack)
        {
            if (n.Reason.Length == 0) return "Say why it's being taken back.";
            if (live.FirstOrDefault(l => l.Id == n.TakesBackId) is not { } was) return "That line isn't there, or was already taken back.";
            // Otherwise the rest would belong to a SOW nobody signed
            return was.Kind == SamSowLine.Signed && live.Count > 1 ? "Take back the other lines first." : null;
        }
        if (n.TakesBackId is not null) return "Only a Taken back line can point at another line.";
        var signed = live.FirstOrDefault(l => l.Kind == SamSowLine.Signed);
        if (n.Kind == SamSowLine.Signed) return signed is null ? null : "This SOW has already been signed. Use Added for anything they agreed later.";
        if (signed is null) return "Start with when it was signed, and who signed it.";
        if (n.HappenedOn < signed.HappenedOn) return "That's before the SOW was signed.";
        if (n.Kind == SamSowLine.SignedOff) return live.Any(l => l.Kind == SamSowLine.SignedOff) ? "The work has already been signed off." : null;
        if (!SamSowLine.ItemTypes.Contains(n.ItemType)) return "Say what it is: Devices, Extenders, Connector or Other.";
        if (n.ItemType is "Connector" or "Other" && n.Item.Length == 0) return "Give it a name.";
        if (n.Quantity is < 1 or > MaxQuantity) return "Give a whole number above zero.";
        if (n.Kind is SamSowLine.Agreed or SamSowLine.Added)
        {
            if (n.ItemType is "Devices" or "Extenders") return n.Quantity is null ? $"Say how many {n.ItemType.ToLowerInvariant()}." : n.Kind == SamSowLine.Agreed && live.Any(l => l.Kind == n.Kind && l.ItemType == n.ItemType) ? $"{n.ItemType} are already in this SOW. Use Added for more." : null;
            return live.Any(l => l.Kind is SamSowLine.Agreed or SamSowLine.Added && SameItem(l, n)) ? $"{n.Item} is already in this SOW." : null;
        }
        if (n.Kind == SamSowLine.LeftOut)
        {
            if (n.Reason.Length == 0) return "Say why it was left out.";
            if (!live.Any(l => l.Kind is SamSowLine.Agreed or SamSowLine.Added && SameItem(l, n))) return "Only something in the SOW can be left out.";
            return live.Any(l => l.Kind == n.Kind && SameItem(l, n)) ? "That was already left out." : null;
        }
        return null;
    }

    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyRead)]
    public async Task<IActionResult> Get(Guid projectId, CancellationToken ct)
    {
        if (Db is not { } db || await AccountOfAsync(db, projectId, ct) is not Guid accountId) return NotFound();
        return Ok(await DetailAsync(db, projectId, accountId, ct));
    }

    /// <summary>Adds lines, all of them or none. A new SOW is sent as one list: signed, then everything in it.</summary>
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ConsultancyWrite)]
    public async Task<IActionResult> Add(Guid projectId, [FromBody] AddInput input, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "The SOW needs the database." });
        if (await AccountOfAsync(db, projectId, ct) is not Guid accountId) return NotFound();
        if (input.Lines is not { Length: > 0 and <= MaxLines } sent) return BadRequest(new { error = $"Send between 1 and {MaxLines} lines." });
        // A history has to say who wrote it, so a key or an app can't add to one
        var email = ActorEmail;
        if (email.Length == 0 || await db.Users.AsNoTracking().Where(u => u.Email == email && u.ArchivedAt == null).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct) is not Guid actorId)
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Only a person who is signed in can add to a SOW." });

        var all = await db.SowLines.AsNoTracking().Where(l => l.ProjectId == projectId).ToListAsync(ct);
        var contacts = await db.Contacts.AsNoTracking().Where(c => c.AccountId == accountId && c.ArchivedAt == null).Select(c => c.Id).ToListAsync(ct);
        var (now, today, added) = (DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow), new List<SamSowLine>());
        foreach (var i in sent)
        {
            var kind = i.Kind ?? string.Empty;
            var line = new SamSowLine
            {
                Id = Guid.NewGuid(), ProjectId = projectId, Kind = kind,
                ItemType = WholeSow.Contains(kind) ? string.Empty : i.ItemType ?? string.Empty,
                Item = WholeSow.Contains(kind) || i.ItemType is "Devices" or "Extenders" ? string.Empty : (i.Item ?? string.Empty).Trim(),
                Quantity = WholeSow.Contains(kind) ? null : i.Quantity, Reason = (i.Reason ?? string.Empty).Trim(), HappenedOn = i.HappenedOn ?? default,
                AgreedByContactId = i.AgreedByContactId, TakesBackId = i.TakesBackId, RecordedAt = now, RecordedByUserId = actorId,
            };
            if (line.AgreedByContactId is Guid who && !contacts.Contains(who)) return BadRequest(new { error = "Pick one of this customer's contacts." });
            if (Problem(line, all, today) is { } wrong) return BadRequest(new { error = wrong });
            all.Add(line);
            added.Add(line);
        }

        db.SowLines.AddRange(added);
        db.AuditLogs.AddRange(added.Select(l => new SharedAuditLog
        {
            Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = "samsync", Action = "SowLineAdded", EntitySchema = "samsync", EntityTable = "sow_lines", EntityId = l.Id,
            DiffJson = JsonSerializer.Serialize(new { actorEmail = email, data = new { l.ProjectId, l.Kind, l.ItemType, l.Item, l.Quantity, l.HappenedOn, l.TakesBackId } }, JsonSerializerOptions.Web), OccurredAt = now,
        }));
        try { await db.SaveChangesAsync(ct); }
        // Two people took the same line back at the same moment
        catch (DbUpdateException) when (added.Any(l => l.TakesBackId is not null)) { return Conflict(new { error = "Somebody else has just taken that back. Open it again to see." }); }
        return Ok(await DetailAsync(db, projectId, accountId, ct));
    }

    private static Task<Guid?> AccountOfAsync(PlatformDbContext db, Guid projectId, CancellationToken ct)
        => db.ConsultancyProjects.AsNoTracking().Where(p => p.Id == projectId && p.ArchivedAt == null).Select(p => (Guid?)p.AccountId).FirstOrDefaultAsync(ct);

    private static async Task<object> DetailAsync(PlatformDbContext db, Guid projectId, Guid accountId, CancellationToken ct)
    {
        var lines = await db.SowLines.AsNoTracking().Where(l => l.ProjectId == projectId).ToListAsync(ct);
        var (who, by) = (lines.Select(l => l.AgreedByContactId).OfType<Guid>().Distinct().ToList(), lines.Select(l => l.RecordedByUserId).Distinct().ToList());
        // Anybody who ever agreed something is named, also once they've left. Only today's contacts can be picked
        var named = await db.Contacts.AsNoTracking().Where(c => who.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, ct);
        var contacts = await db.Contacts.AsNoTracking().Where(c => c.AccountId == accountId && c.ArchivedAt == null).OrderBy(c => c.FullName).Select(c => new { c.Id, c.FullName }).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => by.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var taken = lines.Where(l => l.TakesBackId is not null).Select(l => l.TakesBackId!.Value).ToHashSet();
        return new
        {
            projectId,
            contacts,
            lines = lines.OrderBy(l => l.HappenedOn).ThenBy(l => l.RecordedAt).ThenBy(l => Array.IndexOf(SamSowLine.Kinds, l.Kind)).ThenBy(l => Array.IndexOf(SamSowLine.ItemTypes, l.ItemType)).ThenBy(l => l.Item, StringComparer.OrdinalIgnoreCase).Select(l => new
            {
                l.Id, l.Kind, l.ItemType, l.Item, l.Quantity, l.Reason, l.HappenedOn, l.TakesBackId, l.RecordedAt,
                agreedBy = l.AgreedByContactId is Guid c ? named.GetValueOrDefault(c, "") : "",
                recordedBy = users.GetValueOrDefault(l.RecordedByUserId, ""),
                takenBack = taken.Contains(l.Id),
            }),
        };
    }
}
