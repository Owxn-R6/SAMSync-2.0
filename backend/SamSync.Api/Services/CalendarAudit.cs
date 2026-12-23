using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Services;

/// <summary>Actor lookup and audit rows shared by the Postgres calendar classes.</summary>
internal static class CalendarAudit
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Task<SharedUser?> FindActorAsync(PlatformDbContext db, string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return Task.FromResult<SharedUser?>(null);
        var norm = email.Trim().ToLowerInvariant();
        return db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == norm, ct);
    }

    public static void Add(
        PlatformDbContext db,
        SharedUser? actor,
        string action,
        string entityTable,
        Guid entityId,
        object diff,
        DateTimeOffset occurredAt) =>
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor?.Id,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = "samsync",
            EntityTable = entityTable,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(diff, JsonOptions),
            OccurredAt = occurredAt
        });
}
