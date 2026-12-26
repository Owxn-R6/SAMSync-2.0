using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #202: configurable approval policy for Statements of Work, stored in shared.app_settings
/// under <see cref="Key"/>. Defaults to off with no designated approvers (any Lead or Admin other than the author).
/// </summary>
public sealed record SowApprovalSettings
{
    public const string Key = "sow.approval";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool RequireApprovalForFinal { get; init; } = false;
    public IReadOnlyList<Guid> DesignatedApproverUserIds { get; init; } = [];

    public static SowApprovalSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var parsed = JsonSerializer.Deserialize<SowApprovalSettings>(json, Json);
            if (parsed is null) return new();
            return new SowApprovalSettings
            {
                RequireApprovalForFinal = parsed.RequireApprovalForFinal,
                DesignatedApproverUserIds = (parsed.DesignatedApproverUserIds ?? [])
                    .Where(id => id != Guid.Empty)
                    .Distinct()
                    .ToList(),
            };
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public static async Task<SowApprovalSettings> ReadAsync(PlatformDbContext db, CancellationToken ct)
    {
        var json = await db.AppSettings.AsNoTracking()
            .Where(s => s.Key == Key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        return Parse(json);
    }
}
