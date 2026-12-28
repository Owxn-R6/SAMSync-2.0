using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Power BI-style custom report definitions saved per environment (live or demo DB).
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<CustomReportDto>> GetCustomReportsAsync(Guid? actorUserId, string actorEmail, bool isElevated, CancellationToken ct = default)
    {
        var resolvedUserId = actorUserId ?? (await FindUserByEmailAsync(actorEmail, ct))?.Id;
        var query = db.CustomReports.AsNoTracking().Where(r => r.ArchivedAt == null);
        if (resolvedUserId is Guid uid)
        {
            query = query.Where(r => r.Visibility == "Shared" || r.CreatedByUserId == uid);
        }
        else
        {
            query = query.Where(r => r.Visibility == "Shared");
        }

        var rows = await query.OrderByDescending(r => r.UpdatedAt).ToListAsync(ct);
        return rows.Select(r => ToCustomReportDto(r, resolvedUserId, isElevated)).ToList();
    }

    public async Task<CustomReportDto> CreateCustomReportAsync(
        SaveCustomReportRequest req,
        Guid? actorUserId,
        string actorEmail,
        string actorName,
        CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var resolvedUserId = actorUserId ?? actor?.Id;
        var resolvedName = string.IsNullOrWhiteSpace(actorName) ? (actor?.FullName ?? actorEmail) : actorName.Trim();
        var now = DateTimeOffset.UtcNow;

        var entity = new SamCustomReport
        {
            Id = Guid.NewGuid(),
            Name = req.Name.Trim(),
            Description = req.Description?.Trim() ?? string.Empty,
            Visibility = string.Equals(req.Visibility?.Trim(), "Personal", StringComparison.OrdinalIgnoreCase) ? "Personal" : "Shared",
            PagesJson = string.IsNullOrWhiteSpace(req.PagesJson) ? "[]" : req.PagesJson.Trim(),
            CreatedByUserId = resolvedUserId,
            CreatedByName = resolvedName,
            UpdatedByUserId = resolvedUserId,
            UpdatedByName = resolvedName,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.CustomReports.Add(entity);
        AddAuditLog(resolvedUserId, actorEmail, "CustomReportCreated", "samsync", "custom_reports", entity.Id,
            new { entity.Name, entity.Visibility }, now);
        await db.SaveChangesAsync(ct);

        return ToCustomReportDto(entity, resolvedUserId, true);
    }

    public async Task<CustomReportMutationResult> UpdateCustomReportAsync(
        string id,
        SaveCustomReportRequest req,
        Guid? actorUserId,
        string actorEmail,
        string actorName,
        bool isElevated,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var rid))
            return new CustomReportMutationResult(CustomReportMutationStatus.NotFound);

        var entity = await db.CustomReports.FirstOrDefaultAsync(r => r.Id == rid && r.ArchivedAt == null, ct);
        if (entity is null)
            return new CustomReportMutationResult(CustomReportMutationStatus.NotFound);

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var resolvedUserId = actorUserId ?? actor?.Id;
        if (!CanMutateReport(entity, resolvedUserId, isElevated))
            return new CustomReportMutationResult(CustomReportMutationStatus.Forbidden);

        var now = DateTimeOffset.UtcNow;
        entity.Name = req.Name.Trim();
        entity.Description = req.Description?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(req.Visibility))
        {
            entity.Visibility = string.Equals(req.Visibility.Trim(), "Personal", StringComparison.OrdinalIgnoreCase) ? "Personal" : "Shared";
        }
        entity.PagesJson = string.IsNullOrWhiteSpace(req.PagesJson) ? "[]" : req.PagesJson.Trim();
        entity.UpdatedByUserId = resolvedUserId;
        entity.UpdatedByName = string.IsNullOrWhiteSpace(actorName) ? (actor?.FullName ?? actorEmail) : actorName.Trim();
        entity.UpdatedAt = now;

        AddAuditLog(resolvedUserId, actorEmail, "CustomReportUpdated", "samsync", "custom_reports", entity.Id,
            new { entity.Name, entity.Visibility }, now);
        await db.SaveChangesAsync(ct);

        return new CustomReportMutationResult(CustomReportMutationStatus.Success, ToCustomReportDto(entity, resolvedUserId, isElevated));
    }

    public async Task<CustomReportMutationStatus> DeleteCustomReportAsync(
        string id,
        Guid? actorUserId,
        string actorEmail,
        bool isElevated,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var rid))
            return CustomReportMutationStatus.NotFound;

        var entity = await db.CustomReports.FirstOrDefaultAsync(r => r.Id == rid && r.ArchivedAt == null, ct);
        if (entity is null)
            return CustomReportMutationStatus.NotFound;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var resolvedUserId = actorUserId ?? actor?.Id;
        if (!CanMutateReport(entity, resolvedUserId, isElevated))
            return CustomReportMutationStatus.Forbidden;

        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = resolvedUserId;

        AddAuditLog(resolvedUserId, actorEmail, "CustomReportDeleted", "samsync", "custom_reports", entity.Id,
            new { entity.Name, entity.Visibility }, now);
        await db.SaveChangesAsync(ct);

        return CustomReportMutationStatus.Success;
    }

    private static bool CanMutateReport(SamCustomReport report, Guid? actorUserId, bool isElevated)
    {
        var isOwner = actorUserId.HasValue && report.CreatedByUserId == actorUserId.Value;
        if (string.Equals(report.Visibility, "Personal", StringComparison.OrdinalIgnoreCase))
            return isOwner;
        return isOwner || isElevated;
    }

    private static CustomReportDto ToCustomReportDto(SamCustomReport r, Guid? actorUserId, bool isElevated) => new()
    {
        Id = r.Id.ToString(),
        Name = r.Name,
        Description = r.Description,
        Visibility = r.Visibility,
        PagesJson = r.PagesJson,
        CreatedByUserId = r.CreatedByUserId?.ToString(),
        CreatedByName = r.CreatedByName,
        UpdatedByName = r.UpdatedByName,
        CreatedAt = r.CreatedAt.ToString("O"),
        UpdatedAt = r.UpdatedAt.ToString("O"),
        CanEdit = CanMutateReport(r, actorUserId, isElevated)
    };
}
