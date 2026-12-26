using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Issue #595: Admins manage shared email draft templates offered in Sync. Sync creates local drafts only and never sends email.
/// </summary>
[ApiController]
[Route("api/email-templates")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class EmailTemplatesController(IServiceProvider services) : ControllerBase
{
    public sealed record TemplatePayload(string? Name, string? Category, string? Subject, string? Body, bool? IsActive);

    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        if (services.GetService<PlatformDbContext>() is { } db)
        {
            var rows = await db.EmailTemplates.AsNoTracking()
                .OrderBy(t => t.Category).ThenBy(t => t.Name)
                .ToListAsync(ct);
            return Ok(rows.Select(Dto));
        }

        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            return Ok(store.EmailTemplates.OrderBy(t => t.Category).ThenBy(t => t.Name).Select(Dto).ToList());
        }
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] TemplatePayload payload, CancellationToken ct)
    {
        if (Validate(payload) is not { } valid)
            return BadRequest(new { error = ValidationError(payload) });

        var now = DateTimeOffset.UtcNow;
        var actorId = ActorId();
        var item = new SamEmailTemplate
        {
            Id = Guid.NewGuid(),
            Name = valid.Name,
            Category = valid.Category,
            Subject = valid.Subject,
            Body = valid.Body,
            IsActive = payload.IsActive ?? true,
            CreatedAt = now,
            UpdatedAt = now,
            UpdatedByUserId = actorId,
        };
        var audit = Audit("EmailTemplateCreated", item.Id, actorId, now, new { item.Name, item.Category, item.IsActive });

        if (services.GetService<PlatformDbContext>() is { } db)
        {
            db.EmailTemplates.Add(item);
            db.AuditLogs.Add(audit);
            await db.SaveChangesAsync(ct);
            return Created($"/api/email-templates/{item.Id}", Dto(item));
        }

        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            store.EmailTemplates.Add(item);
            store.AuditLogs.Insert(0, audit);
            return Created($"/api/email-templates/{item.Id}", Dto(item));
        }
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] TemplatePayload payload, CancellationToken ct)
    {
        if (Validate(payload) is not { } valid)
            return BadRequest(new { error = ValidationError(payload) });

        var now = DateTimeOffset.UtcNow;
        var actorId = ActorId();

        if (services.GetService<PlatformDbContext>() is { } db)
        {
            var item = await db.EmailTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
            if (item is null) return NotFound();

            var diff = ApplyUpdate(item, valid, payload.IsActive, actorId, now);
            db.AuditLogs.Add(Audit("EmailTemplateUpdated", id, actorId, now, diff));
            await db.SaveChangesAsync(ct);
            return Ok(Dto(item));
        }

        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            var item = store.EmailTemplates.FirstOrDefault(t => t.Id == id);
            if (item is null) return NotFound();

            var diff = ApplyUpdate(item, valid, payload.IsActive, actorId, now);
            store.AuditLogs.Insert(0, Audit("EmailTemplateUpdated", id, actorId, now, diff));
            return Ok(Dto(item));
        }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var actorId = ActorId();

        if (services.GetService<PlatformDbContext>() is { } db)
        {
            var item = await db.EmailTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
            if (item is null) return NotFound();

            db.EmailTemplates.Remove(item);
            db.AuditLogs.Add(Audit("EmailTemplateDeleted", id, actorId, now, new { item.Name, item.Category }));
            await db.SaveChangesAsync(ct);
            return NoContent();
        }

        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            var item = store.EmailTemplates.FirstOrDefault(t => t.Id == id);
            if (item is null) return NotFound();

            store.EmailTemplates.Remove(item);
            store.AuditLogs.Insert(0, Audit("EmailTemplateDeleted", id, actorId, now, new { item.Name, item.Category }));
            return NoContent();
        }
    }

    private static object ApplyUpdate(
        SamEmailTemplate item,
        (string Name, string Category, string Subject, string Body) valid,
        bool? isActive,
        Guid? actorId,
        DateTimeOffset now)
    {
        var before = new { item.Name, item.Category, item.Subject, item.IsActive };
        item.Name = valid.Name;
        item.Category = valid.Category;
        item.Subject = valid.Subject;
        item.Body = valid.Body;
        item.IsActive = isActive ?? item.IsActive;
        item.UpdatedAt = now;
        item.UpdatedByUserId = actorId;
        return new { from = before, to = new { item.Name, item.Category, item.Subject, item.IsActive } };
    }

    private Guid? ActorId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private static SharedAuditLog Audit(string action, Guid entityId, Guid? actorId, DateTimeOffset now, object diff) => new()
    {
        Id = Guid.NewGuid(),
        ActorUserId = actorId,
        SourceApp = "admin",
        Action = action,
        EntitySchema = "samsync",
        EntityTable = "email_templates",
        EntityId = entityId,
        DiffJson = JsonSerializer.Serialize(diff),
        OccurredAt = now,
    };

    private static (string Name, string Category, string Subject, string Body)? Validate(TemplatePayload payload)
    {
        var name = payload.Name?.Trim() ?? string.Empty;
        var category = payload.Category?.Trim() ?? string.Empty;
        var subject = payload.Subject?.Trim() ?? string.Empty;
        var body = payload.Body?.Trim() ?? string.Empty;
        if (name.Length is 0 or > SamEmailTemplate.MaxNameLength) return null;
        if (!SamEmailTemplate.ValidCategories.Contains(category, StringComparer.Ordinal)) return null;
        if (subject.Length is 0 or > SamEmailTemplate.MaxSubjectLength) return null;
        if (body.Length is 0 or > SamEmailTemplate.MaxBodyLength) return null;
        return (name, category, subject, body);
    }

    private static string ValidationError(TemplatePayload payload)
    {
        var name = payload.Name?.Trim() ?? string.Empty;
        var category = payload.Category?.Trim() ?? string.Empty;
        var subject = payload.Subject?.Trim() ?? string.Empty;
        var body = payload.Body?.Trim() ?? string.Empty;
        if (name.Length is 0 or > SamEmailTemplate.MaxNameLength)
            return $"Give a template name of up to {SamEmailTemplate.MaxNameLength} characters.";
        if (!SamEmailTemplate.ValidCategories.Contains(category, StringComparer.Ordinal))
            return $"Choose a category: {string.Join(", ", SamEmailTemplate.ValidCategories)}.";
        if (subject.Length is 0 or > SamEmailTemplate.MaxSubjectLength)
            return $"Give a subject of up to {SamEmailTemplate.MaxSubjectLength} characters.";
        return $"Give a body of up to {SamEmailTemplate.MaxBodyLength} characters.";
    }

    private static object Dto(SamEmailTemplate t) => new
    {
        id = t.Id,
        name = t.Name,
        category = t.Category,
        subject = t.Subject,
        body = t.Body,
        isActive = t.IsActive,
        createdAt = t.CreatedAt,
        updatedAt = t.UpdatedAt,
        updatedByUserId = t.UpdatedByUserId,
    };
}
