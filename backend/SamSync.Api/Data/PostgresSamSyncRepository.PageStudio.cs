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
                    LayoutJson = o.LayoutJson,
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
                LayoutJson = p.LayoutJson,
                UpdatedBy = p.UpdatedBy,
                UpdatedAt = p.UpdatedAt.ToString("yyyy-MM-dd")
            })
            .ToListAsync(ct);

        return new PageStudioStateDto(sharedOverrides, sharedCustomPages);
    }
}
