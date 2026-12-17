namespace SamSyncOrbit.SharedData.Auth;

/// <summary>
/// Rules for the shared samsync_session cookie that every app that reads it must follow.
/// KEEP IN STEP with orbit/src/Orbit.Web/SamSyncLogin.cs (Who, Lasts).
/// </summary>
public static class SessionCookieRules
{
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(8);
    public static readonly TimeSpan RememberMeLifetime = TimeSpan.FromDays(30);

    /// <summary>ORBIT stamps a password change with the database's clock and the cookie with its own, so allow them to differ a little.</summary>
    public const int ClockSkewSeconds = 5;

    /// <summary>
    /// True when the cookie was issued before the password was last changed, so changing or resetting a password signs out
    /// every older session. The cookie carries no issue time, so it is worked out from its expiry and lifetime.
    /// Whole seconds on both sides, with <see cref="ClockSkewSeconds"/> of slack, so the cookie handed back with the change still counts.
    /// </summary>
    public static bool IssuedBeforePasswordChange(long expiresAtUnix, bool rememberMe, DateTimeOffset passwordUpdatedAt)
        => expiresAtUnix - (long)(rememberMe ? RememberMeLifetime : DefaultLifetime).TotalSeconds + ClockSkewSeconds < passwordUpdatedAt.ToUnixTimeSeconds();
}
