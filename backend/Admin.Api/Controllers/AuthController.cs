using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    IServiceProvider services,
    IConfiguration configuration) : ControllerBase
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private const string BadLogin = "Invalid email or password.";

    public sealed record LoginRequest(string? Email, string? Password, bool RememberMe = false);
    public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

    [HttpGet("me")]
    [Authorize]
    public IActionResult Me()
    {
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "ReadOnly";
        var isPostgres = services.GetService<PlatformDbContext>() is not null;

        return Ok(new
        {
            id = User.FindFirstValue(ClaimTypes.NameIdentifier),
            fullName = User.Identity?.Name ?? "Administrator",
            email = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
            role,
            isAdmin = string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase),
            mustChangePassword = User.HasClaim(AdminSignedCookieAuthHandler.MustChangePasswordClaim, "true"),
            mode = isPostgres ? "postgres" : "demo",
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Ok(new
            {
                ok = true,
                mode = "demo",
                fullName = "Owen Harrison",
                email = "OwenHa@softcat.com",
                role = "Admin",
            });
        }

        var email = (request.Email ?? string.Empty).Trim();
        if (email.Length == 0 || string.IsNullOrEmpty(request.Password))
        {
            return BadRequest(new { ok = false, error = "Email and password are required." });
        }

        var user = await db.Users.FirstOrDefaultAsync(
            u => u.Email == email && u.IsActive && u.ArchivedAt == null,
            ct);
        var cred = user is null
            ? null
            : await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == user.Id, ct);

        if (user is null || cred is null)
        {
            PasswordHashing.VerifyPassword(
                "pbkdf2-sha256$310000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
                request.Password);
            return Unauthorized(new { ok = false, error = BadLogin });
        }

        var now = DateTimeOffset.UtcNow;
        if (cred.LockedUntil is { } locked && locked > now)
        {
            await WriteAuditAsync(db, user.Id, "AdminLoginLocked", new { lockedUntil = locked }, ct);
            return StatusCode(StatusCodes.Status423Locked,
                new { ok = false, error = "Too many failed attempts. Account locked for 15 minutes." });
        }

        if (!PasswordHashing.VerifyPassword(cred.PasswordHash, request.Password))
        {
            cred.FailedAttempts += 1;
            if (cred.FailedAttempts >= MaxFailedAttempts)
            {
                cred.LockedUntil = now.Add(LockoutDuration);
            }
            cred.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await WriteAuditAsync(db, user.Id, "AdminLoginFailed", new { failedAttempts = cred.FailedAttempts }, ct);
            return Unauthorized(new { ok = false, error = BadLogin });
        }

        if (!string.Equals(user.AppRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            await WriteAuditAsync(db, user.Id, "AdminLoginDeniedNonAdmin", new { appRole = user.AppRole }, ct);
            return StatusCode(StatusCodes.Status403Forbidden,
                new { ok = false, error = "Admin role is required to access the Platform Admin Console." });
        }

        cred.FailedAttempts = 0;
        cred.LockedUntil = null;
        cred.LastLoginAt = now;
        cred.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        await WriteAuditAsync(db, user.Id, "AdminLoginSucceeded", new { rememberMe = request.RememberMe }, ct);
        AdminSignedCookieAuthHandler.IssueSessionCookie(HttpContext, configuration, user.Id, user.Email, request.RememberMe);

        return Ok(new
        {
            ok = true,
            mode = "postgres",
            id = user.Id,
            fullName = user.FullName,
            email = user.Email,
            role = user.AppRole,
            mustChangePassword = cred.MustChangePassword,
        });
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is not null && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await WriteAuditAsync(db, userId, "AdminLogout", new { }, ct);
        }

        AdminSignedCookieAuthHandler.ClearSessionCookie(HttpContext);
        return Ok(new { ok = true });
    }

    [HttpPost("change-password")]
    [Authorize(Policy = AdminPolicies.AdminOnly)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.CurrentPassword) || string.IsNullOrEmpty(request.NewPassword))
        {
            return BadRequest(new { error = "Type your current password and a new one." });
        }

        // The same rules as SAMSync and ORBIT. Name and email are checked once the person is known, below
        var basic = PasswordRules.Problem(request.NewPassword);
        if (basic is not null)
        {
            return BadRequest(new { error = basic });
        }

        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Ok(new { ok = true, mode = "demo" });
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Unauthorized();
        }

        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (cred is null || !PasswordHashing.VerifyPassword(cred.PasswordHash, request.CurrentPassword))
        {
            return BadRequest(new { error = "Current password is incorrect." });
        }

        var me = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var personal = PasswordRules.Problem(request.NewPassword, me?.FullName, me?.Email);
        if (personal is not null)
        {
            return BadRequest(new { error = personal });
        }

        if (request.NewPassword == request.CurrentPassword)
        {
            return BadRequest(new { error = "Choose a different password from your current one." });
        }

        var now = DateTimeOffset.UtcNow;
        cred.PasswordHash = PasswordHashing.HashPassword(request.NewPassword);
        cred.MustChangePassword = false;
        cred.PasswordUpdatedAt = now;
        cred.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        await WriteAuditAsync(db, userId, "AdminPasswordChanged", new { }, ct);
        return Ok(new { ok = true });
    }

    private static async Task WriteAuditAsync(
        PlatformDbContext db,
        Guid userId,
        string action,
        object diff,
        CancellationToken ct)
    {
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = userId,
            SourceApp = "admin",
            Action = action,
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = userId,
            DiffJson = JsonSerializer.Serialize(diff),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }
}
