using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// samsync.account_platforms (db/161): a customer's platforms besides the main one. The main one is the two platform columns on
/// the account profile; the database copies it into the table itself, so code only ever writes the others.
/// </summary>
public static class AccountPlatformRows
{
    /// <summary>
    /// Makes these the customer's other platforms (nothing is saved). Call after the profile is saved, so the rows the
    /// database's own copy of the main platform has already removed aren't removed again.
    /// </summary>
    public static async Task SetExtrasAsync(SamSyncDbContext db, Guid accountId, IReadOnlyCollection<(string Platform, string Location)> extras,
        DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.AccountPlatforms.Where(x => x.AccountId == accountId && !x.IsMain).ToListAsync(ct);
        db.AccountPlatforms.RemoveRange(rows.Where(r => !extras.Contains((r.Platform, r.Location ?? ""))));
        db.AccountPlatforms.AddRange(extras.Where(e => !rows.Any(r => r.Platform == e.Platform && (r.Location ?? "") == e.Location))
            .Select(e => new SamAccountPlatform
            {
                Id = Guid.NewGuid(), AccountId = accountId, Platform = e.Platform, Location = e.Location.Length == 0 ? null : e.Location,
                CreatedAt = now, UpdatedAt = now,
            }));
    }
}
