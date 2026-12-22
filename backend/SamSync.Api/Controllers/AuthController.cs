using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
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
    /// <summary>What request-access always answers (issue #14). If the email already has an account, Sign In or Forgot Password still work.</summary>
    public const string AccessRequestReceived =
        "Thanks. If this email doesn't already have access, SAMSync Admins have been asked to approve it. " +
        "If you already have an account, use Sign In or Forgot password.";
    public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);
    public sealed record ClientTokenRequest(string? GrantType, string? ClientId, string? ClientSecret);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
    public sealed record ForgotPasswordRequest(string Email);
    public sealed record SubmitAccessRequest(string FullName, string Email, string? TeamName, string RequestedRole, string? Justification);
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

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var db = services.GetLivePlatformDb();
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
    [EnableRateLimiting(AuthRateLimits.Login)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var db = services.GetLivePlatformDb();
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
            // Issue #14: as slow as a real check, so the timing doesn't say whether the email exists
            PasswordHashing.VerifyAgainstNobody(request.Password);
            return Unauthorized(new { error = "Invalid email or password." });
        }

        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == user.Id, ct);
        if (cred is null)
        {
            PasswordHashing.VerifyAgainstNobody(request.Password);
            return Unauthorized(new { error = "Invalid email or password." });
        }

        var now = DateTimeOffset.UtcNow;
        if ((cred.LockedUntil.HasValue && cred.LockedUntil.Value > now) ||
            !await LoginLockout.TryCountAttemptAsync(db, user.Id, now, ct))
        {
            await db.Entry(cred).ReloadAsync(ct);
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

        // Reload what the count just wrote, so the reset below is seen as a change.
        await db.Entry(cred).ReloadAsync(ct);
        if (!PasswordHashing.VerifyPassword(cred.PasswordHash, request.Password))
        {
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
            request.RememberMe,
            sessionVersion: user.SessionVersion);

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
    [EnableRateLimiting(AuthRateLimits.Token)]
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
            var db = services.GetLivePlatformDb();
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

        // Ends every session of the person signed in (the Admin, when viewing as somebody else), so a copied cookie stops working.
        var sessionOwner = adminUserIdRaw ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (User.FindFirstValue(ApiClientAuthService.AuthTypeClaim) == ApiClientAuthService.AuthTypeUserSession &&
            services.GetLivePlatformDb() is { } sessions && Guid.TryParse(sessionOwner, out var ownerId) &&
            await sessions.Users.FirstOrDefaultAsync(u => u.Id == ownerId, ct) is { } owner)
        {
            owner.SessionVersion++;
            await sessions.SaveChangesAsync(ct);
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

        var db = services.GetLivePlatformDb();
        if (db is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Password management is unavailable in InMemory mode." });
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Unauthorized();
        }

        var user = await db.Users
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive && u.ArchivedAt == null, ct);
        if (user is null)
        {
            return Unauthorized();
        }

        // The same rules as the admin console and ORBIT (SamSyncOrbit.SharedData.Auth.PasswordRules)
        var problem = PasswordRules.Problem(request.NewPassword, user.FullName, user.Email);
        if (problem is not null)
        {
            return BadRequest(new { error = problem });
        }

        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (cred is null || !PasswordHashing.VerifyPassword(cred.PasswordHash, request.CurrentPassword))
        {
            return BadRequest(new { error = "Current password is incorrect." });
        }

        if (request.NewPassword == request.CurrentPassword)
        {
            return BadRequest(new { error = "Choose a different password from your current one." });
        }

        var now = DateTimeOffset.UtcNow;
        cred.PasswordHash = PasswordHashing.HashPassword(request.NewPassword);
        cred.MustChangePassword = false;
        cred.FailedAttempts = 0;
        cred.LockedUntil = null;
        cred.PasswordUpdatedAt = now;
        cred.UpdatedAt = now;
        user.SessionVersion++;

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
        SignedCookieAuthHandler.IssueSessionCookie(HttpContext, configuration, user.Id, user.Email, rememberMe, sessionVersion: user.SessionVersion);
        return Ok(new { mustChangePassword = false });
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimits.Requests)]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@'))
        {
            return BadRequest(new { error = "Please enter a valid work email address." });
        }

        var db = services.GetLivePlatformDb();
        var email = request.Email.Trim();

        if (db is not null)
        {
            var now = DateTimeOffset.UtcNow;
            var user = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Email == email && u.IsActive && u.ArchivedAt == null, ct);

            // Once per person per 15 minutes, so nobody can flood the Admins' notifications. The answer is the same either way.
            var alreadyAsked = user is not null && await db.AuditLogs.AnyAsync(
                l => l.Action == "PasswordResetRequested" && l.EntityId == user.Id && l.OccurredAt > now.AddMinutes(-15), ct);

            if (user is not null && !alreadyAsked)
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
    [EnableRateLimiting(AuthRateLimits.Requests)]
    public async Task<IActionResult> RequestAccess([FromBody] SubmitAccessRequest request, CancellationToken ct)
    {
        var db = services.GetLivePlatformDb();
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

        // Issue #14: the same answer whether or not the email already has an account or a pending request,
        // so this form can't be used to find out who works here. Nothing new is stored in those cases.
        var existingActiveUser = await db.Users.AsNoTracking()
            .AnyAsync(u => u.Email == email && u.IsActive && u.ArchivedAt == null, ct);
        var existingPending = !existingActiveUser && await db.AccessRequests.AsNoTracking()
            .AnyAsync(r => r.Email == email && r.Status == "Pending", ct);
        if (existingActiveUser || existingPending)
        {
            return Accepted(new { message = AccessRequestReceived });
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

        return Accepted(new { message = AccessRequestReceived });
    }

    [HttpPost("impersonate/stop")]
    [Authorize]
    public async Task<IActionResult> StopImpersonation(
        [FromBody] StopImpersonationPayload? request,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetLivePlatformDb();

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

        var adminUser = await db.Users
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
        adminUser.SessionVersion++; // the impersonation cookie must not outlive the impersonation
        await db.SaveChangesAsync(ct);

        var rememberMe = string.Equals(User.FindFirstValue("remember_me"), "true", StringComparison.OrdinalIgnoreCase);
        SignedCookieAuthHandler.IssueSessionCookie(
            HttpContext,
            configuration,
            adminUser.Id,
            adminUser.Email,
            rememberMe,
            sessionVersion: adminUser.SessionVersion);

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

    [HttpGet("impersonate/consume")]
    [AllowAnonymous]
    public async Task<IActionResult> ConsumeImpersonationHandoff([FromQuery] string? token, CancellationToken ct)
    {
        var db = services.GetLivePlatformDb();
        if (db is null)
        {
            return Redirect("/");
        }

        var signingKey = configuration["AUTH_SIGNING_KEY"] ?? string.Empty;
        if (!ImpersonationHandoffTokens.TryValidateToken(signingKey, token, "samsync", out var payload, TokenKeys.AcceptsLegacy(configuration[TokenKeys.AcceptLegacySetting])) || payload is null)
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
            targetUser is null ||
            string.Equals(targetUser.AppRole, Roles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            // An Admin may never impersonate another Admin (issue #13).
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
            payload.ImpersonationSessionId,
            adminUser.SessionVersion);

        return Redirect("/");
    }
}
