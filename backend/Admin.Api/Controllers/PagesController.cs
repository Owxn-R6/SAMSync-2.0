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

[ApiController]
[Route("api/pages")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class PagesController(IServiceProvider services) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const int MaxLayoutJsonBytes = 256 * 1024;

    public sealed record BuiltInRouteMeta(string RoutePath, string DefaultTitle, string DefaultDescription);

    public sealed record SavePageOverridePayload(
        string? AppKey,
        string RoutePath,
        string Title,
        string Description,
        string CustomHtml,
        string? LayoutJson = null);

    public sealed record SaveCustomPagePayload(
        string? AppKey,
        string Slug,
        string Title,
        string Description,
        string HtmlContent,
        string? LayoutJson = null);

    private static string? ValidateLayoutJson(string? raw, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (System.Text.Encoding.UTF8.GetByteCount(trimmed) > MaxLayoutJsonBytes)
        {
            error = "layoutJson exceeds the 256 KB limit.";
            return null;
        }
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
            {
                error = "layoutJson must be a JSON object or array.";
                return null;
            }
            return trimmed;
        }
        catch (JsonException)
        {
            error = "layoutJson must be valid JSON.";
            return null;
        }
    }

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<BuiltInRouteMeta>> BuiltInRoutes =
        new Dictionary<string, IReadOnlyList<BuiltInRouteMeta>>(StringComparer.OrdinalIgnoreCase)
        {
            ["samsync"] =
            [
                new("/", "Home", "Sync operational overview and priority triage"),
                new("/estate-health", "Estate Health", "Unified Dedicated/SPE servers, Snow SLM, and Snow Atlas estate overview"),
                new("/accounts", "Accounts", "Customer CRM profiles and managed service status"),
                new("/calendar", "Calendar", "Scheduled healthchecks, QBRs, and consultancy bookings"),
                new("/consultancy", "Consultancy", "Active consultancy projects and delivery milestones"),
                new("/tasks", "Consultancy Tasks", "Task board across consultancy engagements"),
                new("/documents", "Documents", "Healthcheck and Buildsheet documentation"),
                new("/reporting", "Reporting", "Renewal, consultancy, and commercial analytics"),
                new("/cases", "Cases", "ServiceNow, VendorEmail, and HOT support cases"),
                new("/mappings", "ServiceNow Mappings", "ServiceNow account crosswalk mappings"),
            ],
            ["orbit"] =
            [
                new("/", "ORBIT Home", "Live customer health, Snow Atlas, SLM, and Aternity overview"),
                new("/engagement", "Customer Engagement", "Engagement scoring, plans, and outcomes"),
                new("/commercial", "Commercial & Renewals", "License usage vs entitlement and renewal risk"),
                new("/tech-health", "Technical Health", "Platform check diagnostics and Amber/Red signals"),
                new("/cases", "Customer Cases", "Support case trends and Flexera vendor alerts"),
            ],
        };

    private Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private string CurrentActorName()
        => User.Identity?.Name ?? User.FindFirstValue(ClaimTypes.Email) ?? "Admin";

    private static string NormalizeAppKey(string? raw)
        => string.Equals(raw?.Trim(), "orbit", StringComparison.OrdinalIgnoreCase) ? "orbit" : "samsync";

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? app, CancellationToken ct)
    {
        var appKey = NormalizeAppKey(app);
        var builtIn = BuiltInRoutes[appKey];
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var ovs = store.PageOverrides
                    .Where(o => o.AppKey == appKey)
                    .ToDictionary(o => o.RoutePath, o => new
                    {
                        appKey = o.AppKey,
                        routePath = o.RoutePath,
                        title = o.Title,
                        description = o.Description,
                        customHtml = o.CustomHtml,
                        layoutJson = o.LayoutJson,
                        updatedBy = o.UpdatedBy,
                        updatedAt = o.UpdatedAt.ToString("O"),
                    });

                var cps = store.CustomPages
                    .Where(c => c.AppKey == appKey)
                    .OrderBy(c => c.Title)
                    .Select(c => new
                    {
                        appKey = c.AppKey,
                        slug = c.Slug,
                        title = c.Title,
                        description = c.Description,
                        htmlContent = c.HtmlContent,
                        layoutJson = c.LayoutJson,
                        updatedBy = c.UpdatedBy,
                        updatedAt = c.UpdatedAt.ToString("O"),
                    })
                    .ToList();

                return Ok(new { appKey, builtInRoutes = builtIn, overrides = ovs, customPages = cps });
            }
        }

        var overrides = await db.SharedPageOverrides.AsNoTracking()
            .Where(o => o.AppKey == appKey)
            .ToDictionaryAsync(
                o => o.RoutePath,
                o => new
                {
                    appKey = o.AppKey,
                    routePath = o.RoutePath,
                    title = o.Title,
                    description = o.Description,
                    customHtml = o.CustomHtml,
                    layoutJson = o.LayoutJson,
                    updatedBy = o.UpdatedBy,
                    updatedAt = o.UpdatedAt.ToString("O"),
                },
                ct);

        var customPages = await db.SharedCustomPages.AsNoTracking()
            .Where(c => c.AppKey == appKey)
            .OrderBy(c => c.Title)
            .Select(c => new
            {
                appKey = c.AppKey,
                slug = c.Slug,
                title = c.Title,
                description = c.Description,
                htmlContent = c.HtmlContent,
                layoutJson = c.LayoutJson,
                updatedBy = c.UpdatedBy,
                updatedAt = c.UpdatedAt.ToString("O"),
            })
            .ToListAsync(ct);

        return Ok(new { appKey, builtInRoutes = builtIn, overrides, customPages });
    }

    [HttpPut("overrides")]
    public async Task<IActionResult> SaveOverride([FromBody] SavePageOverridePayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.RoutePath))
        {
            return BadRequest(new { error = "routePath is required." });
        }

        var layoutJson = ValidateLayoutJson(payload.LayoutJson, out var layoutError);
        if (layoutError is not null)
        {
            return BadRequest(new { error = layoutError });
        }

        var appKey = NormalizeAppKey(payload.AppKey);
        var routePath = payload.RoutePath.Trim();
        var updatedBy = CurrentActorName();
        var now = DateTimeOffset.UtcNow;

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.PageOverrides.FirstOrDefault(o => o.AppKey == appKey && o.RoutePath == routePath);
                if (mem is null)
                {
                    mem = new SharedPageOverride { AppKey = appKey, RoutePath = routePath };
                    store.PageOverrides.Add(mem);
                }

                mem.Title = payload.Title?.Trim() ?? string.Empty;
                mem.Description = payload.Description?.Trim() ?? string.Empty;
                mem.CustomHtml = payload.CustomHtml ?? string.Empty;
                mem.LayoutJson = layoutJson;
                mem.UpdatedBy = updatedBy;
                mem.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "PageOverrideSaved",
                    EntitySchema = "shared",
                    EntityTable = "page_overrides",
                    DiffJson = JsonSerializer.Serialize(new { appKey, routePath, updatedBy }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(new
                {
                    appKey = mem.AppKey,
                    routePath = mem.RoutePath,
                    title = mem.Title,
                    description = mem.Description,
                    customHtml = mem.CustomHtml,
                    layoutJson = mem.LayoutJson,
                    updatedBy = mem.UpdatedBy,
                    updatedAt = mem.UpdatedAt.ToString("O"),
                });
            }
        }

        var entity = await db.SharedPageOverrides
            .FirstOrDefaultAsync(o => o.AppKey == appKey && o.RoutePath == routePath, ct);
        if (entity is null)
        {
            entity = new SharedPageOverride { AppKey = appKey, RoutePath = routePath };
            db.SharedPageOverrides.Add(entity);
        }

        entity.Title = payload.Title?.Trim() ?? string.Empty;
        entity.Description = payload.Description?.Trim() ?? string.Empty;
        entity.CustomHtml = payload.CustomHtml ?? string.Empty;
        entity.LayoutJson = layoutJson;
        entity.UpdatedBy = updatedBy;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PageOverrideSaved",
            EntitySchema = "shared",
            EntityTable = "page_overrides",
            DiffJson = JsonSerializer.Serialize(new { appKey, routePath, updatedBy }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            appKey = entity.AppKey,
            routePath = entity.RoutePath,
            title = entity.Title,
            description = entity.Description,
            customHtml = entity.CustomHtml,
            layoutJson = entity.LayoutJson,
            updatedBy = entity.UpdatedBy,
            updatedAt = entity.UpdatedAt.ToString("O"),
        });
    }

    [HttpDelete("overrides")]
    public async Task<IActionResult> DeleteOverride([FromQuery] string? appKey, [FromQuery] string routePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(routePath))
        {
            return BadRequest(new { error = "routePath query parameter is required." });
        }

        var normalizedApp = NormalizeAppKey(appKey);
        var key = routePath.Trim();
        var now = DateTimeOffset.UtcNow;

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var removed = store.PageOverrides.RemoveAll(o => o.AppKey == normalizedApp && o.RoutePath == key) > 0;
                return removed ? NoContent() : NotFound();
            }
        }

        var entity = await db.SharedPageOverrides
            .FirstOrDefaultAsync(o => o.AppKey == normalizedApp && o.RoutePath == key, ct);
        if (entity is null) return NotFound();

        db.SharedPageOverrides.Remove(entity);

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "PageOverrideReset",
            EntitySchema = "shared",
            EntityTable = "page_overrides",
            DiffJson = JsonSerializer.Serialize(new { appKey = normalizedApp, routePath = key }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("custom")]
    public async Task<IActionResult> SaveCustomPage([FromBody] SaveCustomPagePayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Slug) || string.IsNullOrWhiteSpace(payload.Title))
        {
            return BadRequest(new { error = "slug and title are required." });
        }

        var layoutJson = ValidateLayoutJson(payload.LayoutJson, out var layoutError);
        if (layoutError is not null)
        {
            return BadRequest(new { error = layoutError });
        }

        var appKey = NormalizeAppKey(payload.AppKey);
        var slug = payload.Slug.Trim().ToLowerInvariant();
        var updatedBy = CurrentActorName();
        var now = DateTimeOffset.UtcNow;

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.CustomPages.FirstOrDefault(p => p.AppKey == appKey && p.Slug == slug);
                if (mem is null)
                {
                    mem = new SharedCustomPage { AppKey = appKey, Slug = slug };
                    store.CustomPages.Add(mem);
                }

                mem.Title = payload.Title.Trim();
                mem.Description = payload.Description?.Trim() ?? string.Empty;
                mem.HtmlContent = payload.HtmlContent ?? string.Empty;
                mem.LayoutJson = layoutJson;
                mem.UpdatedBy = updatedBy;
                mem.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "CustomPageSaved",
                    EntitySchema = "shared",
                    EntityTable = "custom_pages",
                    DiffJson = JsonSerializer.Serialize(new { appKey, slug, mem.Title }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(new
                {
                    appKey = mem.AppKey,
                    slug = mem.Slug,
                    title = mem.Title,
                    description = mem.Description,
                    htmlContent = mem.HtmlContent,
                    layoutJson = mem.LayoutJson,
                    updatedBy = mem.UpdatedBy,
                    updatedAt = mem.UpdatedAt.ToString("O"),
                });
            }
        }

        var entity = await db.SharedCustomPages
            .FirstOrDefaultAsync(p => p.AppKey == appKey && p.Slug == slug, ct);
        if (entity is null)
        {
            entity = new SharedCustomPage { AppKey = appKey, Slug = slug };
            db.SharedCustomPages.Add(entity);
        }

        entity.Title = payload.Title.Trim();
        entity.Description = payload.Description?.Trim() ?? string.Empty;
        entity.HtmlContent = payload.HtmlContent ?? string.Empty;
        entity.LayoutJson = layoutJson;
        entity.UpdatedBy = updatedBy;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "CustomPageSaved",
            EntitySchema = "shared",
            EntityTable = "custom_pages",
            DiffJson = JsonSerializer.Serialize(new { appKey, slug, entity.Title }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            appKey = entity.AppKey,
            slug = entity.Slug,
            title = entity.Title,
            description = entity.Description,
            htmlContent = entity.HtmlContent,
            layoutJson = entity.LayoutJson,
            updatedBy = entity.UpdatedBy,
            updatedAt = entity.UpdatedAt.ToString("O"),
        });
    }

    [HttpDelete("custom/{appKey}/{slug}")]
    public async Task<IActionResult> DeleteCustomPage(string appKey, string slug, CancellationToken ct)
    {
        var normalizedApp = NormalizeAppKey(appKey);
        var cleanSlug = slug.Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var removed = store.CustomPages.RemoveAll(p => p.AppKey == normalizedApp && p.Slug == cleanSlug) > 0;
                return removed ? NoContent() : NotFound();
            }
        }

        var entity = await db.SharedCustomPages
            .FirstOrDefaultAsync(p => p.AppKey == normalizedApp && p.Slug == cleanSlug, ct);
        if (entity is null) return NotFound();

        db.SharedCustomPages.Remove(entity);

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "CustomPageDeleted",
            EntitySchema = "shared",
            EntityTable = "custom_pages",
            DiffJson = JsonSerializer.Serialize(new { appKey = normalizedApp, slug = cleanSlug }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
