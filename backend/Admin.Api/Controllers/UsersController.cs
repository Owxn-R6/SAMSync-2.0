using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/users")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class UsersController(
    IServiceProvider services,
    IConfiguration configuration) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public sealed record SaveUserPayload(
        string FullName,
        string Email,
        string Role,
        string? TeamName,
        string? Specialties,
        string? ServiceNowUserId,
        bool IsActive = true,
        string? TemporaryPassword = null,
        bool MustChangePassword = true,
        string? SubRole = null,
        bool CanBeAssigned = true, // issue #486: on unless an admin unticks it (owner decision)
        List<WorkHandover.Choice>? Handovers = null); // who takes open work when the team changes, or they're switched off
    public sealed record ArchiveUserPayload(List<WorkHandover.Choice>? Handovers = null);

    // Sub-roles describe a user's function within a team and grant no permissions.
    // KEEP IN STEP with TEAM_SUB_ROLES in admin-frontend/src/pages/UsersPage.tsx
    private static readonly Dictionary<string, string[]> TeamSubRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SAM Technical"] = ["Consultant", "Support Analyst"],
    };

    /// <summary>The sub-role as saved (canonical case, or null), or an error when it doesn't belong to the team.</summary>
    private static (string? SubRole, string? Error) ResolveSubRole(string? teamName, string? subRole)
    {
        if (string.IsNullOrWhiteSpace(subRole)) return (null, null);
        var allowed = TeamSubRoles.TryGetValue(teamName?.Trim() ?? string.Empty, out var list) ? list : [];
        var match = allowed.FirstOrDefault(r => string.Equals(r, subRole.Trim(), StringComparison.OrdinalIgnoreCase));
        return match is null
            ? (null, $"'{subRole.Trim()}' isn't a sub-role of {(string.IsNullOrWhiteSpace(teamName) ? "no team" : teamName.Trim())}.")
            : (match, null);
    }

    public sealed record ResetPasswordPayload(string? TemporaryPassword = null, bool MustChangePassword = true);
    public sealed record ApproveAccessPayload(string? AssignedRole = null, string? ReviewNote = null);
    public sealed record DeclineAccessPayload(string? ReviewNote = null);
    public sealed record ImpersonateHandoffPayload(string TargetUserId, string TargetApp, string? Reason = null);

    private Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                return Ok(store.Users
                    .Where(u => u.ArchivedAt == null)
                    .OrderBy(u => u.FullName)
                    .Select(u => ToUserDto(u, false, null, null))
                    .ToList());
            }
        }

        var users = await db.Users.AsNoTracking()
            .Where(u => u.ArchivedAt == null)
            .OrderBy(u => u.FullName)
            .ToListAsync(ct);

        var creds = await db.LocalCredentials.AsNoTracking()
            .ToDictionaryAsync(c => c.UserId, ct);

        return Ok(users.Select(u =>
        {
            creds.TryGetValue(u.Id, out var c);
            return ToUserDto(u, c?.MustChangePassword ?? false, c?.LastLoginAt, c?.LockedUntil);
        }).ToList());
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveUserPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.FullName) || string.IsNullOrWhiteSpace(payload.Email))
        {
            return BadRequest(new { error = "Full name and email are required." });
        }

        var normalizedRole = AdminPolicies.AllRoles.FirstOrDefault(
            r => string.Equals(r, payload.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalizedRole is null)
        {
            return BadRequest(new { error = "Invalid role. Expected Admin, Lead, Consultant, Support, CJT, or ReadOnly." });
        }

        var (subRole, subRoleError) = ResolveSubRole(payload.TeamName, payload.SubRole);
        if (subRoleError is not null) return BadRequest(new { error = subRoleError });

        var email = payload.Email.Trim();
        var tempPassword = string.IsNullOrWhiteSpace(payload.TemporaryPassword)
            ? AdminInMemoryStore.GenerateTemporaryPassword()
            : payload.TemporaryPassword.Trim();
        // A password typed in by an admin must pass the same rules as one people choose themselves
        var typedProblem = string.IsNullOrWhiteSpace(payload.TemporaryPassword) ? null : PasswordRules.Problem(tempPassword, payload.FullName, email);
        if (typedProblem is not null) return BadRequest(new { error = typedProblem });
        var now = DateTimeOffset.UtcNow;

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                if (store.Users.Any(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase) && u.ArchivedAt == null))
                {
                    return Conflict(new { error = $"A user with email '{email}' already exists." });
                }

                var created = new SharedUser
                {
                    Id = Guid.NewGuid(),
                    FullName = payload.FullName.Trim(),
                    Email = email,
                    AppRole = normalizedRole,
                    TeamName = NullIfBlank(payload.TeamName),
                    SubRole = subRole,
                    Specialties = NullIfBlank(payload.Specialties),
                    ServicenowUserId = NullIfBlank(payload.ServiceNowUserId),
                    IsActive = payload.IsActive,
                    CanBeAssigned = payload.CanBeAssigned,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                store.Users.Add(created);
                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "UserCreated",
                    EntitySchema = "shared",
                    EntityTable = "users",
                    EntityId = created.Id,
                    DiffJson = JsonSerializer.Serialize(new { created.Email, created.AppRole }, JsonOptions),
                    OccurredAt = now,
                });

                return Created($"/api/users/{created.Id}", new
                {
                    user = ToUserDto(created, payload.MustChangePassword, null, null),
                    temporaryPassword = tempPassword,
                });
            }
        }

        if (await db.Users.AnyAsync(u => u.Email == email && u.ArchivedAt == null, ct))
        {
            return Conflict(new { error = $"A user with email '{email}' already exists." });
        }

        var user = new SharedUser
        {
            Id = Guid.NewGuid(),
            FullName = payload.FullName.Trim(),
            Email = email,
            AppRole = normalizedRole,
            TeamName = NullIfBlank(payload.TeamName),
            SubRole = subRole,
            Specialties = NullIfBlank(payload.Specialties),
            ServicenowUserId = NullIfBlank(payload.ServiceNowUserId),
            IsActive = payload.IsActive,
            CanBeAssigned = payload.CanBeAssigned,
            CreatedAt = now,
            UpdatedAt = now,
        };

        // The password row points at the user row, and the model doesn't link the two, so EF Core
        // could write them in either order. Save the user first, both inside one transaction.
        // Issue #29: a retried connection replays the whole transaction, from a clean change tracker
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);

            db.LocalCredentials.Add(new SharedLocalCredential
            {
                UserId = user.Id,
                PasswordHash = PasswordHashing.HashPassword(tempPassword),
                MustChangePassword = payload.MustChangePassword,
                FailedAttempts = 0,
                PasswordUpdatedAt = now,
                UpdatedAt = now,
            });

            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = CurrentAdminId(),
                SourceApp = "admin",
                Action = "UserCreated",
                EntitySchema = "shared",
                EntityTable = "users",
                EntityId = user.Id,
                DiffJson = JsonSerializer.Serialize(new { user.Email, user.AppRole }, JsonOptions),
                OccurredAt = now,
            });

            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
        });

        // Issue #148: a set-your-password link, emailed; shown to the Admin to pass on only when it couldn't be
        var invite = user.IsActive ? await AccountLinks.SendLinkAsync(services, db, user, AccountLinks.Invite, CurrentAdminId(), "admin", ct) : null;
        return Created($"/api/users/{user.Id}", new
        {
            user = ToUserDto(user, payload.MustChangePassword, null, null),
            temporaryPassword = tempPassword,
            invite,
        });
    }

    /// <summary>
    /// The open work a user has, before moving them to <paramref name="teamName"/> or, with <paramref name="leaving"/>, before
    /// switching them off or archiving them, and who could take each kind.
    /// </summary>
    [HttpGet("{id:guid}/handover")]
    public async Task<IActionResult> Handover(Guid id, [FromQuery] string? teamName, CancellationToken ct, [FromQuery] bool leaving = false)
    {
        // The sample-data console has no work to hand over
        if (services.GetService<SamSyncDbContext>() is not { } db) return Ok(new { items = Array.Empty<object>(), people = Array.Empty<object>() });
        if (!await db.Users.AnyAsync(u => u.Id == id && u.ArchivedAt == null, ct)) return NotFound(new { error = "User not found." });
        var items = await WorkHandover.OpenWorkAsync(db, id, ct);
        var people = await WorkHandover.PeopleAsync(db, id, ct);
        return Ok(new
        {
            items = items.Select(i => new
            {
                type = i.Type, id = i.Id, kind = i.Kind, label = i.Label, canKeep = !leaving && TeamWork.Allows(teamName, i.Kind),
                canLeave = leaving || WorkHandover.CanLeave(i.Kind, teamName, people)
            }),
            people = people.Select(p => new { id = p.Id, fullName = p.FullName, kinds = TeamWork.KindsFor(p.TeamName) })
        });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveUserPayload payload, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payload.FullName) || string.IsNullOrWhiteSpace(payload.Email))
        {
            return BadRequest(new { error = "Full name and email are required." });
        }

        var normalizedRole = AdminPolicies.AllRoles.FirstOrDefault(
            r => string.Equals(r, payload.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalizedRole is null)
        {
            return BadRequest(new { error = "Invalid role." });
        }

        var (subRole, subRoleError) = ResolveSubRole(payload.TeamName, payload.SubRole);
        if (subRoleError is not null) return BadRequest(new { error = subRoleError });

        var now = DateTimeOffset.UtcNow;
        var email = payload.Email.Trim();

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.Users.FirstOrDefault(u => u.Id == id && u.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "User not found." });

                mem.FullName = payload.FullName.Trim();
                mem.Email = email;
                mem.AppRole = normalizedRole;
                mem.TeamName = NullIfBlank(payload.TeamName);
                mem.SubRole = subRole;
                mem.Specialties = NullIfBlank(payload.Specialties);
                mem.ServicenowUserId = NullIfBlank(payload.ServiceNowUserId);
                mem.IsActive = payload.IsActive;
                mem.CanBeAssigned = payload.CanBeAssigned;
                mem.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "UserUpdated",
                    EntitySchema = "shared",
                    EntityTable = "users",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new { mem.Email, mem.AppRole, mem.IsActive, mem.CanBeAssigned }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(ToUserDto(mem, false, null, null));
            }
        }

        var entity = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "User not found." });

        var duplicate = await db.Users.AnyAsync(u => u.Id != id && u.Email == email && u.ArchivedAt == null, ct);
        if (duplicate) return Conflict(new { error = $"Another user already uses '{email}'." });

        var fromTeam = entity.TeamName;
        var leaving = entity.IsActive && !payload.IsActive;
        if (entity.AppRole != normalizedRole || (entity.IsActive && !payload.IsActive)) entity.SessionVersion++;
        entity.FullName = payload.FullName.Trim();
        entity.Email = email;
        entity.AppRole = normalizedRole;
        entity.TeamName = NullIfBlank(payload.TeamName);
        entity.SubRole = subRole;
        entity.Specialties = NullIfBlank(payload.Specialties);
        entity.ServicenowUserId = NullIfBlank(payload.ServiceNowUserId);
        entity.IsActive = payload.IsActive;
        entity.CanBeAssigned = payload.CanBeAssigned;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "UserUpdated",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.Email, entity.AppRole, entity.IsActive, entity.CanBeAssigned, fromTeam, entity.TeamName }, JsonOptions),
            OccurredAt = now,
        });

        // One save: the team change and the handovers happen together or not at all
        if ((leaving || TeamWork.Key(fromTeam) != TeamWork.Key(entity.TeamName))
            && await WorkHandover.ApplyAsync(db, entity, fromTeam, payload.Handovers ?? [], CurrentAdminId(), ct, leaving) is { } blocked)
            return Conflict(new { error = blocked });

        await db.SaveChangesAsync(ct);
        var cred = await db.LocalCredentials.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == entity.Id, ct);
        return Ok(ToUserDto(entity, cred?.MustChangePassword ?? false, cred?.LastLoginAt, cred?.LockedUntil));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ArchiveUserPayload? payload = null)
    {
        if (CurrentAdminId() == id)
        {
            return BadRequest(new { error = "You cannot archive your own active Admin account." });
        }

        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.Users.FirstOrDefault(u => u.Id == id && u.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "User not found." });
                mem.IsActive = false;
                mem.ArchivedAt = now;
                mem.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "UserArchived",
                    EntitySchema = "shared",
                    EntityTable = "users",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new { mem.Email }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(new { removed = true, id });
            }
        }

        var entity = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.ArchivedAt == null, ct);
        if (entity is null) return NotFound(new { error = "User not found." });

        entity.IsActive = false;
        entity.SessionVersion++;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "UserArchived",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = entity.Id,
            DiffJson = JsonSerializer.Serialize(new { entity.Email }, JsonOptions),
            OccurredAt = now,
        });

        if (payload?.Handovers is { Count: > 0 } chosen
            && await WorkHandover.ApplyAsync(db, entity, entity.TeamName, chosen, CurrentAdminId(), ct, leaving: true) is { } blocked)
            return Conflict(new { error = blocked });

        await db.SaveChangesAsync(ct);
        return Ok(new { removed = true, id });
    }

    [HttpPost("{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetPasswordPayload? payload, CancellationToken ct)
    {
        var tempPassword = string.IsNullOrWhiteSpace(payload?.TemporaryPassword)
            ? AdminInMemoryStore.GenerateTemporaryPassword()
            : payload.TemporaryPassword.Trim();
        var mustChange = payload?.MustChangePassword ?? true;
        // A password typed in by an admin must pass the same rules as one people choose themselves
        var typedProblem = string.IsNullOrWhiteSpace(payload?.TemporaryPassword) ? null : PasswordRules.Problem(tempPassword);
        if (typedProblem is not null) return BadRequest(new { error = typedProblem });
        var now = DateTimeOffset.UtcNow;

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var mem = store.Users.FirstOrDefault(u => u.Id == id && u.ArchivedAt == null);
                if (mem is null) return NotFound(new { error = "User not found." });

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "UserPasswordReset",
                    EntitySchema = "shared",
                    EntityTable = "local_credentials",
                    EntityId = mem.Id,
                    DiffJson = JsonSerializer.Serialize(new { mem.Email, mustChange }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(new { userId = mem.Id, email = mem.Email, temporaryPassword = tempPassword, mustChangePassword = mustChange });
            }
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.ArchivedAt == null, ct);
        if (user is null) return NotFound(new { error = "User not found." });

        var hash = PasswordHashing.HashPassword(tempPassword);
        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == user.Id, ct);
        if (cred is null)
        {
            cred = new SharedLocalCredential
            {
                UserId = user.Id,
                PasswordHash = hash,
                MustChangePassword = mustChange,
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
            cred.MustChangePassword = mustChange;
            cred.FailedAttempts = 0;
            cred.LockedUntil = null;
            cred.PasswordUpdatedAt = now;
            cred.UpdatedAt = now;
        }

        user.SessionVersion++;
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = "UserPasswordReset",
            EntitySchema = "shared",
            EntityTable = "local_credentials",
            EntityId = user.Id,
            DiffJson = JsonSerializer.Serialize(new { user.Email, mustChange }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return Ok(new { userId = user.Id, email = user.Email, temporaryPassword = tempPassword, mustChangePassword = mustChange });
    }

    /// <summary>
    /// Issue #148: emails the person a link to choose their own password: a 72-hour set-your-password link if they've never signed in,
    /// otherwise a 1-hour reset link. Their password and sessions stay as they are until they use it. When the email can't be sent,
    /// the answer carries the link for the Admin to pass on.
    /// </summary>
    [HttpPost("{id:guid}/send-reset-link")]
    public async Task<IActionResult> SendResetLink(Guid id, CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null) return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Reset links need the database." });

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.ArchivedAt == null, ct);
        if (user is null) return NotFound(new { error = "User not found." });
        if (!user.IsActive) return BadRequest(new { error = "This account is switched off. Switch it on before sending a link." });

        var neverSignedIn = await db.LocalCredentials.AsNoTracking().Where(c => c.UserId == id).Select(c => c.LastLoginAt).FirstOrDefaultAsync(ct) is null;
        var purpose = neverSignedIn ? AccountLinks.Invite : AccountLinks.Reset;
        var result = await AccountLinks.SendLinkAsync(services, db, user, purpose, CurrentAdminId(), "admin", ct);
        return Ok(new { purpose, result.Sent, result.EmailConnected, result.Detail, result.Link });
    }

    [HttpGet("access-requests")]
    public async Task<IActionResult> ListAccessRequests(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var reqs = store.AccessRequests
                    .OrderByDescending(r => r.Status == "Pending")
                    .ThenByDescending(r => r.CreatedAt)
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
                    .ToList();
                return Ok(new { pendingCount = reqs.Count(r => r.status == "Pending"), requests = reqs });
            }
        }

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

        return Ok(new { pendingCount = requests.Count(r => r.status == "Pending"), requests });
    }

    [HttpPost("access-requests/{id:guid}/approve")]
    public async Task<IActionResult> ApproveAccessRequest(Guid id, [FromBody] ApproveAccessPayload? request, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var tempPassword = AdminInMemoryStore.GenerateTemporaryPassword();

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var req = store.AccessRequests.FirstOrDefault(r => r.Id == id);
                if (req is null) return NotFound(new { error = "Access request not found." });
                if (!string.Equals(req.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                    return Conflict(new { error = $"Access request already {req.Status.ToLowerInvariant()}." });

                var assignedRole = AdminPolicies.AllRoles.FirstOrDefault(r => string.Equals(r, request?.AssignedRole?.Trim(), StringComparison.OrdinalIgnoreCase))
                                   ?? AdminPolicies.AllRoles.FirstOrDefault(r => string.Equals(r, req.RequestedRole, StringComparison.OrdinalIgnoreCase))
                                   ?? "ReadOnly";

                var user = new SharedUser
                {
                    Id = Guid.NewGuid(),
                    FullName = req.FullName,
                    Email = req.Email,
                    AppRole = assignedRole,
                    TeamName = req.TeamName,
                    IsActive = true,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                store.Users.Add(user);
                req.Status = "Approved";
                req.ReviewedAt = now;
                req.ReviewNote = NullIfBlank(request?.ReviewNote);
                req.UpdatedAt = now;

                store.AuditLogs.Insert(0, new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = CurrentAdminId(),
                    SourceApp = "admin",
                    Action = "AccessRequestApproved",
                    EntitySchema = "shared",
                    EntityTable = "access_requests",
                    EntityId = req.Id,
                    DiffJson = JsonSerializer.Serialize(new { user.Email, assignedRole }, JsonOptions),
                    OccurredAt = now,
                });

                return Ok(new { requestId = req.Id, userId = user.Id, email = user.Email, fullName = user.FullName, assignedRole, temporaryPassword = tempPassword });
            }
        }

        // Issue #29: a retried connection replays the whole transaction, reading everything again
        SharedUser? approved = null;
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync<IActionResult>(async () =>
        {
            approved = null;
            db.ChangeTracker.Clear();
            var accessRequest = await db.AccessRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
            if (accessRequest is null) return NotFound(new { error = "Access request not found." });
            if (!string.Equals(accessRequest.Status, "Pending", StringComparison.OrdinalIgnoreCase))
            {
                return Conflict(new { error = $"Access request has already been {accessRequest.Status.ToLowerInvariant()}." });
            }

            var finalRole = AdminPolicies.AllRoles.FirstOrDefault(r => string.Equals(r, request?.AssignedRole?.Trim(), StringComparison.OrdinalIgnoreCase))
                            ?? AdminPolicies.AllRoles.FirstOrDefault(r => string.Equals(r, accessRequest.RequestedRole, StringComparison.OrdinalIgnoreCase))
                            ?? "ReadOnly";

            // A new user row must be saved before its password row (see Create), so both go in one transaction
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            var existingUser = await db.Users.FirstOrDefaultAsync(u => u.Email == accessRequest.Email, ct);
            if (existingUser is null)
            {
                existingUser = new SharedUser
                {
                    Id = Guid.NewGuid(),
                    FullName = accessRequest.FullName,
                    Email = accessRequest.Email,
                    AppRole = finalRole,
                    TeamName = accessRequest.TeamName,
                    IsActive = true,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.Users.Add(existingUser);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                existingUser.SessionVersion++; // new role and password
                existingUser.FullName = accessRequest.FullName;
                existingUser.AppRole = finalRole;
                if (!string.IsNullOrWhiteSpace(accessRequest.TeamName))
                {
                    // A move with open work goes through the Users page, where it's handed over
                    if (TeamWork.Key(existingUser.TeamName) != TeamWork.Key(accessRequest.TeamName)
                        && (await WorkHandover.OpenWorkAsync(db, existingUser.Id, ct)).Any(i => !TeamWork.Allows(accessRequest.TeamName, i.Kind)))
                        return Conflict(new { error = "This person has open work their new team can't hold. Change their team on the Users page first, then approve." });
                    if (ResolveSubRole(accessRequest.TeamName, existingUser.SubRole).Error is not null) existingUser.SubRole = null; // the old team's sub-role
                    existingUser.TeamName = accessRequest.TeamName;
                }
                existingUser.IsActive = true;
                existingUser.ArchivedAt = null;
                existingUser.UpdatedAt = now;
            }

            var passwordHash = PasswordHashing.HashPassword(tempPassword);
            var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == existingUser.Id, ct);
            if (cred is null)
            {
                db.LocalCredentials.Add(new SharedLocalCredential
                {
                    UserId = existingUser.Id,
                    PasswordHash = passwordHash,
                    MustChangePassword = true,
                    FailedAttempts = 0,
                    PasswordUpdatedAt = now,
                    UpdatedAt = now,
                });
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

            var actorId = CurrentAdminId();
            accessRequest.Status = "Approved";
            accessRequest.ReviewedByUserId = actorId;
            accessRequest.ReviewedAt = now;
            accessRequest.ReviewNote = NullIfBlank(request?.ReviewNote);
            accessRequest.UpdatedAt = now;

            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = actorId,
                SourceApp = "admin",
                Action = "AccessRequestApproved",
                EntitySchema = "shared",
                EntityTable = "access_requests",
                EntityId = accessRequest.Id,
                DiffJson = JsonSerializer.Serialize(new { email = existingUser.Email, assignedRole = finalRole, userId = existingUser.Id }, JsonOptions),
                OccurredAt = now,
            });

            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);
            approved = existingUser;

            return Ok(new
            {
                requestId = accessRequest.Id,
                userId = existingUser.Id,
                email = existingUser.Email,
                fullName = existingUser.FullName,
                assignedRole = finalRole,
                temporaryPassword = tempPassword,
            });
        });
        if (approved is null) return outcome;

        // Issue #148: after the commit, so a slow email server never holds the transaction open
        var invite = await AccountLinks.SendLinkAsync(services, db, approved, AccountLinks.Invite, CurrentAdminId(), "admin", ct);
        return Ok(new
        {
            requestId = id,
            userId = approved.Id,
            email = approved.Email,
            fullName = approved.FullName,
            assignedRole = approved.AppRole,
            temporaryPassword = tempPassword,
            invite,
        });
    }

    [HttpPost("access-requests/{id:guid}/decline")]
    public async Task<IActionResult> DeclineAccessRequest(Guid id, [FromBody] DeclineAccessPayload? request, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var req = store.AccessRequests.FirstOrDefault(r => r.Id == id);
                if (req is null) return NotFound(new { error = "Access request not found." });
                if (!string.Equals(req.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                    return Conflict(new { error = $"Access request already {req.Status.ToLowerInvariant()}." });

                req.Status = "Declined";
                req.ReviewedAt = now;
                req.ReviewNote = NullIfBlank(request?.ReviewNote);
                req.UpdatedAt = now;
                return Ok(new { requestId = req.Id, status = req.Status });
            }
        }

        var accessRequest = await db.AccessRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (accessRequest is null) return NotFound(new { error = "Access request not found." });
        if (!string.Equals(accessRequest.Status, "Pending", StringComparison.OrdinalIgnoreCase))
        {
            return Conflict(new { error = $"Access request has already been {accessRequest.Status.ToLowerInvariant()}." });
        }

        var actorId = CurrentAdminId();
        accessRequest.Status = "Declined";
        accessRequest.ReviewedByUserId = actorId;
        accessRequest.ReviewedAt = now;
        accessRequest.ReviewNote = NullIfBlank(request?.ReviewNote);
        accessRequest.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "admin",
            Action = "AccessRequestDeclined",
            EntitySchema = "shared",
            EntityTable = "access_requests",
            EntityId = accessRequest.Id,
            DiffJson = JsonSerializer.Serialize(new { email = accessRequest.Email }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        // Issue #148: tell the person. The Admin's note stays inside Sync
        var (subject, text) = AccountLinks.DeclinedEmail(accessRequest.FullName);
        var email = await AccountLinks.SendEmailAsync(services, accessRequest.Email, subject, text, ct);
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorId,
            SourceApp = "admin",
            Action = email.Sent ? "AccessDeclinedEmailed" : "AccessDeclinedEmailFailed",
            EntitySchema = "shared",
            EntityTable = "access_requests",
            EntityId = accessRequest.Id,
            DiffJson = JsonSerializer.Serialize(new { detail = email.Detail }, JsonOptions),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return Ok(new { requestId = accessRequest.Id, status = accessRequest.Status, email = new { email.Sent, email.EmailConnected, email.Detail } });
    }

    [HttpPost("impersonate/handoff")]
    public async Task<IActionResult> IssueImpersonationHandoff([FromBody] ImpersonateHandoffPayload request, CancellationToken ct)
    {
        var targetApp = request.TargetApp?.Trim().ToLowerInvariant();
        if (targetApp is not ("samsync" or "orbit"))
        {
            return BadRequest(new { error = "targetApp must be 'samsync' or 'orbit'." });
        }

        if (!Guid.TryParse(request.TargetUserId?.Trim(), out var targetGuid))
        {
            return BadRequest(new { error = "Valid targetUserId GUID is required." });
        }

        var adminGuid = CurrentAdminId();
        if (!adminGuid.HasValue) return Unauthorized();
        if (targetGuid == adminGuid.Value)
        {
            return BadRequest(new { error = "Cannot impersonate your own account." });
        }

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddSeconds(60);
        var sessionId = Guid.NewGuid();
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var reason = NullIfBlank(request.Reason);

        var signingKey = configuration["AUTH_SIGNING_KEY"];
        if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32)
        {
            if (services.GetService<SamSyncDbContext>() is not null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError,
                    new { error = "AUTH_SIGNING_KEY must be configured (>= 32 chars) to mint impersonation handoff tokens." });
            }
            signingKey = "local-demo-signing-key-not-for-prod-0123456789";
        }

        var baseUrl = targetApp == "samsync"
            ? (configuration["SAMSYNC_SITE_URL"]?.Trim().TrimEnd('/') ?? "http://localhost:5173")
            : (configuration["ORBIT_SITE_URL"]?.Trim().TrimEnd('/') ?? "http://localhost:5174");

        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            SharedUser? targetUser;
            lock (store.SyncRoot)
            {
                targetUser = store.Users.FirstOrDefault(u => u.Id == targetGuid && u.IsActive && u.ArchivedAt == null);
                if (targetUser is null) return NotFound(new { error = "Active target user not found." });
                if (string.Equals(targetUser.AppRole, "Admin", StringComparison.OrdinalIgnoreCase))
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { error = "Admins cannot impersonate other Admins." });
                }

                var handoffPayload = new ImpersonationHandoffPayload(
                    nonce,
                    adminGuid.Value,
                    targetUser.Id,
                    targetApp,
                    sessionId,
                    expiresAt.ToUnixTimeSeconds());
                var token = ImpersonationHandoffTokens.CreateToken(signingKey, handoffPayload);
                var launchUrl = $"{baseUrl}/impersonate#token={Uri.EscapeDataString(token)}";

                store.ImpersonationLogs.Insert(0, new DemoImpersonationLog(
                    Id: Guid.NewGuid().ToString(),
                    Action: "ImpersonationHandoffIssued",
                    ImpersonationSessionId: sessionId.ToString(),
                    AdminUserId: adminGuid.Value.ToString(),
                    AdminFullName: User.Identity?.Name ?? "Sam Taylor",
                    AdminEmail: User.FindFirstValue(ClaimTypes.Email) ?? "sam.taylor@example.com",
                    TargetUserId: targetUser.Id.ToString(),
                    TargetFullName: targetUser.FullName,
                    TargetEmail: targetUser.Email,
                    TargetRole: targetUser.AppRole,
                    Reason: reason,
                    StopReason: null,
                    OccurredAt: now.ToString("O")));

                return Ok(new
                {
                    launchUrl,
                    targetApp,
                    impersonationSessionId = sessionId,
                    expiresAt,
                    targetUser = new { id = targetUser.Id, fullName = targetUser.FullName, email = targetUser.Email, role = targetUser.AppRole },
                });
            }
        }

        var adminUser = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == adminGuid.Value && u.IsActive && u.ArchivedAt == null, ct);
        if (adminUser is null || !string.Equals(adminUser.AppRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            return Forbid();
        }

        var target = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == targetGuid && u.IsActive && u.ArchivedAt == null, ct);
        if (target is null)
        {
            return NotFound(new { error = "Active target user not found." });
        }
        if (string.Equals(target.AppRole, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Admins cannot impersonate other Admins." });
        }

        db.ImpersonationHandoffs.Add(new SharedImpersonationHandoff
        {
            Id = Guid.NewGuid(),
            Nonce = nonce,
            AdminUserId = adminUser.Id,
            TargetUserId = target.Id,
            TargetApp = targetApp,
            ImpersonationSessionId = sessionId,
            ExpiresAt = expiresAt,
            CreatedAt = now,
        });

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = adminUser.Id,
            SourceApp = "admin",
            Action = "ImpersonationHandoffIssued",
            EntitySchema = "shared",
            EntityTable = "impersonation_handoffs",
            EntityId = target.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                impersonationSessionId = sessionId.ToString(),
                targetApp,
                adminUserId = adminUser.Id.ToString(),
                adminEmail = adminUser.Email,
                adminFullName = adminUser.FullName,
                targetUserId = target.Id.ToString(),
                targetEmail = target.Email,
                targetFullName = target.FullName,
                targetRole = target.AppRole,
                reason,
                expiresAt,
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        var signedPayload = new ImpersonationHandoffPayload(
            nonce,
            adminUser.Id,
            target.Id,
            targetApp,
            sessionId,
            expiresAt.ToUnixTimeSeconds());
        var signedToken = ImpersonationHandoffTokens.CreateToken(signingKey, signedPayload);

        return Ok(new
        {
            launchUrl = $"{baseUrl}/impersonate#token={Uri.EscapeDataString(signedToken)}",
            targetApp,
            impersonationSessionId = sessionId,
            expiresAt,
            targetUser = new { id = target.Id, fullName = target.FullName, email = target.Email, role = target.AppRole },
        });
    }

    [HttpGet("impersonation-logs")]
    public async Task<IActionResult> ImpersonationLogs(CancellationToken ct)
    {
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                return Ok(store.ImpersonationLogs.OrderByDescending(l => l.OccurredAt).Take(100).ToList());
            }
        }

        string[] actions = ["ImpersonationHandoffIssued", "ImpersonationHandoffConsumed", "ImpersonationStarted", "ImpersonationStopped"];
        var logs = await db.AuditLogs.AsNoTracking()
            .Where(a => actions.Contains(a.Action))
            .OrderByDescending(a => a.OccurredAt)
            .Take(100)
            .ToListAsync(ct);

        return Ok(logs.Select(l =>
        {
            using var doc = ParseJsonSafe(l.DiffJson);
            var root = doc?.RootElement;
            return new DemoImpersonationLog(
                Id: l.Id.ToString(),
                Action: l.Action,
                ImpersonationSessionId: ReadJsonString(root, "impersonationSessionId"),
                AdminUserId: ReadJsonString(root, "adminUserId", l.ActorUserId?.ToString() ?? string.Empty),
                AdminFullName: ReadJsonString(root, "adminFullName"),
                AdminEmail: ReadJsonString(root, "adminEmail"),
                TargetUserId: ReadJsonString(root, "targetUserId", l.EntityId?.ToString() ?? string.Empty),
                TargetFullName: ReadJsonString(root, "targetFullName"),
                TargetEmail: ReadJsonString(root, "targetEmail"),
                TargetRole: ReadJsonString(root, "targetRole", "ReadOnly"),
                Reason: ReadNullableJsonString(root, "reason"),
                StopReason: ReadNullableJsonString(root, "stopReason"),
                OccurredAt: l.OccurredAt.ToString("O"));
        }).ToList());
    }

    private static object ToUserDto(SharedUser u, bool mustChangePassword, DateTimeOffset? lastLoginAt, DateTimeOffset? lockedUntil)
        => new
        {
            id = u.Id,
            fullName = u.FullName,
            email = u.Email,
            role = u.AppRole,
            teamName = u.TeamName ?? string.Empty,
            subRole = u.SubRole ?? string.Empty,
            specialties = u.Specialties ?? string.Empty,
            serviceNowId = u.ServicenowUserId ?? string.Empty,
            isActive = u.IsActive,
            canBeAssigned = u.CanBeAssigned,
            mustChangePassword,
            lastLoginAt,
            lockedUntil,
            createdAt = u.CreatedAt,
            updatedAt = u.UpdatedAt,
        };

    private static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static JsonDocument? ParseJsonSafe(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonDocument.Parse(json); } catch { return null; }
    }

    private static string ReadJsonString(JsonElement? root, string property, string fallback = "")
        => root.HasValue && root.Value.TryGetProperty(property, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString() ?? fallback
            : fallback;

    private static string? ReadNullableJsonString(JsonElement? root, string property)
        => root.HasValue && root.Value.TryGetProperty(property, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;
}
