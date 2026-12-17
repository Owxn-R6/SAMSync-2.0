using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData.Auth;

/// <summary>
/// Five wrong passwords lock an account for 15 minutes, in every app.
/// KEEP IN STEP with orbit/src/Orbit.Web/SamSyncLogin.cs (SignIn), which does the same in SQL.
/// </summary>
public static class LoginLockout
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Counts a sign-in try before the password is checked, in one statement, so guesses sent at the same moment
    /// can't all read the old count and slip past the limit. False when the account is locked. A right password resets the count.
    /// </summary>
    public static async Task<bool> TryCountAttemptAsync(PlatformDbContext db, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        DateTimeOffset? lockUntil = now.Add(Duration);
        return await db.LocalCredentials
            .Where(c => c.UserId == userId && (c.LockedUntil == null || c.LockedUntil <= now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1)
                .SetProperty(c => c.LockedUntil, c => c.FailedAttempts + 1 >= MaxFailedAttempts ? lockUntil : c.LockedUntil)
                .SetProperty(c => c.UpdatedAt, now), ct) == 1;
    }
}
