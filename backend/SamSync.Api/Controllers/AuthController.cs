using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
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
    public sealed record ClientTokenRequest(string? GrantType, string? ClientId, string? ClientSecret);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
    public sealed record AdminSetPasswordRequest(string Email, string TemporaryPassword, bool MustChangePassword = true);
    public sealed record ForgotPasswordRequest(string Email);
    public sealed record SubmitAccessRequest(string FullName, string Email, string? TeamName, string RequestedRole, string? Justification);
    public sealed record ApproveAccessPayload(string? AssignedRole, string? ReviewNote);
    public sealed record DeclineAccessPayload(string? ReviewNote);
    public sealed record StartImpersonationPayload(string TargetUserId, string? Reason);
    public sealed record StopImpersonationPayload(
        string? ImpersonationSessionId = null,
        string? AdminFullName = null,
        string? AdminEmail = null,
        string? TargetUserId = null,
        string? TargetFullName = null,
        string? TargetEmail = null,
        string? TargetRole = null);

    private static object? BuildImpersonationInfo(ClaimsPrincipal principal)
    {
        var adminUserId = principal.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByUserIdClaim);
        if (string.IsNullOrWhiteSpace(adminUserId))
        {
            return null;
        }

        return new
        {
            impersonatedByUserId = adminUserId,
            impersonatedByEmail = principal.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByEmailClaim) ?? string.Empty,
            impersonatedByFullName = principal.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByNameClaim) ?? string.Empty,
            impersonatedByRole = principal.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByRoleClaim) ?? Roles.Admin,
            impersonationSessionId = principal.FindFirstValue(SignedCookieAuthHandler.ImpersonationSessionIdClaim) ?? string.Empty,
        };
    }

    private static readonly string[] RequestableRoles =
    [
        Roles.Lead,
        Roles.Consultant,
        Roles.Support,
        Roles.Cjt,
        Roles.ReadOnly,
    ];

    private static string GenerateTemporaryPassword()
    {
        var bytes = RandomNumberGenerator.GetBytes(9);
        return $"S@mSync-{Convert.ToHexString(bytes)[..12]}";
    }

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
                impersonation = (object?)null,
            });
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Unauthorized();
        }

        var user = HttpContext.Items.TryGetValue(SignedCookieAuthHandler.AuthenticatedUserItemKey, out var cached)
            && cached is SharedUser cachedUser
            ? cachedUser
            : await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive && u.ArchivedAt == null, ct);
        if (user is null)
        {
            return Unauthorized();
        }

        var impersonation = BuildImpersonationInfo(User);
        var mustChangePassword = false;
        if (impersonation is null)
        {
            mustChangePassword = await db.LocalCredentials.AsNoTracking()
                .Where(c => c.UserId == user.Id)
                .Select(c => (bool?)c.MustChangePassword)
                .FirstOrDefaultAsync(ct) ?? false;
        }

        return Ok(new
        {
            id = user.Id,
            email = user.Email,
            fullName = user.FullName,
            role = user.AppRole,
            teamName = user.TeamName,
            mustChangePassword,
            mode = "authenticated",
            impersonation,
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
            impersonation = (object?)null,
        });
    }

    [HttpPost("token")]
    [AllowAnonymous]
    public async Task<IActionResult> IssueClientToken(CancellationToken ct)
    {
        string? grantType = null;
        string? clientId = null;
        string? clientSecret = null;

        if (Request.HasFormContentType)
        {
            var form = await Request.ReadFormAsync(ct);
            grantType = form["grant_type"].FirstOrDefault();
            clientId = form["client_id"].FirstOrDefault();
            clientSecret = form["client_secret"].FirstOrDefault();
        }
        else if (Request.ContentLength is > 0)
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(Request.Body, cancellationToken: ct);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    grantType = ReadCaseInsensitiveProp(doc.RootElement, "grant_type", "grantType");
                    clientId = ReadCaseInsensitiveProp(doc.RootElement, "client_id", "clientId");
                    clientSecret = ReadCaseInsensitiveProp(doc.RootElement, "client_secret", "clientSecret");
                }
            }
            catch (JsonException)
            {
                return BadRequest(new { error = "invalid_request", error_description = "Invalid JSON body." });
            }
        }

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            var (hdrId, hdrSecret) = ApiClientAuthService.ExtractClientPair(Request);
            clientId ??= hdrId;
            clientSecret ??= hdrSecret;
        }

        grantType = string.IsNullOrWhiteSpace(grantType) ? "client_credentials" : grantType.Trim();
        if (!string.Equals(grantType, "client_credentials", StringComparison.Ordinal))
        {
            return BadRequest(new
            {
                error = "unsupported_grant_type",
                error_description = "Only grant_type=client_credentials is supported."
            });
        }

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            return Unauthorized(new
            {
                error = "invalid_client",
                error_description = "client_id and client_secret are required."
            });
        }

        var authService = services.GetRequiredService<ApiClientAuthService>();
        var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        var client = await authService.ValidateClientSecretAsync(clientId, clientSecret, remoteIp, ct);
        if (client is null)
        {
            return Unauthorized(new
            {
                error = "invalid_client",
                error_description = "Invalid, inactive, or expired API client credentials."
            });
        }

        var token = authService.IssueAccessToken(client, out var expiresIn);
        var permissions = ApiPermissionCatalog.DeserializePermissions(client.PermissionsJson);
        var scopes = ApiPermissionCatalog.ExpandScopes(permissions);

        return Ok(new
        {
            access_token = token,
            token_type = "Bearer",
            expires_in = expiresIn,
            scope = string.Join(' ', scopes),
            client_id = client.ClientId,
            permissions
        });
    }

    private static string? ReadCaseInsensitiveProp(JsonElement obj, string snakeKey, string camelKey)
    {
        if (obj.TryGetProperty(snakeKey, out var snakeEl) && snakeEl.ValueKind == JsonValueKind.String)
        {
            return snakeEl.GetString();
        }
        if (obj.TryGetProperty(camelKey, out var camelEl) && camelEl.ValueKind == JsonValueKind.String)
        {
            return camelEl.GetString();
        }
        return null;
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var adminUserIdRaw = User.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByUserIdClaim);
        if (!string.IsNullOrWhiteSpace(adminUserIdRaw))
        {
            var db = services.GetService<PlatformDbContext>();
            if (db is not null && Guid.TryParse(adminUserIdRaw, out var adminUserId))
            {
                Guid? targetUserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedTarget)
                    ? parsedTarget
                    : null;
                var now = DateTimeOffset.UtcNow;
                db.AuditLogs.Add(new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = adminUserId,
                    SourceApp = "samsync",
                    Action = "ImpersonationStopped",
                    EntitySchema = "shared",
                    EntityTable = "users",
                    EntityId = targetUserId,
                    DiffJson = JsonSerializer.Serialize(new
                    {
                        impersonationSessionId = User.FindFirstValue(SignedCookieAuthHandler.ImpersonationSessionIdClaim) ?? string.Empty,
                        adminUserId,
                        adminEmail = User.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByEmailClaim) ?? string.Empty,
                        adminFullName = User.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByNameClaim) ?? string.Empty,
                        targetUserId = targetUserId?.ToString() ?? string.Empty,
                        targetEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
                        targetFullName = User.Identity?.Name ?? string.Empty,
                        targetRole = User.FindFirstValue(ClaimTypes.Role) ?? Roles.ReadOnly,
                        stoppedAt = now,
                        stopReason = "Logout",
                    }),
                    OccurredAt = now,
                });
                await db.SaveChangesAsync(ct);
            }
        }

        SignedCookieAuthHandler.ClearSessionCookie(HttpContext);
        return Ok(new { loggedOut = true });
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(User.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByUserIdClaim)))
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new { error = "Password cannot be changed while impersonating another user." });
        }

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

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
        {
            return BadRequest(new { error = "Please enter a valid work email address." });
        }

        var db = services.GetService<PlatformDbContext>();
        var email = request.Email.Trim();

        if (db is not null)
        {
            var now = DateTimeOffset.UtcNow;
            var user = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Email == email && u.IsActive && u.ArchivedAt == null, ct);

            if (user is not null)
            {
                var adminIds = await db.Users.AsNoTracking()
                    .Where(u => u.AppRole == Roles.Admin && u.IsActive && u.ArchivedAt == null)
                    .Select(u => u.Id)
                    .ToListAsync(ct);

                foreach (var adminId in adminIds)
                {
                    db.Notifications.Add(new PlatformNotification
                    {
                        Id = Guid.NewGuid(),
                        RecipientUserId = adminId,
                        SourceApp = "samsync",
                        EventType = "PasswordResetRequested",
                        DedupeKey = $"pw-reset:{user.Id}:{adminId}:{now.ToUnixTimeSeconds()}",
                        Title = $"Password reset requested: {user.FullName}",
                        Message = $"{user.Email} requested a password reset. Automated email is not connected yet — issue a temporary password in Users & Roles.",
                        DeepLinkUrl = "/users",
                        IsRead = false,
                        DeliveryLogsJson = "[]",
                        CreatedAt = now,
                    });
                }

                db.AuditLogs.Add(new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = user.Id,
                    SourceApp = "samsync",
                    Action = "PasswordResetRequested",
                    EntitySchema = "shared",
                    EntityTable = "local_credentials",
                    EntityId = user.Id,
                    DiffJson = JsonSerializer.Serialize(new { email = user.Email, mailConnected = false }),
                    OccurredAt = now,
                });

                await db.SaveChangesAsync(ct);
            }
        }

        return Ok(new
        {
            submitted = true,
            mailConnected = false,
            message = "Automated reset emails are not connected yet. If an active account matches this email, SAMSync Admins have been alerted to issue a temporary password.",
        });
    }

    [HttpPost("request-access")]
    [AllowAnonymous]
    public async Task<IActionResult> RequestAccess([FromBody] SubmitAccessRequest request, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Access requests are unavailable in InMemory mode." });
        }

        if (string.IsNullOrWhiteSpace(request.FullName) ||
            string.IsNullOrWhiteSpace(request.Email) ||
            !request.Email.Contains('@'))
        {
            return BadRequest(new { error = "Full name and a valid work email address are required." });
        }

        var email = request.Email.Trim();
        var fullName = request.FullName.Trim();

        var existingActiveUser = await db.Users.AsNoTracking()
            .AnyAsync(u => u.Email == email && u.IsActive && u.ArchivedAt == null, ct);
        if (existingActiveUser)
        {
            return Conflict(new
            {
                error = "An active SAMSync account already exists for this email. Use Sign In or Forgot Password.",
            });
        }

        var existingPending = await db.AccessRequests.AsNoTracking()
            .AnyAsync(r => r.Email == email && r.Status == "Pending", ct);
        if (existingPending)
        {
            return Conflict(new
            {
                error = "An access request for this email is already pending Admin review.",
            });
        }

        var requestedRole = RequestableRoles.FirstOrDefault(
            r => string.Equals(r, request.RequestedRole?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? Roles.ReadOnly;

        var now = DateTimeOffset.UtcNow;
        var entity = new SharedAccessRequest
        {
            Id = Guid.NewGuid(),
            FullName = fullName,
            Email = email,
            TeamName = string.IsNullOrWhiteSpace(request.TeamName) ? null : request.TeamName.Trim(),
            RequestedRole = requestedRole,
            Justification = string.IsNullOrWhiteSpace(request.Justification) ? null : request.Justification.Trim(),
            Status = "Pending",
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.AccessRequests.Add(entity);

        var adminIds = await db.Users.AsNoTracking()
            .Where(u => u.AppRole == Roles.Admin && u.IsActive && u.ArchivedAt == null)
            .Select(u => u.Id)
            .ToListAsync(ct);

        foreach (var adminId in adminIds)
        {
            db.Notifications.Add(new PlatformNotification
            {
                Id = Guid.NewGuid(),
                RecipientUserId = adminId,
                SourceApp = "samsync",
                EventType = "AccessRequestSubmitted",
                DedupeKey = $"access-req:{entity.Id}:{adminId}",
                Title = $"Access request: {entity.FullName}",
                Message = $"{entity.Email} requested {entity.RequestedRole} access" +
                          (string.IsNullOrWhiteSpace(entity.TeamName) ? "." : $" ({entity.TeamName})."),
                DeepLinkUrl = "/users",
                IsRead = false,
                DeliveryLogsJson = "[]",
                CreatedAt = now,
            });
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = null,
            SourceApp = "samsync",
            Action = "AccessRequestSubmitted",
            EntitySchema = "shared",
            EntityTable = "access_requests",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { email = entity.Email, requestedRole = entity.RequestedRole }),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return Created($"/api/auth/access-requests/{entity.Id}", new
        {
            id = entity.Id,
            status = entity.Status,
            message = "Your access request has been submitted. SAMSync Admins have been alerted to approve or decline it.",
        });
    }

    [HttpGet("access-requests")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> ListAccessRequests(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Ok(new
            {
                pendingCount = 0,
                requests = Array.Empty<object>(),
                passwordResetAlerts = Array.Empty<object>(),
            });
        }

        Guid? currentAdminId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedId)
            ? parsedId
            : null;

        var requests = await db.AccessRequests.AsNoTracking()
            .OrderByDescending(r => r.Status == "Pending")
            .ThenByDescending(r => r.CreatedAt)
            .Take(100)
            .Select(r => new
            {
                id = r.Id,
                fullName = r.FullName,
                email = r.Email,
                teamName = r.TeamName,
                requestedRole = r.RequestedRole,
                justification = r.Justification,
                status = r.Status,
                reviewedAt = r.ReviewedAt,
                reviewNote = r.ReviewNote,
                createdAt = r.CreatedAt,
            })
            .ToListAsync(ct);

        var resetAlertsQuery = db.Notifications.AsNoTracking()
            .Where(n => n.EventType == "PasswordResetRequested" && !n.IsRead);

        if (currentAdminId.HasValue)
        {
            resetAlertsQuery = resetAlertsQuery.Where(n => n.RecipientUserId == currentAdminId.Value);
        }

        var passwordResetAlerts = await resetAlertsQuery
            .OrderByDescending(n => n.CreatedAt)
            .Take(25)
            .Select(n => new
            {
                id = n.Id,
                title = n.Title,
                message = n.Message,
                createdAt = n.CreatedAt,
            })
            .ToListAsync(ct);

        var pendingCount = requests.Count(r => r.status == "Pending");
        return Ok(new
        {
            pendingCount,
            requests,
            passwordResetAlerts,
        });
    }

    [HttpPost("access-requests/{id:guid}/approve")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> ApproveAccessRequest(
        Guid id,
        [FromBody] ApproveAccessPayload? request,
        CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Access request approvals are unavailable in InMemory mode." });
        }

        var accessRequest = await db.AccessRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (accessRequest is null)
        {
            return NotFound(new { error = "Access request not found." });
        }

        if (!string.Equals(accessRequest.Status, "Pending", StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new { error = $"Access request has already been {accessRequest.Status.ToLowerInvariant()}." });
        }

        var assignedRole = Roles.All.FirstOrDefault(
            r => string.Equals(r, request?.AssignedRole?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? Roles.All.FirstOrDefault(
                r => string.Equals(r, accessRequest.RequestedRole, StringComparison.OrdinalIgnoreCase))
            ?? Roles.ReadOnly;

        var now = DateTimeOffset.UtcNow;
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == accessRequest.Email, ct);
        if (user is null)
        {
            user = new SharedUser
            {
                Id = Guid.NewGuid(),
                FullName = accessRequest.FullName,
                Email = accessRequest.Email,
                AppRole = assignedRole,
                TeamName = accessRequest.TeamName,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Users.Add(user);
        }
        else
        {
            user.FullName = accessRequest.FullName;
            user.AppRole = assignedRole;
            if (!string.IsNullOrWhiteSpace(accessRequest.TeamName))
            {
                user.TeamName = accessRequest.TeamName;
            }
            user.IsActive = true;
            user.ArchivedAt = null;
            user.UpdatedAt = now;
        }

        var temporaryPassword = GenerateTemporaryPassword();
        var passwordHash = PasswordHashing.HashPassword(temporaryPassword);
        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == user.Id, ct);
        if (cred is null)
        {
            cred = new SharedLocalCredential
            {
                UserId = user.Id,
                PasswordHash = passwordHash,
                MustChangePassword = true,
                FailedAttempts = 0,
                LockedUntil = null,
                PasswordUpdatedAt = now,
                UpdatedAt = now,
            };
            db.LocalCredentials.Add(cred);
        }
        else
        {
            cred.PasswordHash = passwordHash;
            cred.MustChangePassword = true;
            cred.FailedAttempts = 0;
            cred.LockedUntil = null;
            cred.PasswordUpdatedAt = now;
            cred.UpdatedAt = now;
        }

        Guid? actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedActor)
            ? parsedActor
            : null;

        accessRequest.Status = "Approved";
        accessRequest.ReviewedByUserId = actorId;
        accessRequest.ReviewedAt = now;
        accessRequest.ReviewNote = string.IsNullOrWhiteSpace(request?.ReviewNote) ? null : request.ReviewNote.Trim();
        accessRequest.UpdatedAt = now;

        var prefix = $"access-req:{accessRequest.Id}:";
        var alerts = await db.Notifications
            .Where(n => n.DedupeKey != null && n.DedupeKey.StartsWith(prefix) && !n.IsRead)
            .ToListAsync(ct);
        foreach (var alert in alerts)
        {
            alert.IsRead = true;
            alert.ReadAt = now;
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "samsync",
            Action = "AccessRequestApproved",
            EntitySchema = "shared",
            EntityTable = "access_requests",
            EntityId = accessRequest.Id,
            DiffJson = JsonSerializer.Serialize(new { email = user.Email, assignedRole, userId = user.Id }),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            requestId = accessRequest.Id,
            userId = user.Id,
            email = user.Email,
            fullName = user.FullName,
            assignedRole,
            temporaryPassword,
        });
    }

    [HttpPost("access-requests/{id:guid}/decline")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> DeclineAccessRequest(
        Guid id,
        [FromBody] DeclineAccessPayload? request,
        CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Access request reviews are unavailable in InMemory mode." });
        }

        var accessRequest = await db.AccessRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (accessRequest is null)
        {
            return NotFound(new { error = "Access request not found." });
        }

        if (!string.Equals(accessRequest.Status, "Pending", StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new { error = $"Access request has already been {accessRequest.Status.ToLowerInvariant()}." });
        }

        Guid? actorId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedActor)
            ? parsedActor
            : null;
        var now = DateTimeOffset.UtcNow;

        accessRequest.Status = "Declined";
        accessRequest.ReviewedByUserId = actorId;
        accessRequest.ReviewedAt = now;
        accessRequest.ReviewNote = string.IsNullOrWhiteSpace(request?.ReviewNote) ? null : request.ReviewNote.Trim();
        accessRequest.UpdatedAt = now;

        var prefix = $"access-req:{accessRequest.Id}:";
        var alerts = await db.Notifications
            .Where(n => n.DedupeKey != null && n.DedupeKey.StartsWith(prefix) && !n.IsRead)
            .ToListAsync(ct);
        foreach (var alert in alerts)
        {
            alert.IsRead = true;
            alert.ReadAt = now;
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "samsync",
            Action = "AccessRequestDeclined",
            EntitySchema = "shared",
            EntityTable = "access_requests",
            EntityId = accessRequest.Id,
            DiffJson = JsonSerializer.Serialize(new { email = accessRequest.Email }),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            requestId = accessRequest.Id,
            status = accessRequest.Status,
        });
    }

    [HttpPost("notifications/{id:guid}/dismiss")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> DismissNotification(Guid id, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Ok(new { dismissed = true });
        }

        var target = await db.Notifications.FirstOrDefaultAsync(n => n.Id == id, ct);
        if (target is null)
        {
            return NotFound();
        }

        var now = DateTimeOffset.UtcNow;
        var siblingAlerts = await db.Notifications
            .Where(n => n.EventType == target.EventType &&
                        n.Title == target.Title &&
                        n.Message == target.Message &&
                        !n.IsRead)
            .ToListAsync(ct);

        foreach (var alert in siblingAlerts)
        {
            alert.IsRead = true;
            alert.ReadAt = now;
        }

        if (!target.IsRead)
        {
            target.IsRead = true;
            target.ReadAt = now;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { dismissed = true });
    }

    [HttpPost("impersonate/start")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> StartImpersonation(
        [FromBody] StartImpersonationPayload request,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(User.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByUserIdClaim)))
        {
            return BadRequest(new { error = "Already impersonating a user. Stop the current impersonation session first." });
        }

        if (string.IsNullOrWhiteSpace(request.TargetUserId))
        {
            return BadRequest(new { error = "Target user ID is required." });
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        var now = DateTimeOffset.UtcNow;
        var impersonationSessionId = Guid.NewGuid();
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            var store = services.GetService<InMemoryStore>();
            var target = store?.Users.FirstOrDefault(u => u.Id == request.TargetUserId.Trim());
            if (target is null || !target.IsActive)
            {
                return NotFound(new { error = "Active target user not found." });
            }

            var adminEmail = User.FindFirstValue(ClaimTypes.Email) ?? "dev@localhost";
            var adminName = User.Identity?.Name ?? "Local Developer";
            var adminId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "usr-001";

            if (string.Equals(target.Email, adminEmail, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(target.Id, adminId, StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { error = "Cannot impersonate your own account." });
            }

            store!.ImpersonationLogs.Insert(0, new ImpersonationLogEntry(
                Id: Guid.NewGuid().ToString(),
                Action: "ImpersonationStarted",
                ImpersonationSessionId: impersonationSessionId.ToString(),
                AdminUserId: adminId,
                AdminFullName: adminName,
                AdminEmail: adminEmail,
                TargetUserId: target.Id,
                TargetFullName: target.FullName,
                TargetEmail: target.Email,
                TargetRole: target.Role,
                Reason: reason,
                StopReason: null,
                OccurredAt: now.ToString("O")));

            return Ok(new
            {
                id = target.Id,
                email = target.Email,
                fullName = target.FullName,
                role = target.Role,
                teamName = target.TeamName,
                mustChangePassword = false,
                mode = "local_demo",
                impersonation = new
                {
                    impersonatedByUserId = adminId,
                    impersonatedByEmail = adminEmail,
                    impersonatedByFullName = adminName,
                    impersonatedByRole = Roles.Admin,
                    impersonationSessionId = impersonationSessionId.ToString(),
                },
            });
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminGuid))
        {
            return Unauthorized();
        }

        if (!Guid.TryParse(request.TargetUserId.Trim(), out var targetGuid))
        {
            return BadRequest(new { error = "Invalid target user ID." });
        }

        if (targetGuid == adminGuid)
        {
            return BadRequest(new { error = "Cannot impersonate your own account." });
        }

        var adminUser = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == adminGuid && u.IsActive && u.ArchivedAt == null, ct);
        if (adminUser is null || !string.Equals(adminUser.AppRole, Roles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            return Forbid();
        }

        var targetUser = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == targetGuid && u.IsActive && u.ArchivedAt == null, ct);
        if (targetUser is null)
        {
            return NotFound(new { error = "Active target user not found." });
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = adminUser.Id,
            SourceApp = "samsync",
            Action = "ImpersonationStarted",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = targetUser.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                impersonationSessionId = impersonationSessionId.ToString(),
                adminUserId = adminUser.Id.ToString(),
                adminEmail = adminUser.Email,
                adminFullName = adminUser.FullName,
                targetUserId = targetUser.Id.ToString(),
                targetEmail = targetUser.Email,
                targetFullName = targetUser.FullName,
                targetRole = targetUser.AppRole,
                reason,
                startedAt = now,
            }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        var rememberMe = string.Equals(User.FindFirstValue("remember_me"), "true", StringComparison.OrdinalIgnoreCase);
        SignedCookieAuthHandler.IssueSessionCookie(
            HttpContext,
            configuration,
            adminUser.Id,
            adminUser.Email,
            rememberMe,
            targetUser.Id,
            impersonationSessionId);

        return Ok(new
        {
            id = targetUser.Id,
            email = targetUser.Email,
            fullName = targetUser.FullName,
            role = targetUser.AppRole,
            teamName = targetUser.TeamName,
            mustChangePassword = false,
            mode = "authenticated",
            impersonation = new
            {
                impersonatedByUserId = adminUser.Id.ToString(),
                impersonatedByEmail = adminUser.Email,
                impersonatedByFullName = adminUser.FullName,
                impersonatedByRole = adminUser.AppRole,
                impersonationSessionId = impersonationSessionId.ToString(),
            },
        });
    }

    [HttpPost("impersonate/stop")]
    [Authorize]
    public async Task<IActionResult> StopImpersonation(
        [FromBody] StopImpersonationPayload? request,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<PlatformDbContext>();

        if (db is null)
        {
            var store = services.GetService<InMemoryStore>();
            if (store is not null)
            {
                store.ImpersonationLogs.Insert(0, new ImpersonationLogEntry(
                    Id: Guid.NewGuid().ToString(),
                    Action: "ImpersonationStopped",
                    ImpersonationSessionId: request?.ImpersonationSessionId ?? string.Empty,
                    AdminUserId: "usr-001",
                    AdminFullName: request?.AdminFullName ?? User.Identity?.Name ?? "Local Admin",
                    AdminEmail: request?.AdminEmail ?? User.FindFirstValue(ClaimTypes.Email) ?? "dev@localhost",
                    TargetUserId: request?.TargetUserId ?? string.Empty,
                    TargetFullName: request?.TargetFullName ?? string.Empty,
                    TargetEmail: request?.TargetEmail ?? string.Empty,
                    TargetRole: request?.TargetRole ?? Roles.ReadOnly,
                    Reason: null,
                    StopReason: "ManualStop",
                    OccurredAt: now.ToString("O")));
            }

            return Ok(new { stopped = true, mode = "local_demo" });
        }

        var adminIdRaw = User.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByUserIdClaim);
        if (!Guid.TryParse(adminIdRaw, out var adminGuid))
        {
            return BadRequest(new { error = "Not currently impersonating a user." });
        }

        var adminUser = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == adminGuid && u.IsActive && u.ArchivedAt == null, ct);
        if (adminUser is null)
        {
            SignedCookieAuthHandler.ClearSessionCookie(HttpContext);
            return Unauthorized();
        }

        Guid? targetGuid = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedTarget)
            ? parsedTarget
            : null;
        var sessionId = User.FindFirstValue(SignedCookieAuthHandler.ImpersonationSessionIdClaim) ?? string.Empty;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = adminUser.Id,
            SourceApp = "samsync",
            Action = "ImpersonationStopped",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = targetGuid,
            DiffJson = JsonSerializer.Serialize(new
            {
                impersonationSessionId = sessionId,
                adminUserId = adminUser.Id.ToString(),
                adminEmail = adminUser.Email,
                adminFullName = adminUser.FullName,
                targetUserId = targetGuid?.ToString() ?? string.Empty,
                targetEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
                targetFullName = User.Identity?.Name ?? string.Empty,
                targetRole = User.FindFirstValue(ClaimTypes.Role) ?? Roles.ReadOnly,
                stoppedAt = now,
                stopReason = "ManualStop",
            }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        var rememberMe = string.Equals(User.FindFirstValue("remember_me"), "true", StringComparison.OrdinalIgnoreCase);
        SignedCookieAuthHandler.IssueSessionCookie(
            HttpContext,
            configuration,
            adminUser.Id,
            adminUser.Email,
            rememberMe);

        var cred = await db.LocalCredentials.AsNoTracking()
            .FirstOrDefaultAsync(c => c.UserId == adminUser.Id, ct);

        return Ok(new
        {
            id = adminUser.Id,
            email = adminUser.Email,
            fullName = adminUser.FullName,
            role = adminUser.AppRole,
            teamName = adminUser.TeamName,
            mustChangePassword = cred?.MustChangePassword ?? false,
            mode = "authenticated",
            impersonation = (object?)null,
        });
    }

    [HttpGet("impersonation-logs")]
    [Authorize(Policy = AuthorizationPolicies.UsersManage)]
    public async Task<IActionResult> ListImpersonationLogs(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            var store = services.GetService<InMemoryStore>();
            var entries = (store?.ImpersonationLogs ?? [])
                .OrderByDescending(l => l.OccurredAt)
                .Take(100)
                .ToList();
            return Ok(entries);
        }

        var logs = await db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == "ImpersonationStarted" || a.Action == "ImpersonationStopped")
            .OrderByDescending(a => a.OccurredAt)
            .Take(100)
            .ToListAsync(ct);

        var result = logs.Select(l =>
        {
            using var doc = ParseJsonSafe(l.DiffJson);
            var root = doc?.RootElement;
            return new ImpersonationLogEntry(
                Id: l.Id.ToString(),
                Action: l.Action,
                ImpersonationSessionId: ReadJsonString(root, "impersonationSessionId"),
                AdminUserId: ReadJsonString(root, "adminUserId", l.ActorUserId?.ToString() ?? string.Empty),
                AdminFullName: ReadJsonString(root, "adminFullName"),
                AdminEmail: ReadJsonString(root, "adminEmail"),
                TargetUserId: ReadJsonString(root, "targetUserId", l.EntityId?.ToString() ?? string.Empty),
                TargetFullName: ReadJsonString(root, "targetFullName"),
                TargetEmail: ReadJsonString(root, "targetEmail"),
                TargetRole: ReadJsonString(root, "targetRole", Roles.ReadOnly),
                Reason: ReadNullableJsonString(root, "reason"),
                StopReason: ReadNullableJsonString(root, "stopReason"),
                OccurredAt: l.OccurredAt.ToString("O"));
        }).ToList();

        return Ok(result);
    }

    [HttpGet("impersonate/consume")]
    [AllowAnonymous]
    public async Task<IActionResult> ConsumeImpersonationHandoff([FromQuery] string? token, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Redirect("/");
        }

        var signingKey = configuration["AUTH_SIGNING_KEY"] ?? string.Empty;
        if (!ImpersonationHandoffTokens.TryValidateToken(signingKey, token, "samsync", out var payload) || payload is null)
        {
            return Unauthorized(new { error = "Invalid or expired impersonation handoff token." });
        }

        var now = DateTimeOffset.UtcNow;
        var claimedCount = await db.ImpersonationHandoffs
            .Where(h => h.Nonce == payload.Nonce
                        && h.TargetApp == "samsync"
                        && h.AdminUserId == payload.AdminUserId
                        && h.TargetUserId == payload.TargetUserId
                        && h.ImpersonationSessionId == payload.ImpersonationSessionId
                        && h.ConsumedAt == null
                        && h.ExpiresAt > now)
            .ExecuteUpdateAsync(
                s => s.SetProperty(h => h.ConsumedAt, now),
                ct);

        if (claimedCount != 1)
        {
            return Unauthorized(new { error = "Impersonation handoff token has already been used or expired." });
        }

        var users = await db.Users.AsNoTracking()
            .Where(u => (u.Id == payload.AdminUserId || u.Id == payload.TargetUserId)
                        && u.IsActive
                        && u.ArchivedAt == null)
            .ToListAsync(ct);

        var adminUser = users.FirstOrDefault(u => u.Id == payload.AdminUserId);
        var targetUser = users.FirstOrDefault(u => u.Id == payload.TargetUserId);
        if (adminUser is null ||
            !string.Equals(adminUser.AppRole, Roles.Admin, StringComparison.OrdinalIgnoreCase) ||
            targetUser is null)
        {
            return Forbid();
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = adminUser.Id,
            SourceApp = "samsync",
            Action = "ImpersonationHandoffConsumed",
            EntitySchema = "shared",
            EntityTable = "impersonation_handoffs",
            EntityId = targetUser.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                impersonationSessionId = payload.ImpersonationSessionId.ToString(),
                adminUserId = adminUser.Id.ToString(),
                adminEmail = adminUser.Email,
                adminFullName = adminUser.FullName,
                targetUserId = targetUser.Id.ToString(),
                targetEmail = targetUser.Email,
                targetFullName = targetUser.FullName,
                targetRole = targetUser.AppRole,
            }),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        SignedCookieAuthHandler.IssueSessionCookie(
            HttpContext,
            configuration,
            adminUser.Id,
            adminUser.Email,
            rememberMe: false,
            targetUser.Id,
            payload.ImpersonationSessionId);

        return Redirect("/");
    }

    private static JsonDocument? ParseJsonSafe(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonDocument.Parse(json); }
        catch { return null; }
    }

    private static string ReadJsonString(JsonElement? root, string propertyName, string fallback = "")
    {
        if (root is not JsonElement el || !el.TryGetProperty(propertyName, out var prop))
            return fallback;
        return prop.ValueKind == JsonValueKind.String ? (prop.GetString() ?? fallback) : fallback;
    }

    private static string? ReadNullableJsonString(JsonElement? root, string propertyName)
    {
        if (root is not JsonElement el || !el.TryGetProperty(propertyName, out var prop))
            return null;
        return prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
    }
}
