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
                IsActive = u.IsActive
            })
            .ToListAsync(ct);
    }
}
