using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    IServiceProvider services,
    IConfiguration configuration) : ControllerBase
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
    public sealed record AdminSetPasswordRequest(string Email, string TemporaryPassword, bool MustChangePassword = true);

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Ok(new
            {
                id = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? Guid.Empty.ToString(),
                email = User.FindFirstValue(ClaimTypes.Email) ?? "dev@localhost",
                fullName = User.Identity?.Name ?? "Local Developer",
                role = User.FindFirstValue(ClaimTypes.Role) ?? Roles.Admin,
                teamName = "Local Dev",
                mustChangePassword = false,
                mode = "local_demo",
            });
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Unauthorized();
        }

        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive && u.ArchivedAt == null, ct);
        if (user is null)
        {
            return Unauthorized();
        }

        var cred = await db.LocalCredentials.AsNoTracking()
            .FirstOrDefaultAsync(c => c.UserId == user.Id, ct);

        return Ok(new
        {
            id = user.Id,
            email = user.Email,
            fullName = user.FullName,
            role = user.AppRole,
            teamName = user.TeamName,
            mustChangePassword = cred?.MustChangePassword ?? false,
            mode = "authenticated",
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Database authentication is unavailable in InMemory mode." });
        }

        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
        {
            return BadRequest(new { error = "Email and password are required." });
        }

        var email = request.Email.Trim();
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == email, ct);

        if (user is null || !user.IsActive || user.ArchivedAt != null)
        {
            return Unauthorized(new { error = "Invalid email or password." });
        }

        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == user.Id, ct);
        if (cred is null)
        {
            return Unauthorized(new { error = "Invalid email or password." });
        }

        var now = DateTimeOffset.UtcNow;
        if (cred.LockedUntil.HasValue && cred.LockedUntil.Value > now)
        {
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = user.Id,
                SourceApp = "samsync",
                Action = "LoginLocked",
                EntitySchema = "shared",
                EntityTable = "local_credentials",
                EntityId = user.Id,
                DiffJson = JsonSerializer.Serialize(new { lockedUntil = cred.LockedUntil }),
                OccurredAt = now,
            });
            await db.SaveChangesAsync(ct);

            return StatusCode(StatusCodes.Status423Locked,
                new { error = "Account temporarily locked after failed attempts. Try again later." });
        }

        if (!PasswordHashing.VerifyPassword(cred.PasswordHash, request.Password))
        {
            cred.FailedAttempts += 1;
            cred.UpdatedAt = now;
            if (cred.FailedAttempts >= MaxFailedAttempts)
            {
                cred.LockedUntil = now.Add(LockoutDuration);
            }

            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = user.Id,
                SourceApp = "samsync",
                Action = "LoginFailed",
                EntitySchema = "shared",
                EntityTable = "local_credentials",
                EntityId = user.Id,
                DiffJson = JsonSerializer.Serialize(new
                {
                    failedAttempts = cred.FailedAttempts,
                    locked = cred.LockedUntil.HasValue,
                }),
                OccurredAt = now,
            });
            await db.SaveChangesAsync(ct);

            return Unauthorized(new { error = "Invalid email or password." });
        }

        cred.FailedAttempts = 0;
        cred.LockedUntil = null;
        cred.LastLoginAt = now;
        cred.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = user.Id,
            SourceApp = "samsync",
            Action = "LoginSuccess",
            EntitySchema = "shared",
            EntityTable = "local_credentials",
            EntityId = user.Id,
            DiffJson = JsonSerializer.Serialize(new { rememberMe = request.RememberMe }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        SignedCookieAuthHandler.IssueSessionCookie(
            HttpContext,
            configuration,
            user.Id,
            user.Email,
            request.RememberMe);

        return Ok(new
        {
            id = user.Id,
            email = user.Email,
            fullName = user.FullName,
            role = user.AppRole,
            teamName = user.TeamName,
            mustChangePassword = cred.MustChangePassword,
            mode = "authenticated",
        });
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public IActionResult Logout()
    {
        SignedCookieAuthHandler.ClearSessionCookie(HttpContext);
        return Ok(new { loggedOut = true });
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Password management is unavailable in InMemory mode." });
        }

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 12)
        {
            return BadRequest(new { error = "New password must be at least 12 characters." });
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Unauthorized();
        }

        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive && u.ArchivedAt == null, ct);
        if (user is null)
        {
            return Unauthorized();
        }

        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (cred is null || !PasswordHashing.VerifyPassword(cred.PasswordHash, request.CurrentPassword))
        {
            return BadRequest(new { error = "Current password is incorrect." });
        }

        var now = DateTimeOffset.UtcNow;
        cred.PasswordHash = PasswordHashing.HashPassword(request.NewPassword);
        cred.MustChangePassword = false;
        cred.FailedAttempts = 0;
        cred.LockedUntil = null;
        cred.PasswordUpdatedAt = now;
        cred.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = user.Id,
            SourceApp = "samsync",
            Action = "PasswordChanged",
            EntitySchema = "shared",
            EntityTable = "local_credentials",
            EntityId = user.Id,
            DiffJson = "{}",
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        var rememberMe = string.Equals(User.FindFirstValue("remember_me"), "true", StringComparison.OrdinalIgnoreCase);
        SignedCookieAuthHandler.IssueSessionCookie(HttpContext, configuration, user.Id, user.Email, rememberMe);
        return Ok(new { mustChangePassword = false });
    }

    [HttpPost("admin/set-password")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> AdminSetPassword([FromBody] AdminSetPasswordRequest request, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Password management is unavailable in InMemory mode." });
        }

        if (string.IsNullOrWhiteSpace(request.Email) ||
            string.IsNullOrWhiteSpace(request.TemporaryPassword) ||
            request.TemporaryPassword.Length < 12)
        {
            return BadRequest(new { error = "Valid email and temporary password (at least 12 characters) are required." });
        }

        var email = request.Email.Trim();
        var targetUser = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == email && u.IsActive && u.ArchivedAt == null, ct);
        if (targetUser is null)
        {
            return NotFound(new { error = "Active user not found." });
        }

        var now = DateTimeOffset.UtcNow;
        var hash = PasswordHashing.HashPassword(request.TemporaryPassword);
        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == targetUser.Id, ct);

        if (cred is null)
        {
            cred = new SharedLocalCredential
            {
                UserId = targetUser.Id,
                PasswordHash = hash,
                MustChangePassword = request.MustChangePassword,
                FailedAttempts = 0,
                LockedUntil = null,
                PasswordUpdatedAt = now,
                UpdatedAt = now,
            };
            db.LocalCredentials.Add(cred);
        }
        else
        {
            cred.PasswordHash = hash;
            cred.MustChangePassword = request.MustChangePassword;
            cred.FailedAttempts = 0;
            cred.LockedUntil = null;
            cred.PasswordUpdatedAt = now;
            cred.UpdatedAt = now;
        }

        Guid? actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedActor)
            ? parsedActor
            : null;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "samsync",
            Action = "AdminResetPassword",
            EntitySchema = "shared",
            EntityTable = "local_credentials",
            EntityId = targetUser.Id,
            DiffJson = JsonSerializer.Serialize(new { mustChangePassword = request.MustChangePassword }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            userId = targetUser.Id,
            email = targetUser.Email,
            mustChangePassword = cred.MustChangePassword,
        });
    }
}
