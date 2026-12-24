using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Timeline notes; a note on a ServiceNow case is kept as a work-note request for review.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<TimelineNote>> GetNotesAsync(string? entityType, IReadOnlyCollection<string>? entityIds, CancellationToken ct = default)
    {
        var query = db.TimelineNotes.AsNoTracking().Where(n => n.ArchivedAt == null);
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(n => n.EntityType == entityType);
        if (entityIds is not null)
        {
            // An id that isn't a record id matches nothing (it used to drop the filter and return every note)
            var ids = entityIds.Select(id => Guid.TryParse(id, out var g) ? g : (Guid?)null).OfType<Guid>().ToList();
            query = query.Where(n => ids.Contains(n.EntityId));
        }

        var notes = await query.OrderByDescending(n => n.CreatedAt).ToListAsync(ct);
        var authorIds = notes.Where(n => n.AuthorUserId != null).Select(n => n.AuthorUserId!.Value).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => authorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        return notes.Select(n =>
        {
            SharedUser? author = n.AuthorUserId is Guid uid && users.TryGetValue(uid, out var u) ? u : null;
            return new TimelineNote
            {
                Id = n.Id.ToString(),
                EntityType = n.EntityType,
                EntityId = n.EntityId.ToString(),
                AuthorName = author?.FullName ?? (n.SourceApp == "automation" ? "Automation rule" : "Sync User"),
                AuthorRole = author?.AppRole ?? "ReadOnly",
                Body = n.Body,
                CreatedAt = NoteTime(n.CreatedAt),
                Attachments = DeserializeList<NoteAttachment>(n.AttachmentsJson)
            };
        }).ToList();
    }

    // With the zone, so the browser can show it in the reader's local time.
    private static string NoteTime(DateTimeOffset at)
        => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<TimelineNote> CreateNoteAsync(TimelineNote note, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(note.Id, out var parsed) ? parsed : Guid.NewGuid();
        var entityId = Guid.TryParse(note.EntityId, out var eid) ? eid : Guid.Empty;
        var now = DateTimeOffset.UtcNow;

        db.TimelineNotes.Add(new SharedTimelineNote
        {
            Id = id,
            EntityType = string.IsNullOrWhiteSpace(note.EntityType) ? "Account" : note.EntityType,
            EntityId = entityId,
            AuthorUserId = actor?.Id,
            SourceApp = "samsync",
            Body = note.Body,
            AttachmentsJson = JsonSerializer.Serialize(note.Attachments, JsonOptions),
            CreatedAt = now,
            UpdatedAt = now
        });

        await db.SaveChangesAsync(ct);

        if (string.Equals(note.EntityType, "Case", StringComparison.OrdinalIgnoreCase)
            && await db.Cases.AsNoTracking().FirstOrDefaultAsync(c => c.Id == entityId && c.ArchivedAt == null, ct) is { } linked
            && IsInServiceNow(linked))
        {
            // work_notes, never comments: ServiceNow shows comments to the customer
            await RecordServiceNowAsync(linked, "Update", $"samsync:case:{linked.Id:N}:note:{id:N}",
                new() { ["work_notes"] = $"{actor?.FullName ?? "Sync user"} (Sync): {note.Body}" }, ct);
        }

        note.Id = id.ToString();
        note.CreatedAt = NoteTime(now);
        // Same author as GetNotesAsync will show on reload.
        note.AuthorName = actor?.FullName ?? "Sync User";
        note.AuthorRole = actor?.AppRole ?? "ReadOnly";
        return note;
    }

    public async Task<NoteAttachment?> GetNoteAttachmentAsync(string noteId, string attachmentId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(noteId, out var id)) return null;
        var json = await db.TimelineNotes.AsNoTracking().Where(n => n.Id == id && n.ArchivedAt == null).Select(n => n.AttachmentsJson).FirstOrDefaultAsync(ct);
        return json is null ? null : DeserializeList<NoteAttachment>(json).FirstOrDefault(a => a.Id == attachmentId);
    }

    public async Task<NoteDeleteResult> DeleteNoteAsync(string id, string actorEmail, bool canDeleteAny, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var noteId)) return NoteDeleteResult.NotFound;
        var note = await db.TimelineNotes.FirstOrDefaultAsync(n => n.Id == noteId && n.ArchivedAt == null, ct);
        if (note is null) return NoteDeleteResult.NotFound;
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        if (!canDeleteAny && (actor is null || note.AuthorUserId != actor.Id)) return NoteDeleteResult.NotAllowed;

        var now = DateTimeOffset.UtcNow;
        note.ArchivedAt = now;
        note.UpdatedAt = now;
        AddAuditLog(actor?.Id, actorEmail, "NoteDeleted", "shared", "timeline_notes", note.Id, new { note.EntityType, note.EntityId, note.AuthorUserId }, now);
        await db.SaveChangesAsync(ct);
        return NoteDeleteResult.Deleted;
    }
}
