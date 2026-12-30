using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Admin.Api.Auth;
using Admin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/document-studio")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed partial class DocumentStudioController(
    IServiceProvider services,
    DocumentDataResolver dataResolver,
    DocumentHtmlRenderer htmlRenderer,
    IPdfRenderer pdfRenderer,
    IDocumentBlobStore blobStore) : ControllerBase
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> AllowedSectionVariants = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shared", "Healthcheck", "BuildSheet", "Consultancy", "Orbit"
    };

    private static readonly HashSet<string> AllowedDocumentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Classic Snow Healthcheck",
        "Classic Snow BuildSheet",
        "Atlas Healthcheck",
        "Atlas Buildsheet",
        "Standard Consultancy",
        "Statement of Work",
        "ORBIT QBR Pack",
        "Custom"
    };

    private static readonly HashSet<string> AllowedTargetApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "samsync", "orbit", "shared"
    };

    private static readonly HashSet<string> AllowedTemplateStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Draft", "Published", "Archived"
    };

    public sealed record SaveThemePayload(
        string? Slug,
        string Name,
        string? Description,
        string? PrimaryColor,
        string? SecondaryColor,
        string? AccentColor,
        string? TextColor,
        string? MutedColor,
        string? FontFamily,
        Guid? HeaderLogoAssetId,
        Guid? CoverBackgroundAssetId,
        string? CustomCss,
        string? HeaderHtml,
        string? FooterHtml,
        bool IsDefault = false,
        bool IsActive = true);

    public sealed record SaveSectionPayload(
        string? SectionKey,
        string ModuleKey,
        string? Variant,
        string Title,
        string? Description,
        int SortOrder = 0,
        string? LegacyTag = null,
        string? VisibilityRuleJson = null,
        VisibilityRule? VisibilityRule = null,
        string? BlocksJson = null,
        List<DocumentBlock>? Blocks = null,
        bool IsActive = true);

    public sealed record SaveTemplatePayload(
        string? TemplateKey,
        string Name,
        string? DocumentType,
        string? TargetApp,
        string? Description,
        Guid? ThemeId,
        string? Status,
        bool IsDefault = false,
        string? SchemaJson = null,
        DocumentTemplateSchema? Schema = null);

    public sealed record PreviewTemplatePayload(
        string? SchemaJson = null,
        DocumentTemplateSchema? Schema = null,
        Guid? ThemeId = null,
        Guid? AccountId = null,
        Guid? DocumentId = null,
        string? SourceApp = null,
        Dictionary<string, string>? CustomFields = null,
        Dictionary<string, bool>? Flags = null);

    private Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private string CurrentActorEmail()
        => User.FindFirstValue(ClaimTypes.Email)
           ?? User.Identity?.Name
           ?? "admin@softcat.com";

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex SlugCleanupRegex();

    private static string Slugify(string? input, string fallbackPrefix = "item")
    {
        var raw = (input ?? string.Empty).Trim().ToLowerInvariant();
        var cleaned = SlugCleanupRegex().Replace(raw, "-").Trim('-');
        return string.IsNullOrEmpty(cleaned)
            ? $"{fallbackPrefix}-{Guid.NewGuid().ToString("N")[..6]}"
            : cleaned;
    }

    private static string NormalizeCanonical(string input, HashSet<string> allowed, string fallback)
    {
        var match = allowed.FirstOrDefault(a => a.Equals(input.Trim(), StringComparison.OrdinalIgnoreCase));
        return match ?? fallback;
    }

    private static void AddAudit(
        SamSyncDbContext? db,
        AdminInMemoryStore? store,
        Guid? actorId,
        string action,
        string entityTable,
        Guid? entityId,
        object diff)
    {
        var entry = new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "admin",
            Action = action,
            EntitySchema = "shared",
            EntityTable = entityTable,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(diff, WebJson),
            OccurredAt = DateTimeOffset.UtcNow,
        };

        if (db is not null)
        {
            db.AuditLogs.Add(entry);
        }
        else
        {
            store?.AuditLogs.Insert(0, entry);
        }
    }

    // -------------------------------------------------------------------------
    // 1. Variable & Account Catalog
    // -------------------------------------------------------------------------

    [HttpGet("variables")]
    public IActionResult GetVariables()
        => Ok(DocumentDataResolver.GetVariableCatalog());

    // Read only: the clause library ships with the code (#202).
    [HttpGet("clause-library")]
    public IActionResult GetClauseLibrary()
        => Ok(new { clauses = SowClauseLibrary.Load().Clauses });

    [HttpGet("accounts")]
    [LiveDataOnly]
    public async Task<IActionResult> GetAccounts(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                return Ok(new
                {
                    accounts = store.Accounts.Select(a => new
                    {
                        id = a.Id,
                        name = a.Name,
                        code = a.SoftcatAcctCode
                    }).ToList()
                });
            }
        }

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.IsActive)
            .OrderBy(a => a.Name)
            .Take(200)
            .Select(a => new { id = a.Id, name = a.Name, code = a.SoftcatAcctCode })
            .ToListAsync(ct);

        return Ok(new { accounts });
    }

    // -------------------------------------------------------------------------
    // 2. Brand Themes CRUD
    // -------------------------------------------------------------------------

    [HttpGet("themes")]
    public async Task<IActionResult> ListThemes(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                return Ok(new
                {
                    themes = store.DocumentThemes
                        .Where(t => t.ArchivedAt == null)
                        .OrderByDescending(t => t.IsDefault)
                        .ThenBy(t => t.Name)
                        .Select(ToThemeDto)
                        .ToList()
                });
            }
        }

        var themes = await db.DocumentThemes.AsNoTracking()
            .Where(t => t.ArchivedAt == null)
            .OrderByDescending(t => t.IsDefault)
            .ThenBy(t => t.Name)
            .ToListAsync(ct);

        return Ok(new { themes = themes.Select(ToThemeDto).ToList() });
    }

    [HttpPost("themes")]
    public async Task<IActionResult> CreateTheme([FromBody] SaveThemePayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Name))
        {
            return BadRequest(new { error = "Theme name is required." });
        }

        var slug = Slugify(string.IsNullOrWhiteSpace(payload.Slug) ? payload.Name : payload.Slug, "theme");
        var now = DateTimeOffset.UtcNow;
        var entity = new DocumentTheme
        {
            Id = Guid.NewGuid(),
            Slug = slug,
            Name = payload.Name.Trim(),
            Description = payload.Description?.Trim() ?? string.Empty,
            PrimaryColor = NormalizeColor(payload.PrimaryColor, "#6b3f6b"),
            SecondaryColor = NormalizeColor(payload.SecondaryColor, "#4a254a"),
            AccentColor = NormalizeColor(payload.AccentColor, "#8b5a8b"),
            TextColor = NormalizeColor(payload.TextColor, "#1f2937"),
            MutedColor = NormalizeColor(payload.MutedColor, "#555555"),
            FontFamily = string.IsNullOrWhiteSpace(payload.FontFamily)
                ? "\"Avenir Next LT Pro\", \"Segoe UI\", Arial, sans-serif"
                : payload.FontFamily.Trim(),
            HeaderLogoAssetId = payload.HeaderLogoAssetId,
            CoverBackgroundAssetId = payload.CoverBackgroundAssetId,
            CustomCss = HtmlSanitizer.SanitizeCss(payload.CustomCss),
            HeaderHtml = HtmlSanitizer.Sanitize(payload.HeaderHtml),
            FooterHtml = HtmlSanitizer.Sanitize(payload.FooterHtml),
            IsDefault = payload.IsDefault,
            IsActive = payload.IsActive,
            CreatedAt = now,
            CreatedByUserId = CurrentAdminId(),
            UpdatedAt = now,
            UpdatedByUserId = CurrentAdminId(),
        };

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                if (store.DocumentThemes.Any(t => t.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase) && t.ArchivedAt == null))
                {
                    return Conflict(new { error = $"Theme slug '{slug}' already exists." });
                }

                if (entity.IsDefault)
                {
                    foreach (var t in store.DocumentThemes) t.IsDefault = false;
                }

                store.DocumentThemes.Add(entity);
                AddAudit(null, store, CurrentAdminId(), "DocumentThemeCreated", "document_themes", entity.Id, new { entity.Slug, entity.Name, entity.PrimaryColor });
                return Created($"/api/document-studio/themes/{entity.Id}", ToThemeDto(entity));
            }
        }

        if (await db.DocumentThemes.AnyAsync(t => t.Slug == slug, ct))
        {
            return Conflict(new { error = $"Theme slug '{slug}' already exists." });
        }

        if (entity.IsDefault)
        {
            await db.DocumentThemes.Where(t => t.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDefault, false), ct);
        }

        db.DocumentThemes.Add(entity);
        AddAudit(db, null, CurrentAdminId(), "DocumentThemeCreated", "document_themes", entity.Id, new { entity.Slug, entity.Name, entity.PrimaryColor });
        await db.SaveChangesAsync(ct);

        return Created($"/api/document-studio/themes/{entity.Id}", ToThemeDto(entity));
    }

    [HttpPut("themes/{id:guid}")]
    public async Task<IActionResult> UpdateTheme(Guid id, [FromBody] SaveThemePayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Name))
        {
            return BadRequest(new { error = "Theme name is required." });
        }

        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.DocumentThemes.FirstOrDefault(t => t.Id == id && t.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Theme not found." });

                var nextSlug = string.IsNullOrWhiteSpace(payload.Slug) ? mem.Slug : Slugify(payload.Slug, "theme");
                if (!nextSlug.Equals(mem.Slug, StringComparison.OrdinalIgnoreCase) &&
                    store.DocumentThemes.Any(t => t.Id != id && t.Slug.Equals(nextSlug, StringComparison.OrdinalIgnoreCase) && t.ArchivedAt == null))
                {
                    return Conflict(new { error = $"Theme slug '{nextSlug}' already exists." });
                }

                if (payload.IsDefault)
                {
                    foreach (var t in store.DocumentThemes) t.IsDefault = false;
                }

                ApplyThemeUpdates(mem, payload, nextSlug, CurrentAdminId(), now);
                AddAudit(null, store, CurrentAdminId(), "DocumentThemeUpdated", "document_themes", mem.Id, new { mem.Slug, mem.Name, mem.PrimaryColor });
                return Ok(ToThemeDto(mem));
            }
        }

        var entity = await db.DocumentThemes.FirstOrDefaultAsync(t => t.Id == id && t.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Theme not found." });

        var slug = string.IsNullOrWhiteSpace(payload.Slug) ? entity.Slug : Slugify(payload.Slug, "theme");
        if (!slug.Equals(entity.Slug, StringComparison.OrdinalIgnoreCase) &&
            await db.DocumentThemes.AnyAsync(t => t.Id != id && t.Slug == slug, ct))
        {
            return Conflict(new { error = $"Theme slug '{slug}' already exists." });
        }

        if (payload.IsDefault)
        {
            await db.DocumentThemes.Where(t => t.Id != id && t.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDefault, false), ct);
        }

        ApplyThemeUpdates(entity, payload, slug, CurrentAdminId(), now);
        AddAudit(db, null, CurrentAdminId(), "DocumentThemeUpdated", "document_themes", entity.Id, new { entity.Slug, entity.Name, entity.PrimaryColor });
        await db.SaveChangesAsync(ct);

        return Ok(ToThemeDto(entity));
    }

    [HttpDelete("themes/{id:guid}")]
    public async Task<IActionResult> DeleteTheme(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.DocumentThemes.FirstOrDefault(t => t.Id == id && t.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Theme not found." });
                if (mem.IsDefault) return BadRequest(new { error = "Cannot delete the default brand theme." });

                mem.ArchivedAt = now;
                mem.IsActive = false;
                mem.UpdatedAt = now;
                AddAudit(null, store, CurrentAdminId(), "DocumentThemeDeleted", "document_themes", mem.Id, new { mem.Slug, mem.Name });
                return NoContent();
            }
        }

        var entity = await db.DocumentThemes.FirstOrDefaultAsync(t => t.Id == id && t.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Theme not found." });
        if (entity.IsDefault) return BadRequest(new { error = "Cannot delete the default brand theme." });

        entity.ArchivedAt = now;
        entity.IsActive = false;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();
        AddAudit(db, null, CurrentAdminId(), "DocumentThemeDeleted", "document_themes", entity.Id, new { entity.Slug, entity.Name });
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    // -------------------------------------------------------------------------
    // 3. Raster Brand Assets (PNG / JPEG / WEBP only, max 2 MB, SVG blocked)
    // -------------------------------------------------------------------------

    [HttpGet("assets")]
    public async Task<IActionResult> ListAssets(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                return Ok(new
                {
                    assets = store.DocumentAssets
                        .Where(a => a.ArchivedAt == null)
                        .OrderBy(a => a.Name)
                        .Select(ToAssetDto)
                        .ToList()
                });
            }
        }

        var assets = await db.DocumentAssets.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .OrderBy(a => a.Name)
            .Select(a => new
            {
                id = a.Id,
                assetKey = a.AssetKey,
                name = a.Name,
                fileName = a.FileName,
                contentType = a.ContentType,
                sizeBytes = a.SizeBytes,
                sha256 = a.Sha256,
                widthPx = a.WidthPx,
                heightPx = a.HeightPx,
                createdAt = a.CreatedAt.ToString("O"),
                rawUrl = $"/api/document-studio/assets/{a.Id}/raw"
            })
            .ToListAsync(ct);

        return Ok(new { assets });
    }

    [HttpGet("assets/{id:guid}/raw")]
    public async Task<IActionResult> GetAssetRaw(Guid id, CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        DocumentAsset? asset;
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                asset = store.DocumentAssets.FirstOrDefault(a => a.Id == id && a.ArchivedAt == null);
            }
        }
        else
        {
            asset = await db.DocumentAssets.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == id && a.ArchivedAt == null, ct);
        }

        if (asset is null)
        {
            return NotFound(new { error = "Asset not found." });
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(asset.ContentBytes, asset.ContentType);
    }

    [HttpPost("assets")]
    [RequestSizeLimit(2_500_000)]
    public async Task<IActionResult> UploadAsset(
        IFormFile? file,
        [FromForm] string? name,
        [FromForm] string? assetKey,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = "An image file (PNG, JPEG, or WEBP) is required." });
        }

        var fileName = Path.GetFileName(file.FileName ?? "asset.png");
        if (fileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".svgz", StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(file.ContentType) && file.ContentType.Contains("svg", StringComparison.OrdinalIgnoreCase)))
        {
            return BadRequest(new { error = "SVG images are disallowed for security reasons. Upload PNG, JPEG, or WEBP." });
        }

        if (file.Length > HtmlSanitizer.MaxRasterAssetBytes)
        {
            return BadRequest(new
            {
                error = $"Image size {file.Length} bytes exceeds maximum allowed {HtmlSanitizer.MaxRasterAssetBytes} bytes (2 MB)."
            });
        }

        // Pre-read cap so a spoofed Content-Length cannot allocate unbounded memory
        byte[] bytes;
        await using (var stream = file.OpenReadStream())
        {
            using var ms = new MemoryStream();
            var buffer = new byte[16384];
            var totalRead = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                totalRead += read;
                if (totalRead > HtmlSanitizer.MaxRasterAssetBytes)
                {
                    return BadRequest(new
                    {
                        error = $"Image payload exceeds maximum allowed {HtmlSanitizer.MaxRasterAssetBytes} bytes (2 MB)."
                    });
                }
                ms.Write(buffer, 0, read);
            }
            bytes = ms.ToArray();
        }

        if (!HtmlSanitizer.ValidateRasterImage(bytes, file.ContentType, out var detectedContentType, out var validationError))
        {
            return BadRequest(new { error = validationError ?? "Invalid raster image payload." });
        }

        var displayName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(fileName) : name.Trim();
        var key = Slugify(string.IsNullOrWhiteSpace(assetKey) ? displayName : assetKey, "asset");
        var (widthPx, heightPx) = TryReadPngDimensions(bytes, detectedContentType);
        var now = DateTimeOffset.UtcNow;

        var entity = new DocumentAsset
        {
            Id = Guid.NewGuid(),
            AssetKey = key,
            Name = displayName,
            FileName = fileName,
            ContentType = detectedContentType,
            SizeBytes = bytes.Length,
            Sha256 = HtmlSanitizer.ComputeSha256Hex(bytes),
            WidthPx = widthPx,
            HeightPx = heightPx,
            ContentBytes = bytes,
            CreatedAt = now,
            CreatedByUserId = CurrentAdminId(),
            UpdatedAt = now
        };

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                if (store.DocumentAssets.Any(a => a.AssetKey.Equals(key, StringComparison.OrdinalIgnoreCase) && a.ArchivedAt == null))
                {
                    entity.AssetKey = $"{key}-{Guid.NewGuid().ToString("N")[..4]}";
                }
                store.DocumentAssets.Add(entity);
                AddAudit(null, store, CurrentAdminId(), "DocumentAssetUploaded", "document_assets", entity.Id, new
                {
                    entity.AssetKey,
                    entity.FileName,
                    entity.ContentType,
                    entity.SizeBytes,
                    entity.Sha256
                });
                return Created($"/api/document-studio/assets/{entity.Id}", ToAssetDto(entity));
            }
        }

        if (await db.DocumentAssets.AnyAsync(a => a.AssetKey == key, ct))
        {
            entity.AssetKey = $"{key}-{Guid.NewGuid().ToString("N")[..4]}";
        }

        db.DocumentAssets.Add(entity);
        AddAudit(db, null, CurrentAdminId(), "DocumentAssetUploaded", "document_assets", entity.Id, new
        {
            entity.AssetKey,
            entity.FileName,
            entity.ContentType,
            entity.SizeBytes,
            entity.Sha256
        });
        await db.SaveChangesAsync(ct);

        return Created($"/api/document-studio/assets/{entity.Id}", ToAssetDto(entity));
    }

    [HttpDelete("assets/{id:guid}")]
    public async Task<IActionResult> DeleteAsset(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.DocumentAssets.FirstOrDefault(a => a.Id == id && a.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Asset not found." });
                mem.ArchivedAt = now;
                mem.UpdatedAt = now;
                AddAudit(null, store, CurrentAdminId(), "DocumentAssetDeleted", "document_assets", mem.Id, new { mem.AssetKey, mem.FileName });
                return NoContent();
            }
        }

        var entity = await db.DocumentAssets.FirstOrDefaultAsync(a => a.Id == id && a.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Asset not found." });

        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        AddAudit(db, null, CurrentAdminId(), "DocumentAssetDeleted", "document_assets", entity.Id, new { entity.AssetKey, entity.FileName });
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    // -------------------------------------------------------------------------
    // 4. Reusable Section Library CRUD
    // -------------------------------------------------------------------------

    [HttpGet("sections")]
    public async Task<IActionResult> ListSections(
        [FromQuery] string? moduleKey,
        [FromQuery] string? variant,
        [FromQuery] string? search,
        CancellationToken ct)
    {
        List<DocumentSectionBlock> items;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                items = [.. store.DocumentSectionBlocks.Where(s => s.ArchivedAt == null)];
            }
        }
        else
        {
            items = await db.DocumentSectionBlocks.AsNoTracking()
                .Where(s => s.ArchivedAt == null)
                .ToListAsync(ct);
        }

        IEnumerable<DocumentSectionBlock> query = items;
        if (!string.IsNullOrWhiteSpace(moduleKey))
        {
            query = query.Where(s => s.ModuleKey.Equals(moduleKey.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(variant))
        {
            query = query.Where(s => s.Variant.Equals(variant.Trim(), StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(s =>
                s.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                s.SectionKey.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                s.ModuleKey.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (s.LegacyTag?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var ordered = query
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.ModuleKey)
            .ThenBy(s => s.Title)
            .Select(ToSectionDto)
            .ToList();

        return Ok(new { sections = ordered });
    }

    [HttpPost("sections")]
    public async Task<IActionResult> CreateSection([FromBody] SaveSectionPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Title) || string.IsNullOrWhiteSpace(payload.ModuleKey))
        {
            return BadRequest(new { error = "Section title and moduleKey are required." });
        }

        var variant = NormalizeCanonical(payload.Variant ?? "Shared", AllowedSectionVariants, string.Empty);
        if (string.IsNullOrEmpty(variant))
        {
            return BadRequest(new { error = $"Invalid variant '{payload.Variant}'. Allowed: Shared, Healthcheck, BuildSheet, Consultancy, Orbit." });
        }

        var sectionKey = Slugify(string.IsNullOrWhiteSpace(payload.SectionKey) ? payload.Title : payload.SectionKey, "section");
        var visibilityRule = payload.VisibilityRule ?? DocumentSchemaJson.DeserializeVisibilityRule(payload.VisibilityRuleJson);
        var blocks = SanitizeBlocks(payload.Blocks ?? DocumentSchemaJson.DeserializeBlocks(payload.BlocksJson));
        var now = DateTimeOffset.UtcNow;
        var ruleError = ShowWhenRule.ValidateBlocks(blocks, "Section");
        if (ruleError is not null) return BadRequest(new { error = ruleError });

        var entity = new DocumentSectionBlock
        {
            Id = Guid.NewGuid(),
            SectionKey = sectionKey,
            ModuleKey = payload.ModuleKey.Trim(),
            Variant = variant,
            Title = payload.Title.Trim(),
            Description = payload.Description?.Trim() ?? string.Empty,
            SortOrder = payload.SortOrder,
            LegacyTag = string.IsNullOrWhiteSpace(payload.LegacyTag) ? null : payload.LegacyTag.Trim(),
            VisibilityRuleJson = DocumentSchemaJson.SerializeVisibilityRule(visibilityRule),
            BlocksJson = DocumentSchemaJson.SerializeBlocks(blocks),
            IsSystem = false,
            IsActive = payload.IsActive,
            CreatedAt = now,
            CreatedByUserId = CurrentAdminId(),
            UpdatedAt = now,
            UpdatedByUserId = CurrentAdminId(),
        };

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                if (store.DocumentSectionBlocks.Any(s => s.SectionKey.Equals(sectionKey, StringComparison.OrdinalIgnoreCase) && s.ArchivedAt == null))
                {
                    return Conflict(new { error = $"Section key '{sectionKey}' already exists." });
                }

                store.DocumentSectionBlocks.Add(entity);
                AddAudit(null, store, CurrentAdminId(), "DocumentSectionCreated", "document_section_blocks", entity.Id, new { entity.SectionKey, entity.ModuleKey, entity.Variant, entity.Title });
                return Created($"/api/document-studio/sections/{entity.Id}", ToSectionDto(entity));
            }
        }

        if (await db.DocumentSectionBlocks.AnyAsync(s => s.SectionKey == sectionKey, ct))
        {
            return Conflict(new { error = $"Section key '{sectionKey}' already exists." });
        }

        db.DocumentSectionBlocks.Add(entity);
        AddAudit(db, null, CurrentAdminId(), "DocumentSectionCreated", "document_section_blocks", entity.Id, new { entity.SectionKey, entity.ModuleKey, entity.Variant, entity.Title });
        await db.SaveChangesAsync(ct);

        return Created($"/api/document-studio/sections/{entity.Id}", ToSectionDto(entity));
    }

    [HttpPut("sections/{id:guid}")]
    public async Task<IActionResult> UpdateSection(Guid id, [FromBody] SaveSectionPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Title) || string.IsNullOrWhiteSpace(payload.ModuleKey))
        {
            return BadRequest(new { error = "Section title and moduleKey are required." });
        }

        var variant = NormalizeCanonical(payload.Variant ?? "Shared", AllowedSectionVariants, string.Empty);
        if (string.IsNullOrEmpty(variant))
        {
            return BadRequest(new { error = $"Invalid variant '{payload.Variant}'." });
        }

        var visibilityRule = payload.VisibilityRule ?? DocumentSchemaJson.DeserializeVisibilityRule(payload.VisibilityRuleJson);
        var blocks = SanitizeBlocks(payload.Blocks ?? DocumentSchemaJson.DeserializeBlocks(payload.BlocksJson));
        var now = DateTimeOffset.UtcNow;
        var ruleError = ShowWhenRule.ValidateBlocks(blocks, "Section");
        if (ruleError is not null) return BadRequest(new { error = ruleError });

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.DocumentSectionBlocks.FirstOrDefault(s => s.Id == id && s.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Section not found." });

                var nextKey = string.IsNullOrWhiteSpace(payload.SectionKey) ? mem.SectionKey : Slugify(payload.SectionKey, "section");
                if (!nextKey.Equals(mem.SectionKey, StringComparison.OrdinalIgnoreCase) &&
                    store.DocumentSectionBlocks.Any(s => s.Id != id && s.SectionKey.Equals(nextKey, StringComparison.OrdinalIgnoreCase) && s.ArchivedAt == null))
                {
                    return Conflict(new { error = $"Section key '{nextKey}' already exists." });
                }

                mem.SectionKey = nextKey;
                mem.ModuleKey = payload.ModuleKey.Trim();
                mem.Variant = variant;
                mem.Title = payload.Title.Trim();
                mem.Description = payload.Description?.Trim() ?? string.Empty;
                mem.SortOrder = payload.SortOrder;
                mem.LegacyTag = string.IsNullOrWhiteSpace(payload.LegacyTag) ? null : payload.LegacyTag.Trim();
                mem.VisibilityRuleJson = DocumentSchemaJson.SerializeVisibilityRule(visibilityRule);
                mem.BlocksJson = DocumentSchemaJson.SerializeBlocks(blocks);
                mem.IsActive = payload.IsActive;
                mem.UpdatedAt = now;
                mem.UpdatedByUserId = CurrentAdminId();

                AddAudit(null, store, CurrentAdminId(), "DocumentSectionUpdated", "document_section_blocks", mem.Id, new { mem.SectionKey, mem.Title, blockCount = blocks.Count });
                return Ok(ToSectionDto(mem));
            }
        }

        var entity = await db.DocumentSectionBlocks.FirstOrDefaultAsync(s => s.Id == id && s.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Section not found." });

        var key = string.IsNullOrWhiteSpace(payload.SectionKey) ? entity.SectionKey : Slugify(payload.SectionKey, "section");
        if (!key.Equals(entity.SectionKey, StringComparison.OrdinalIgnoreCase) &&
            await db.DocumentSectionBlocks.AnyAsync(s => s.Id != id && s.SectionKey == key, ct))
        {
            return Conflict(new { error = $"Section key '{key}' already exists." });
        }

        entity.SectionKey = key;
        entity.ModuleKey = payload.ModuleKey.Trim();
        entity.Variant = variant;
        entity.Title = payload.Title.Trim();
        entity.Description = payload.Description?.Trim() ?? string.Empty;
        entity.SortOrder = payload.SortOrder;
        entity.LegacyTag = string.IsNullOrWhiteSpace(payload.LegacyTag) ? null : payload.LegacyTag.Trim();
        entity.VisibilityRuleJson = DocumentSchemaJson.SerializeVisibilityRule(visibilityRule);
        entity.BlocksJson = DocumentSchemaJson.SerializeBlocks(blocks);
        entity.IsActive = payload.IsActive;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();

        AddAudit(db, null, CurrentAdminId(), "DocumentSectionUpdated", "document_section_blocks", entity.Id, new { entity.SectionKey, entity.Title, blockCount = blocks.Count });
        await db.SaveChangesAsync(ct);

        return Ok(ToSectionDto(entity));
    }

    [HttpDelete("sections/{id:guid}")]
    public async Task<IActionResult> DeleteSection(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.DocumentSectionBlocks.FirstOrDefault(s => s.Id == id && s.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Section not found." });
                mem.ArchivedAt = now;
                mem.IsActive = false;
                mem.UpdatedAt = now;
                AddAudit(null, store, CurrentAdminId(), "DocumentSectionDeleted", "document_section_blocks", mem.Id, new { mem.SectionKey, mem.Title });
                return NoContent();
            }
        }

        var entity = await db.DocumentSectionBlocks.FirstOrDefaultAsync(s => s.Id == id && s.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Section not found." });

        entity.ArchivedAt = now;
        entity.IsActive = false;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();
        AddAudit(db, null, CurrentAdminId(), "DocumentSectionDeleted", "document_section_blocks", entity.Id, new { entity.SectionKey, entity.Title });
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    // -------------------------------------------------------------------------
    // 5. Document Templates CRUD + Publish + Clone + Preview + Test PDF
    // -------------------------------------------------------------------------

    [HttpGet("templates")]
    public async Task<IActionResult> ListTemplates(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                return Ok(new
                {
                    templates = store.DocumentTemplates
                        .Where(t => t.ArchivedAt == null)
                        .OrderBy(t => t.TargetApp)
                        .ThenBy(t => t.Name)
                        .Select(ToTemplateDto)
                        .ToList()
                });
            }
        }

        var templates = await db.DocumentTemplates.AsNoTracking()
            .Where(t => t.ArchivedAt == null)
            .OrderBy(t => t.TargetApp)
            .ThenBy(t => t.Name)
            .ToListAsync(ct);

        return Ok(new { templates = templates.Select(ToTemplateDto).ToList() });
    }

    [HttpPost("templates")]
    public async Task<IActionResult> CreateTemplate([FromBody] SaveTemplatePayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Name))
        {
            return BadRequest(new { error = "Template name is required." });
        }

        var docType = NormalizeCanonical(payload.DocumentType ?? "Custom", AllowedDocumentTypes, string.Empty);
        if (string.IsNullOrEmpty(docType))
        {
            return BadRequest(new { error = $"Invalid documentType '{payload.DocumentType}'." });
        }

        var targetApp = NormalizeCanonical(payload.TargetApp ?? "samsync", AllowedTargetApps, string.Empty);
        if (string.IsNullOrEmpty(targetApp))
        {
            return BadRequest(new { error = $"Invalid targetApp '{payload.TargetApp}'." });
        }

        var status = NormalizeCanonical(payload.Status ?? "Draft", AllowedTemplateStatuses, "Draft");
        var templateKey = Slugify(string.IsNullOrWhiteSpace(payload.TemplateKey) ? payload.Name : payload.TemplateKey, "template");
        var schema = SanitizeSchema(payload.Schema ?? DocumentSchemaJson.DeserializeTemplate(payload.SchemaJson));
        var now = DateTimeOffset.UtcNow;
        var ruleError = ShowWhenRule.ValidateSchema(schema);
        if (ruleError is not null) return BadRequest(new { error = ruleError });

        var entity = new DocumentTemplate
        {
            Id = Guid.NewGuid(),
            TemplateKey = templateKey,
            Name = payload.Name.Trim(),
            DocumentType = docType,
            TargetApp = targetApp,
            Description = payload.Description?.Trim() ?? string.Empty,
            ThemeId = payload.ThemeId,
            Version = 1,
            Status = status,
            IsDefault = payload.IsDefault,
            SchemaJson = DocumentSchemaJson.SerializeTemplate(schema),
            PublishedAt = status == "Published" ? now : null,
            PublishedByUserId = status == "Published" ? CurrentAdminId() : null,
            CreatedAt = now,
            CreatedByUserId = CurrentAdminId(),
            UpdatedAt = now,
            UpdatedByUserId = CurrentAdminId(),
        };

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                if (store.DocumentTemplates.Any(t => t.TemplateKey.Equals(templateKey, StringComparison.OrdinalIgnoreCase) && t.ArchivedAt == null))
                {
                    return Conflict(new { error = $"Template key '{templateKey}' already exists." });
                }

                store.DocumentTemplates.Add(entity);
                AddAudit(null, store, CurrentAdminId(), "DocumentTemplateCreated", "document_templates", entity.Id, new { entity.TemplateKey, entity.Name, entity.DocumentType, entity.TargetApp });
                return Created($"/api/document-studio/templates/{entity.Id}", ToTemplateDto(entity));
            }
        }

        if (await db.DocumentTemplates.AnyAsync(t => t.TemplateKey == templateKey, ct))
        {
            return Conflict(new { error = $"Template key '{templateKey}' already exists." });
        }

        db.DocumentTemplates.Add(entity);
        AddAudit(db, null, CurrentAdminId(), "DocumentTemplateCreated", "document_templates", entity.Id, new { entity.TemplateKey, entity.Name, entity.DocumentType, entity.TargetApp });
        await db.SaveChangesAsync(ct);

        return Created($"/api/document-studio/templates/{entity.Id}", ToTemplateDto(entity));
    }

    [HttpPut("templates/{id:guid}")]
    public async Task<IActionResult> UpdateTemplate(Guid id, [FromBody] SaveTemplatePayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.Name))
        {
            return BadRequest(new { error = "Template name is required." });
        }

        var docType = NormalizeCanonical(payload.DocumentType ?? "Custom", AllowedDocumentTypes, string.Empty);
        if (string.IsNullOrEmpty(docType))
        {
            return BadRequest(new { error = $"Invalid documentType '{payload.DocumentType}'." });
        }

        var targetApp = NormalizeCanonical(payload.TargetApp ?? "samsync", AllowedTargetApps, string.Empty);
        if (string.IsNullOrEmpty(targetApp))
        {
            return BadRequest(new { error = $"Invalid targetApp '{payload.TargetApp}'." });
        }

        var schema = SanitizeSchema(payload.Schema ?? DocumentSchemaJson.DeserializeTemplate(payload.SchemaJson));
        var now = DateTimeOffset.UtcNow;
        var ruleError = ShowWhenRule.ValidateSchema(schema);
        if (ruleError is not null) return BadRequest(new { error = ruleError });

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.DocumentTemplates.FirstOrDefault(t => t.Id == id && t.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Template not found." });

                var nextKey = string.IsNullOrWhiteSpace(payload.TemplateKey) ? mem.TemplateKey : Slugify(payload.TemplateKey, "template");
                if (!nextKey.Equals(mem.TemplateKey, StringComparison.OrdinalIgnoreCase) &&
                    store.DocumentTemplates.Any(t => t.Id != id && t.TemplateKey.Equals(nextKey, StringComparison.OrdinalIgnoreCase) && t.ArchivedAt == null))
                {
                    return Conflict(new { error = $"Template key '{nextKey}' already exists." });
                }

                mem.TemplateKey = nextKey;
                mem.Name = payload.Name.Trim();
                mem.DocumentType = docType;
                mem.TargetApp = targetApp;
                mem.Description = payload.Description?.Trim() ?? string.Empty;
                mem.ThemeId = payload.ThemeId;
                if (!string.IsNullOrWhiteSpace(payload.Status))
                {
                    mem.Status = NormalizeCanonical(payload.Status, AllowedTemplateStatuses, mem.Status);
                }
                mem.IsDefault = payload.IsDefault;
                mem.SchemaJson = DocumentSchemaJson.SerializeTemplate(schema);
                mem.UpdatedAt = now;
                mem.UpdatedByUserId = CurrentAdminId();

                AddAudit(null, store, CurrentAdminId(), "DocumentTemplateUpdated", "document_templates", mem.Id, new { mem.TemplateKey, mem.Name, sectionCount = schema.Sections.Count });
                return Ok(ToTemplateDto(mem));
            }
        }

        var entity = await db.DocumentTemplates.FirstOrDefaultAsync(t => t.Id == id && t.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Template not found." });

        var key = string.IsNullOrWhiteSpace(payload.TemplateKey) ? entity.TemplateKey : Slugify(payload.TemplateKey, "template");
        if (!key.Equals(entity.TemplateKey, StringComparison.OrdinalIgnoreCase) &&
            await db.DocumentTemplates.AnyAsync(t => t.Id != id && t.TemplateKey == key, ct))
        {
            return Conflict(new { error = $"Template key '{key}' already exists." });
        }

        entity.TemplateKey = key;
        entity.Name = payload.Name.Trim();
        entity.DocumentType = docType;
        entity.TargetApp = targetApp;
        entity.Description = payload.Description?.Trim() ?? string.Empty;
        entity.ThemeId = payload.ThemeId;
        if (!string.IsNullOrWhiteSpace(payload.Status))
        {
            entity.Status = NormalizeCanonical(payload.Status, AllowedTemplateStatuses, entity.Status);
        }
        entity.IsDefault = payload.IsDefault;
        entity.SchemaJson = DocumentSchemaJson.SerializeTemplate(schema);
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();

        AddAudit(db, null, CurrentAdminId(), "DocumentTemplateUpdated", "document_templates", entity.Id, new { entity.TemplateKey, entity.Name, sectionCount = schema.Sections.Count });
        await db.SaveChangesAsync(ct);

        return Ok(ToTemplateDto(entity));
    }

    [HttpDelete("templates/{id:guid}")]
    public async Task<IActionResult> DeleteTemplate(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.DocumentTemplates.FirstOrDefault(t => t.Id == id && t.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Template not found." });

                mem.ArchivedAt = now;
                mem.Status = "Archived";
                mem.UpdatedAt = now;
                AddAudit(null, store, CurrentAdminId(), "DocumentTemplateDeleted", "document_templates", mem.Id, new { mem.TemplateKey, mem.Name });
                return NoContent();
            }
        }

        var entity = await db.DocumentTemplates.FirstOrDefaultAsync(t => t.Id == id && t.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Template not found." });

        entity.ArchivedAt = now;
        entity.Status = "Archived";
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();
        AddAudit(db, null, CurrentAdminId(), "DocumentTemplateDeleted", "document_templates", entity.Id, new { entity.TemplateKey, entity.Name });
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    [HttpPost("templates/{id:guid}/publish")]
    public async Task<IActionResult> PublishTemplate(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.DocumentTemplates.FirstOrDefault(t => t.Id == id && t.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "Template not found." });

                if (mem.PublishedAt is not null)
                {
                    mem.Version += 1;
                }
                mem.Status = "Published";
                mem.PublishedAt = now;
                mem.PublishedByUserId = CurrentAdminId();
                mem.UpdatedAt = now;
                mem.UpdatedByUserId = CurrentAdminId();

                AddAudit(null, store, CurrentAdminId(), "DocumentTemplatePublished", "document_templates", mem.Id, new { mem.TemplateKey, mem.Version });
                return Ok(ToTemplateDto(mem));
            }
        }

        var entity = await db.DocumentTemplates.FirstOrDefaultAsync(t => t.Id == id && t.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "Template not found." });

        if (entity.PublishedAt is not null)
        {
            entity.Version += 1;
        }
        entity.Status = "Published";
        entity.PublishedAt = now;
        entity.PublishedByUserId = CurrentAdminId();
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = CurrentAdminId();

        AddAudit(db, null, CurrentAdminId(), "DocumentTemplatePublished", "document_templates", entity.Id, new { entity.TemplateKey, entity.Version });
        await db.SaveChangesAsync(ct);

        return Ok(ToTemplateDto(entity));
    }

    [HttpPost("templates/{id:guid}/clone")]
    public async Task<IActionResult> CloneTemplate(Guid id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var src = store.DocumentTemplates.FirstOrDefault(t => t.Id == id && t.ArchivedAt == null);
                if (src is null) return NotFound(new { error = "Template not found." });

                var cloneKey = $"{src.TemplateKey}-copy-{Guid.NewGuid().ToString("N")[..4]}";
                var clone = new DocumentTemplate
                {
                    Id = Guid.NewGuid(),
                    TemplateKey = cloneKey,
                    Name = $"{src.Name} (Copy)",
                    DocumentType = src.DocumentType,
                    TargetApp = src.TargetApp,
                    Description = src.Description,
                    ThemeId = src.ThemeId,
                    Version = 1,
                    Status = "Draft",
                    IsDefault = false,
                    SchemaJson = src.SchemaJson,
                    CreatedAt = now,
                    CreatedByUserId = CurrentAdminId(),
                    UpdatedAt = now,
                    UpdatedByUserId = CurrentAdminId(),
                };

                store.DocumentTemplates.Add(clone);
                AddAudit(null, store, CurrentAdminId(), "DocumentTemplateCloned", "document_templates", clone.Id, new { sourceId = src.Id, clone.TemplateKey, clone.Name });
                return Created($"/api/document-studio/templates/{clone.Id}", ToTemplateDto(clone));
            }
        }

        var source = await db.DocumentTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id && t.ArchivedAt == null, ct);
        if (source is null) return NotFound(new { error = "Template not found." });

        var newKey = $"{source.TemplateKey}-copy-{Guid.NewGuid().ToString("N")[..4]}";
        var copy = new DocumentTemplate
        {
            Id = Guid.NewGuid(),
            TemplateKey = newKey,
            Name = $"{source.Name} (Copy)",
            DocumentType = source.DocumentType,
            TargetApp = source.TargetApp,
            Description = source.Description,
            ThemeId = source.ThemeId,
            Version = 1,
            Status = "Draft",
            IsDefault = false,
            SchemaJson = source.SchemaJson,
            CreatedAt = now,
            CreatedByUserId = CurrentAdminId(),
            UpdatedAt = now,
            UpdatedByUserId = CurrentAdminId(),
        };

        db.DocumentTemplates.Add(copy);
        AddAudit(db, null, CurrentAdminId(), "DocumentTemplateCloned", "document_templates", copy.Id, new { sourceId = source.Id, copy.TemplateKey, copy.Name });
        await db.SaveChangesAsync(ct);

        return Created($"/api/document-studio/templates/{copy.Id}", ToTemplateDto(copy));
    }

    [HttpPost("templates/{id:guid}/preview")]
    public async Task<IActionResult> PreviewTemplate(
        Guid id,
        [FromBody] PreviewTemplatePayload? payload,
        CancellationToken ct)
    {
        if (await NamesLiveRecordAsync(payload, ct)) return LiveDataOnlyAttribute.Refused();
        var rendered = await RenderTemplateBundleAsync(id, payload, ct);
        if (rendered is null)
        {
            return NotFound(new { error = "Template not found." });
        }

        var (template, bundle) = rendered.Value;
        return Ok(new
        {
            templateId = template.Id,
            templateName = template.Name,
            combinedPreviewHtml = bundle.CombinedPreviewHtml,
            indexHtml = bundle.IndexHtml,
            tocEntries = bundle.TocEntries
        });
    }

    [HttpPost("templates/{id:guid}/test-pdf")]
    public async Task<IActionResult> TestPdf(
        Guid id,
        [FromBody] PreviewTemplatePayload? payload,
        CancellationToken ct)
    {
        if (await NamesLiveRecordAsync(payload, ct)) return LiveDataOnlyAttribute.Refused();
        var rendered = await RenderTemplateBundleAsync(id, payload, ct);
        if (rendered is null)
        {
            return NotFound(new { error = "Template not found." });
        }

        var (template, bundle) = rendered.Value;
        var pdfBytes = await pdfRenderer.RenderHtmlToPdfAsync(bundle, ct: ct);
        return File(pdfBytes, "application/pdf", $"{Slugify(template.TemplateKey, "template")}-test.pdf");
    }

    // Made-up sample data renders while locked; naming a customer or one of their documents would read them
    private async Task<bool> NamesLiveRecordAsync(PreviewTemplatePayload? payload, CancellationToken ct)
        => (payload?.AccountId is not null || payload?.DocumentId is not null) && await LiveDataOnlyAttribute.IsLockedAsync(services, ct);

    // -------------------------------------------------------------------------
    // 6. Generated Artifacts & Snapshot History
    // -------------------------------------------------------------------------

    [HttpGet("history")]
    [LiveDataOnly]
    public async Task<IActionResult> GetHistory(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var acctMap = store.Accounts.ToDictionary(a => a.Id, a => a.Name);
                var tplMap = store.DocumentTemplates.ToDictionary(t => t.Id, t => t.Name);

                var snapshots = store.DocumentSnapshots
                    .OrderByDescending(s => s.CreatedAt)
                    .Take(100)
                    .Select(s => new
                    {
                        id = s.Id,
                        sourceApp = s.SourceApp,
                        documentId = s.DocumentId,
                        accountId = s.AccountId,
                        accountName = s.AccountId.HasValue && acctMap.TryGetValue(s.AccountId.Value, out var an) ? an : null,
                        templateId = s.TemplateId,
                        templateName = s.TemplateId.HasValue && tplMap.TryGetValue(s.TemplateId.Value, out var tn) ? tn : null,
                        templateVersion = s.TemplateVersion,
                        versionNumber = s.VersionNumber,
                        title = s.Title,
                        status = s.Status,
                        isFrozen = s.IsFrozen,
                        pdfBlobUri = s.PdfBlobUri,
                        pdfSizeBytes = s.PdfSizeBytes,
                        generatedFileId = s.GeneratedFileId,
                        createdAt = s.CreatedAt.ToString("O"),
                        createdByEmail = s.CreatedByEmail,
                    })
                    .ToList();

                var generatedFiles = store.GeneratedFiles
                    .OrderByDescending(g => g.RequestedAt)
                    .Take(100)
                    .Select(g => new
                    {
                        id = g.Id,
                        sourceApp = g.SourceApp,
                        accountId = g.AccountId,
                        accountName = g.AccountId.HasValue && acctMap.TryGetValue(g.AccountId.Value, out var an) ? an : null,
                        artifactType = g.ArtifactType,
                        status = g.Status,
                        progressPct = g.ProgressPct,
                        blobUri = g.BlobUri,
                        requestedAt = g.RequestedAt.ToString("O"),
                        completedAt = g.CompletedAt?.ToString("O"),
                    })
                    .ToList();

                return Ok(new { snapshots, generatedFiles });
            }
        }

        var dbSnapshots = await db.DocumentSnapshots.AsNoTracking()
            .OrderByDescending(s => s.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

        var dbGenFiles = await db.GeneratedFiles.AsNoTracking()
            .OrderByDescending(g => g.RequestedAt)
            .Take(100)
            .ToListAsync(ct);

        var accountIds = dbSnapshots.Select(s => s.AccountId)
            .Concat(dbGenFiles.Select(g => g.AccountId))
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var accounts = accountIds.Count > 0
            ? await db.Accounts.AsNoTracking()
                .Where(a => accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name, ct)
            : new Dictionary<Guid, string>();

        var templateIds = dbSnapshots.Select(s => s.TemplateId)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var templates = templateIds.Count > 0
            ? await db.DocumentTemplates.AsNoTracking()
                .Where(t => templateIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
            : new Dictionary<Guid, string>();

        return Ok(new
        {
            snapshots = dbSnapshots.Select(s => new
            {
                id = s.Id,
                sourceApp = s.SourceApp,
                documentId = s.DocumentId,
                accountId = s.AccountId,
                accountName = s.AccountId.HasValue && accounts.TryGetValue(s.AccountId.Value, out var an) ? an : null,
                templateId = s.TemplateId,
                templateName = s.TemplateId.HasValue && templates.TryGetValue(s.TemplateId.Value, out var tn) ? tn : null,
                templateVersion = s.TemplateVersion,
                versionNumber = s.VersionNumber,
                title = s.Title,
                status = s.Status,
                isFrozen = s.IsFrozen,
                pdfBlobUri = s.PdfBlobUri,
                pdfSizeBytes = s.PdfSizeBytes,
                generatedFileId = s.GeneratedFileId,
                createdAt = s.CreatedAt.ToString("O"),
                createdByEmail = s.CreatedByEmail,
            }).ToList(),
            generatedFiles = dbGenFiles.Select(g => new
            {
                id = g.Id,
                sourceApp = g.SourceApp,
                accountId = g.AccountId,
                accountName = g.AccountId.HasValue && accounts.TryGetValue(g.AccountId.Value, out var an) ? an : null,
                artifactType = g.ArtifactType,
                status = g.Status,
                progressPct = g.ProgressPct,
                blobUri = g.BlobUri,
                requestedAt = g.RequestedAt.ToString("O"),
                completedAt = g.CompletedAt?.ToString("O"),
            }).ToList()
        });
    }

    [HttpGet("snapshots/{snapshotId:guid}/pdf")]
    [LiveDataOnly]
    public async Task<IActionResult> DownloadSnapshotPdf(Guid snapshotId, CancellationToken ct)
    {
        DocumentSnapshot? snapshot;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                snapshot = store.DocumentSnapshots.FirstOrDefault(s => s.Id == snapshotId);
            }
        }
        else
        {
            snapshot = await db.DocumentSnapshots.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == snapshotId, ct);
        }

        if (snapshot is null)
        {
            return NotFound(new { error = "Document snapshot not found." });
        }

        byte[]? pdfBytes = null;
        if (!string.IsNullOrWhiteSpace(snapshot.PdfBlobUri))
        {
            pdfBytes = await blobStore.DownloadPdfAsync(snapshot.PdfBlobUri, ct);
        }

        if ((pdfBytes is null || pdfBytes.Length == 0) && !string.IsNullOrWhiteSpace(snapshot.RenderedHtml))
        {
            var bundle = new RenderedDocumentBundle(
                snapshot.RenderedHtml,
                string.Empty,
                string.Empty,
                [],
                snapshot.RenderedHtml);
            pdfBytes = await pdfRenderer.RenderHtmlToPdfAsync(bundle, ct: ct);
        }

        if (pdfBytes is null || pdfBytes.Length == 0)
        {
            return NotFound(new { error = "PDF bytes are not available for this snapshot." });
        }

        var fileName = $"{Slugify(snapshot.Title, "snapshot")}-v{snapshot.VersionNumber}.pdf";
        return File(pdfBytes, "application/pdf", fileName);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task<(DocumentTemplate Template, RenderedDocumentBundle Bundle)?> RenderTemplateBundleAsync(
        Guid templateId,
        PreviewTemplatePayload? payload,
        CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        DocumentTemplate? template;
        DocumentTheme? theme = null;

        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                template = store.DocumentTemplates.FirstOrDefault(t => t.Id == templateId && t.ArchivedAt == null);
                if (template is null) return null;

                var targetThemeId = payload?.ThemeId ?? template.ThemeId;
                theme = store.DocumentThemes.FirstOrDefault(t => t.Id == targetThemeId && t.ArchivedAt == null)
                        ?? store.DocumentThemes.FirstOrDefault(t => t.IsDefault && t.ArchivedAt == null);
            }

            var schema = ResolvePreviewSchema(template, payload);
            var sourceApp = payload?.SourceApp ?? (template.TargetApp == "orbit" ? "orbit" : "samsync");
            var sample = DocumentDataResolver.CreateSampleModelInput(sourceApp);

            lock (store.SyncRoot)
            {
                if (payload?.AccountId is Guid acctId)
                {
                    var acct = store.Accounts.FirstOrDefault(a => a.Id == acctId);
                    if (acct is not null) sample.CustomerName = acct.Name;
                }

                foreach (var asset in store.DocumentAssets.Where(a => a.ArchivedAt == null))
                {
                    sample.Assets.Add(new DocumentAssetData
                    {
                        Id = asset.Id,
                        AssetKey = asset.AssetKey,
                        Name = asset.Name,
                        ContentType = asset.ContentType,
                        Bytes = asset.ContentBytes
                    });
                }
            }

            if (payload?.CustomFields is not null)
            {
                foreach (var kv in payload.CustomFields) sample.CustomFields[kv.Key] = kv.Value;
            }
            if (payload?.Flags is not null)
            {
                foreach (var kv in payload.Flags) sample.Flags[kv.Key] = kv.Value;
            }

            var ctx = dataResolver.ResolveFromModel(sample);
            var bundle = htmlRenderer.Render(schema, theme, ctx);
            return (template, bundle);
        }

        template = await db.DocumentTemplates.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == templateId && t.ArchivedAt == null, ct);
        if (template is null) return null;

        var dbThemeId = payload?.ThemeId ?? template.ThemeId;
        if (dbThemeId.HasValue)
        {
            theme = await db.DocumentThemes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == dbThemeId.Value && t.ArchivedAt == null, ct);
        }
        theme ??= await db.DocumentThemes.AsNoTracking()
            .FirstOrDefaultAsync(t => t.IsDefault && t.ArchivedAt == null, ct);

        var resolvedSchema = ResolvePreviewSchema(template, payload);
        var resolveRequest = new DocumentResolveRequest
        {
            AccountId = payload?.AccountId,
            DocumentId = payload?.DocumentId,
            TemplateId = template.Id,
            SourceApp = payload?.SourceApp ?? (template.TargetApp == "orbit" ? "orbit" : "samsync"),
            CustomFieldsOverride = payload?.CustomFields,
            FlagsOverride = payload?.Flags,
            UseSampleDataIfMissing = true
        };

        var renderCtx = await dataResolver.ResolveAsync(db, resolveRequest, ct);
        var renderedBundle = htmlRenderer.Render(resolvedSchema, theme, renderCtx);
        return (template, renderedBundle);
    }

    private static DocumentTemplateSchema ResolvePreviewSchema(DocumentTemplate template, PreviewTemplatePayload? payload)
    {
        if (payload?.Schema is not null)
        {
            return SanitizeSchema(payload.Schema);
        }
        if (!string.IsNullOrWhiteSpace(payload?.SchemaJson))
        {
            return SanitizeSchema(DocumentSchemaJson.DeserializeTemplate(payload.SchemaJson));
        }
        return DocumentSchemaJson.DeserializeTemplate(template.SchemaJson);
    }

    private static DocumentTemplateSchema SanitizeSchema(DocumentTemplateSchema schema)
    {
        schema.PageSettings ??= new PageSettings();
        schema.Sections ??= [];
        schema.CustomFields ??= [];
        foreach (var sec in schema.Sections)
        {
            sec.Blocks = SanitizeBlocks(sec.Blocks);
        }
        return schema;
    }

    private static List<DocumentBlock> SanitizeBlocks(List<DocumentBlock>? blocks)
    {
        if (blocks is null) return [];
        foreach (var b in blocks)
        {
            if (b.Type == DocumentBlockType.CustomHtml && !string.IsNullOrEmpty(b.HtmlContent))
            {
                b.HtmlContent = HtmlSanitizer.Sanitize(b.HtmlContent);
            }
        }
        return blocks;
    }

    private static void ApplyThemeUpdates(
        DocumentTheme target,
        SaveThemePayload payload,
        string slug,
        Guid? actorId,
        DateTimeOffset now)
    {
        target.Slug = slug;
        target.Name = payload.Name.Trim();
        target.Description = payload.Description?.Trim() ?? string.Empty;
        target.PrimaryColor = NormalizeColor(payload.PrimaryColor, target.PrimaryColor);
        target.SecondaryColor = NormalizeColor(payload.SecondaryColor, target.SecondaryColor);
        target.AccentColor = NormalizeColor(payload.AccentColor, target.AccentColor);
        target.TextColor = NormalizeColor(payload.TextColor, target.TextColor);
        target.MutedColor = NormalizeColor(payload.MutedColor, target.MutedColor);
        target.FontFamily = string.IsNullOrWhiteSpace(payload.FontFamily) ? target.FontFamily : payload.FontFamily.Trim();
        target.HeaderLogoAssetId = payload.HeaderLogoAssetId;
        target.CoverBackgroundAssetId = payload.CoverBackgroundAssetId;
        target.CustomCss = HtmlSanitizer.SanitizeCss(payload.CustomCss);
        target.HeaderHtml = HtmlSanitizer.Sanitize(payload.HeaderHtml);
        target.FooterHtml = HtmlSanitizer.Sanitize(payload.FooterHtml);
        target.IsDefault = payload.IsDefault;
        target.IsActive = payload.IsActive;
        target.UpdatedAt = now;
        target.UpdatedByUserId = actorId;
    }

    private static string NormalizeColor(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var trimmed = raw.Trim();
        return Regex.IsMatch(trimmed, "^#[0-9a-fA-F]{3,8}$") ? trimmed : fallback;
    }

    private static (int? Width, int? Height) TryReadPngDimensions(byte[] bytes, string contentType)
    {
        if (contentType == "image/png" && bytes.Length >= 24)
        {
            var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            if (width > 0 && height > 0) return (width, height);
        }
        return (null, null);
    }

    private static object ToThemeDto(DocumentTheme t) => new
    {
        id = t.Id,
        slug = t.Slug,
        name = t.Name,
        description = t.Description,
        primaryColor = t.PrimaryColor,
        secondaryColor = t.SecondaryColor,
        accentColor = t.AccentColor,
        textColor = t.TextColor,
        mutedColor = t.MutedColor,
        fontFamily = t.FontFamily,
        headerLogoAssetId = t.HeaderLogoAssetId,
        coverBackgroundAssetId = t.CoverBackgroundAssetId,
        customCss = t.CustomCss,
        headerHtml = t.HeaderHtml,
        footerHtml = t.FooterHtml,
        isDefault = t.IsDefault,
        isActive = t.IsActive,
        updatedAt = t.UpdatedAt.ToString("O")
    };

    private static object ToAssetDto(DocumentAsset a) => new
    {
        id = a.Id,
        assetKey = a.AssetKey,
        name = a.Name,
        fileName = a.FileName,
        contentType = a.ContentType,
        sizeBytes = a.SizeBytes,
        sha256 = a.Sha256,
        widthPx = a.WidthPx,
        heightPx = a.HeightPx,
        createdAt = a.CreatedAt.ToString("O"),
        rawUrl = $"/api/document-studio/assets/{a.Id}/raw"
    };

    private static object ToSectionDto(DocumentSectionBlock s) => new
    {
        id = s.Id,
        sectionKey = s.SectionKey,
        moduleKey = s.ModuleKey,
        variant = s.Variant,
        title = s.Title,
        description = s.Description,
        sortOrder = s.SortOrder,
        legacyTag = s.LegacyTag,
        visibilityRuleJson = s.VisibilityRuleJson,
        visibilityRule = DocumentSchemaJson.DeserializeVisibilityRule(s.VisibilityRuleJson),
        blocksJson = s.BlocksJson,
        blocks = DocumentSchemaJson.DeserializeBlocks(s.BlocksJson),
        isSystem = s.IsSystem,
        isActive = s.IsActive,
        updatedAt = s.UpdatedAt.ToString("O")
    };

    private static object ToTemplateDto(DocumentTemplate t) => new
    {
        id = t.Id,
        templateKey = t.TemplateKey,
        name = t.Name,
        documentType = t.DocumentType,
        targetApp = t.TargetApp,
        description = t.Description,
        themeId = t.ThemeId,
        version = t.Version,
        status = t.Status,
        isDefault = t.IsDefault,
        schemaJson = t.SchemaJson,
        schema = DocumentSchemaJson.DeserializeTemplate(t.SchemaJson),
        publishedAt = t.PublishedAt?.ToString("O"),
        updatedAt = t.UpdatedAt.ToString("O")
    };
}
