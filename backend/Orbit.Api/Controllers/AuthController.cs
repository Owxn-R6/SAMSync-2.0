using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Orbit.Api.Controllers;

/// <summary>
/// Sign-in for the ORBIT site, against the same shared.users / shared.local_credentials as SAMSync and issuing the same signed
/// samsync_session cookie (AUTH_SIGNING_KEY is shared). Same rules as SamSync.Api's AuthController: 5 failed attempts lock the
/// account for 15 minutes, every attempt is audited (source_app 'orbit'). Password changes and access requests stay in SAMSync.
/// Replaced by Entra ID SSO through SAMSync's shared app registration on promotion.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(IServiceProvider services, IConfiguration config, IHostEnvironment env) : ControllerBase
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private const string BadLogin = "That email and password don't match.";

    public sealed record LoginRequest(string? Email, string? Password, bool RememberMe = false);

    [HttpGet("me")]
    [Authorize]
    public IActionResult Me() => Ok(new
    {
        id = User.FindFirstValue(ClaimTypes.NameIdentifier),
        name = User.Identity?.Name,
        email = User.FindFirstValue(ClaimTypes.Email),
        role = User.FindFirstValue(ClaimTypes.Role),
        demo = services.GetService<PlatformDbContext>() is null,
    });

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null) return Ok(new { ok = true, demo = true });   // local demo mode: everyone is the demo user

        var email = (request.Email ?? string.Empty).Trim();
        if (email.Length == 0 || string.IsNullOrEmpty(request.Password)) return BadRequest(new { ok = false, error = "Enter your email and password." });

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email && u.IsActive && u.ArchivedAt == null, ct);
        var cred = user is null ? null : await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == user.Id, ct);
        if (user is null || cred is null)
        {
            PasswordHashing.VerifyPassword("pbkdf2-sha256$310000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", request.Password);   // same time either way
            return Unauthorized(new { ok = false, error = BadLogin });
        }

        var now = DateTimeOffset.UtcNow;
        if (cred.LockedUntil is { } locked && locked > now)
        {
            await AuditAsync(db, user.Id, "auth.login.locked", new { lockedUntil = locked }, ct);
            return StatusCode(StatusCodes.Status423Locked, new { ok = false, error = "Too many attempts. Try again in 15 minutes." });
        }

        if (!PasswordHashing.VerifyPassword(cred.PasswordHash, request.Password))
        {
            cred.FailedAttempts += 1;
            if (cred.FailedAttempts >= MaxFailedAttempts) cred.LockedUntil = now.Add(LockoutDuration);
            cred.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await AuditAsync(db, user.Id, "auth.login.failed", new { failedAttempts = cred.FailedAttempts, locked = cred.LockedUntil.HasValue }, ct);
            return Unauthorized(new { ok = false, error = BadLogin });
        }

        if (cred.MustChangePassword)
            return Ok(new { ok = false, mustChangePassword = true, error = "Set a new password in SAMSync first, then sign in to ORBIT." });

        cred.FailedAttempts = 0;
        cred.LockedUntil = null;
        cred.LastLoginAt = now;
        cred.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await AuditAsync(db, user.Id, "auth.login", new { rememberMe = request.RememberMe }, ct);

        SignedCookieAuthHandler.IssueSessionCookie(HttpContext, config, user.Id, user.Email, request.RememberMe);
        return Ok(new { ok = true, name = user.FullName, role = user.AppRole });
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is not null && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            await AuditAsync(db, id, "auth.logout", new { }, ct);
        SignedCookieAuthHandler.ClearSessionCookie(HttpContext);
        return Ok(new { ok = true });
    }

    private static async Task AuditAsync(PlatformDbContext db, Guid userId, string action, object diff, CancellationToken ct)
    {
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(), ActorUserId = userId, SourceApp = "orbit", Action = action,
            EntitySchema = "shared", EntityTable = "users", EntityId = userId,
            DiffJson = JsonSerializer.Serialize(diff), OccurredAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}
