using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Page Studio: per-route overrides and custom pages.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<PageStudioStateDto> GetPageStudioAsync(CancellationToken ct = default)
    {
        var pages = refDb;
        var sharedOverrides = await pages.SharedPageOverrides.AsNoTracking()
            .Where(o => o.AppKey == "samsync")
            .ToDictionaryAsync(
                o => o.RoutePath,
                o => new PageOverride
                {
                    RoutePath = o.RoutePath,
                    Title = o.Title,
                    Description = o.Description,
                    CustomHtml = o.CustomHtml,
                    UpdatedBy = o.UpdatedBy,
                    UpdatedAt = o.UpdatedAt.ToString("yyyy-MM-dd")
                },
                ct);

        var sharedCustomPages = await pages.SharedCustomPages.AsNoTracking()
            .Where(p => p.AppKey == "samsync")
            .OrderBy(p => p.Title)
            .Select(p => new CustomPage
            {
                Slug = p.Slug,
                Title = p.Title,
                Description = p.Description,
                HtmlContent = p.HtmlContent,
                UpdatedBy = p.UpdatedBy,
                UpdatedAt = p.UpdatedAt.ToString("yyyy-MM-dd")
            })
            .ToListAsync(ct);

        if (sharedOverrides.Count > 0 || sharedCustomPages.Count > 0)
        {
            return new PageStudioStateDto(sharedOverrides, sharedCustomPages);
        }

        var overrides = await pages.PageOverrides.AsNoTracking()
            .ToDictionaryAsync(
                o => o.RoutePath,
                o => new PageOverride
                {
                    RoutePath = o.RoutePath,
                    Title = o.Title,
                    Description = o.Description,
                    CustomHtml = o.CustomHtml,
                    UpdatedBy = o.UpdatedBy,
                    UpdatedAt = o.UpdatedAt.ToString("yyyy-MM-dd")
                },
                ct);

        var customPages = await pages.CustomPages.AsNoTracking()
            .OrderBy(p => p.Title)
            .Select(p => new CustomPage
            {
                Slug = p.Slug,
                Title = p.Title,
                Description = p.Description,
                HtmlContent = p.HtmlContent,
                UpdatedBy = p.UpdatedBy,
                UpdatedAt = p.UpdatedAt.ToString("yyyy-MM-dd")
            })
            .ToListAsync(ct);

        return new PageStudioStateDto(overrides, customPages);
    }

    public async Task<PageOverride> SavePageOverrideAsync(PageOverride pageOverride, string actorEmail, CancellationToken ct = default)
    {
        var pages = refDb;
        var now = DateTimeOffset.UtcNow;
        var routePath = pageOverride.RoutePath.Trim();
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var updatedBy = !string.IsNullOrWhiteSpace(pageOverride.UpdatedBy)
            ? pageOverride.UpdatedBy.Trim()
            : (actor?.FullName ?? actorEmail);

        var entity = await pages.PageOverrides.FirstOrDefaultAsync(o => o.RoutePath == routePath, ct);
        if (entity is null)
        {
            entity = new SamPageOverride { RoutePath = routePath };
            pages.PageOverrides.Add(entity);
        }

        entity.Title = pageOverride.Title ?? string.Empty;
        entity.Description = pageOverride.Description ?? string.Empty;
        entity.CustomHtml = pageOverride.CustomHtml ?? string.Empty;
        entity.UpdatedBy = updatedBy;
        entity.UpdatedAt = now;

        AddAuditLog(actor?.Id, actorEmail, "PageOverrideSaved", "samsync", "page_overrides", null, new { routePath, updatedBy }, now, pages);
        await pages.SaveChangesAsync(ct);

        return new PageOverride
        {
            RoutePath = entity.RoutePath,
            Title = entity.Title,
            Description = entity.Description,
            CustomHtml = entity.CustomHtml,
            UpdatedBy = entity.UpdatedBy,
            UpdatedAt = entity.UpdatedAt.ToString("yyyy-MM-dd")
        };
    }

    public async Task<bool> DeletePageOverrideAsync(string routePath, string actorEmail, CancellationToken ct = default)
    {
        var pages = refDb;
        var key = routePath.Trim();
        var entity = await pages.PageOverrides.FirstOrDefaultAsync(o => o.RoutePath == key, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        pages.PageOverrides.Remove(entity);
        AddAuditLog(actor?.Id, actorEmail, "PageOverrideReset", "samsync", "page_overrides", null, new { routePath = key }, now, pages);
        await pages.SaveChangesAsync(ct);
        return true;
    }

    public async Task<CustomPage> SaveCustomPageAsync(CustomPage customPage, string actorEmail, CancellationToken ct = default)
    {
        var pages = refDb;
        var now = DateTimeOffset.UtcNow;
        var slug = customPage.Slug.Trim().ToLowerInvariant();
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var updatedBy = !string.IsNullOrWhiteSpace(customPage.UpdatedBy)
            ? customPage.UpdatedBy.Trim()
            : (actor?.FullName ?? actorEmail);

        var entity = await pages.CustomPages.FirstOrDefaultAsync(p => p.Slug == slug, ct);
        if (entity is null)
        {
            entity = new SamCustomPage { Slug = slug };
            pages.CustomPages.Add(entity);
        }

        entity.Title = customPage.Title.Trim();
        entity.Description = customPage.Description ?? string.Empty;
        entity.HtmlContent = customPage.HtmlContent ?? string.Empty;
        entity.UpdatedBy = updatedBy;
        entity.UpdatedAt = now;

        AddAuditLog(actor?.Id, actorEmail, "CustomPageSaved", "samsync", "custom_pages", null, new { slug, entity.Title, updatedBy }, now, pages);
        await pages.SaveChangesAsync(ct);

        return new CustomPage
        {
            Slug = entity.Slug,
            Title = entity.Title,
            Description = entity.Description,
            HtmlContent = entity.HtmlContent,
            UpdatedBy = entity.UpdatedBy,
            UpdatedAt = entity.UpdatedAt.ToString("yyyy-MM-dd")
        };
    }

    public async Task<bool> DeleteCustomPageAsync(string slug, string actorEmail, CancellationToken ct = default)
    {
        var pages = refDb;
        var key = slug.Trim().ToLowerInvariant();
        var entity = await pages.CustomPages.FirstOrDefaultAsync(p => p.Slug == key, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        pages.CustomPages.Remove(entity);
        AddAuditLog(actor?.Id, actorEmail, "CustomPageDeleted", "samsync", "custom_pages", null, new { slug = key }, now, pages);
        await pages.SaveChangesAsync(ct);
        return true;
    }
}
