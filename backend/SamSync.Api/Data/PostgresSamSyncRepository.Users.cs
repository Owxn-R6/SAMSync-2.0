using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// User administration: list, create (or restore), update and archive app users.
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

    public async Task<CreateUserResult> CreateUserAsync(
        CreateUserPayload payload,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(payload.FullName))
            throw new ArgumentException("Full name is required.");

        if (string.IsNullOrWhiteSpace(payload.Email) || !payload.Email.Contains('@'))
            throw new ArgumentException("A valid email address is required.");

        var normalizedRole = Roles.All.FirstOrDefault(
            r => string.Equals(r, payload.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalizedRole is null)
            throw new ArgumentException($"Invalid role '{payload.Role}'.");

        string temporaryPassword;
        if (string.IsNullOrWhiteSpace(payload.TemporaryPassword))
        {
            var bytes = RandomNumberGenerator.GetBytes(9);
            temporaryPassword = $"S@mSync-{Convert.ToHexString(bytes)[..12]}";
        }
        else
        {
            temporaryPassword = payload.TemporaryPassword.Trim();
            if (temporaryPassword.Length < 12)
                throw new ArgumentException("Temporary password must be at least 12 characters.");
        }

        var email = payload.Email.Trim();
        var fullName = payload.FullName.Trim();
        var teamName = string.IsNullOrWhiteSpace(payload.TeamName) ? null : payload.TeamName.Trim();
        var specialties = string.IsNullOrWhiteSpace(payload.Specialties) ? null : payload.Specialties.Trim();
        var serviceNowId = string.IsNullOrWhiteSpace(payload.ServiceNowId) ? null : payload.ServiceNowId.Trim();
        var now = DateTimeOffset.UtcNow;

        var existing = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        SharedUser user;
        if (existing is not null)
        {
            if (existing.ArchivedAt == null)
                throw new InvalidOperationException("A user with this email already exists.");

            existing.FullName = fullName;
            existing.Email = email;
            existing.SessionVersion++; // brought back with a new role: nothing from before counts
            existing.AppRole = normalizedRole;
            existing.TeamName = teamName;
            existing.Specialties = specialties;
            existing.ServicenowUserId = serviceNowId;
            existing.IsActive = payload.IsActive;
            existing.ArchivedAt = null;
            existing.UpdatedAt = now;
            user = existing;
        }
        else
        {
            user = new SharedUser
            {
                Id = Guid.NewGuid(),
                FullName = fullName,
                Email = email,
                AppRole = normalizedRole,
                TeamName = teamName,
                Specialties = specialties,
                ServicenowUserId = serviceNowId,
                IsActive = payload.IsActive,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Users.Add(user);
        }

        var passwordHash = PasswordHashing.HashPassword(temporaryPassword);
        var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == user.Id, ct);
        if (cred is null)
        {
            db.LocalCredentials.Add(new SharedLocalCredential
            {
                UserId = user.Id,
                PasswordHash = passwordHash,
                MustChangePassword = payload.MustChangePassword,
                FailedAttempts = 0,
                LockedUntil = null,
                PasswordUpdatedAt = now,
                UpdatedAt = now,
            });
        }
        else
        {
            cred.PasswordHash = passwordHash;
            cred.MustChangePassword = payload.MustChangePassword;
            cred.FailedAttempts = 0;
            cred.LockedUntil = null;
            cred.PasswordUpdatedAt = now;
            cred.UpdatedAt = now;
        }

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = "UserCreated",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = user.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                email = user.Email,
                fullName = user.FullName,
                role = user.AppRole,
                teamName = user.TeamName,
                isActive = user.IsActive,
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return new CreateUserResult(
            new AppUser
            {
                Id = user.Id.ToString(),
                FullName = user.FullName,
                Email = user.Email,
                Role = user.AppRole,
                TeamName = user.TeamName,
                Specialties = user.Specialties,
                ServiceNowId = user.ServicenowUserId,
                IsActive = user.IsActive,
            },
            temporaryPassword);
    }

    public async Task<AppUser?> UpdateUserAsync(
        string id,
        UpdateUserPayload payload,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var userId)) return null;

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.ArchivedAt == null, ct);
        if (user is null) return null;

        if (string.IsNullOrWhiteSpace(payload.FullName))
            throw new ArgumentException("Full name is required.");

        if (string.IsNullOrWhiteSpace(payload.Email) || !payload.Email.Contains('@'))
            throw new ArgumentException("A valid email address is required.");

        var normalizedRole = Roles.All.FirstOrDefault(
            r => string.Equals(r, payload.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalizedRole is null)
            throw new ArgumentException($"Invalid role '{payload.Role}'.");

        var email = payload.Email.Trim();
        var duplicateEmail = await db.Users.AsNoTracking()
            .AnyAsync(u => u.Id != user.Id && u.Email == email, ct);
        if (duplicateEmail)
            throw new InvalidOperationException("Another user already uses this email address.");

        if (actorUserId.HasValue && user.Id == actorUserId.Value && !payload.IsActive)
            throw new ArgumentException("You cannot deactivate your own account.");

        if (user.AppRole == Roles.Admin && user.IsActive &&
            (normalizedRole != Roles.Admin || !payload.IsActive))
        {
            var otherActiveAdmins = await db.Users.AsNoTracking()
                .AnyAsync(u => u.Id != user.Id && u.AppRole == Roles.Admin && u.IsActive && u.ArchivedAt == null, ct);
            if (!otherActiveAdmins)
                throw new ArgumentException("Cannot remove or deactivate the last active administrator.");
        }

        var previous = new
        {
            fullName = user.FullName,
            email = user.Email,
            role = user.AppRole,
            teamName = user.TeamName,
            specialties = user.Specialties,
            serviceNowId = user.ServicenowUserId,
            isActive = user.IsActive,
        };

        var now = DateTimeOffset.UtcNow;
        if (user.AppRole != normalizedRole || (user.IsActive && !payload.IsActive)) user.SessionVersion++;
        user.FullName = payload.FullName.Trim();
        user.Email = email;
        user.AppRole = normalizedRole;
        user.TeamName = string.IsNullOrWhiteSpace(payload.TeamName) ? null : payload.TeamName.Trim();
        user.Specialties = string.IsNullOrWhiteSpace(payload.Specialties) ? null : payload.Specialties.Trim();
        user.ServicenowUserId = string.IsNullOrWhiteSpace(payload.ServiceNowId) ? null : payload.ServiceNowId.Trim();
        user.IsActive = payload.IsActive;
        user.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = "UserUpdated",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = user.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                previous,
                updated = new
                {
                    fullName = user.FullName,
                    email = user.Email,
                    role = user.AppRole,
                    teamName = user.TeamName,
                    specialties = user.Specialties,
                    serviceNowId = user.ServicenowUserId,
                    isActive = user.IsActive,
                },
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);

        return new AppUser
        {
            Id = user.Id.ToString(),
            FullName = user.FullName,
            Email = user.Email,
            Role = user.AppRole,
            TeamName = user.TeamName,
            Specialties = user.Specialties,
            ServiceNowId = user.ServicenowUserId,
            IsActive = user.IsActive,
        };
    }

    public async Task<bool> DeleteUserAsync(string id, Guid? actorUserId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var userId)) return false;

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.ArchivedAt == null, ct);
        if (user is null) return false;

        if (actorUserId.HasValue && user.Id == actorUserId.Value)
            throw new ArgumentException("You cannot remove your own account.");

        if (user.AppRole == Roles.Admin && user.IsActive)
        {
            var otherActiveAdmins = await db.Users.AsNoTracking()
                .AnyAsync(u => u.Id != user.Id && u.AppRole == Roles.Admin && u.IsActive && u.ArchivedAt == null, ct);
            if (!otherActiveAdmins)
                throw new ArgumentException("Cannot remove the last active administrator.");
        }

        var now = DateTimeOffset.UtcNow;
        user.IsActive = false;
        user.SessionVersion++;
        user.ArchivedAt = now;
        user.UpdatedAt = now;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = "UserRemoved",
            EntitySchema = "shared",
            EntityTable = "users",
            EntityId = user.Id,
            DiffJson = JsonSerializer.Serialize(new
            {
                email = user.Email,
                fullName = user.FullName,
                role = user.AppRole,
            }, JsonOptions),
            OccurredAt = now,
        });

        await db.SaveChangesAsync(ct);
        return true;
    }
}
