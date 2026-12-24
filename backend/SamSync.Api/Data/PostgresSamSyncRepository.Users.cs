using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;

namespace SamSync.Api.Data;

// App users list. User admin (create, update, archive) lives in Admin.Api.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default)
    {
        return await db.Users.AsNoTracking()
            .Where(u => u.ArchivedAt == null)
            .OrderBy(u => u.FullName)
            .Select(u => new AppUser
            {
                Id = u.Id.ToString(),
                FullName = u.FullName,
                Email = u.Email,
                Role = u.AppRole,
                TeamName = u.TeamName,
                Specialties = u.Specialties,
                ServiceNowId = u.ServicenowUserId,
                IsActive = u.IsActive,
                CanBeAssigned = u.CanBeAssigned
            })
            .ToListAsync(ct);
    }

    /// <summary>Issue #486: people are sent as user ids; anything that isn't one means nobody.</summary>
    private static Guid? UserIdOf(string? id) => Guid.TryParse(id, out var g) ? g : null;

    /// <summary>A user's name, to send back after a save, or "" for nobody.</summary>
    private async Task<string> UserNameAsync(Guid? id, CancellationToken ct)
        => id is Guid g ? await db.Users.AsNoTracking().Where(u => u.Id == g).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? string.Empty : string.Empty;
}
