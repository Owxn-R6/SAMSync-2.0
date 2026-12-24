using SamSyncOrbit.SharedData.Auth;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Api.Data;

public sealed partial class PostgresSamSyncRepository(
    PlatformDbContext db,
    IMessageBus bus,
    IOutboundSyncDispatcher? outboundDispatcher = null,
    [FromKeyedServices(DataModes.LiveDbKey)] PlatformDbContext? liveDb = null,
    ActiveDataMode? dataMode = null) : ISamSyncRepository
{
    // Issue #319: catalog, lookups, page overrides and ServiceNow codes; live even in demo mode.
    private PlatformDbContext refDb => db.ReferenceDb(liveDb, dataMode);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<(string DataMode, bool DbConnected)> GetHealthAsync(CancellationToken ct = default)
    {
        var connected = await db.Database.CanConnectAsync(ct);
        return ("PostgreSQL", connected);
    }

    public Task<bool> InTransactionAsync(Func<Task<bool>> work, CancellationToken ct = default)
        // A transaction of our own has to run inside the retrying execution strategy, or Npgsql refuses it.
        => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
            // Returning without a commit rolls the transaction back when it's disposed.
            if (!await work()) return false;
            if (tx is not null) await tx.CommitAsync(ct);
            return true;
        });

    private static readonly Dictionary<string, (string Schema, string Table)> BulkTables = new()
    {
        ["accounts"] = ("shared", "accounts"),
        ["contacts"] = ("shared", "contacts"),
        ["consultancy"] = ("samsync", "consultancy_projects"),
        ["cases"] = ("shared", "cases"),
    };

    public async Task AuditBulkUpdateAsync(string recordType, string id, object diff, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var (schema, table) = BulkTables[recordType];
        AddAuditLog(actor?.Id, actorEmail, "BulkUpdated", schema, table, Guid.TryParse(id, out var entityId) ? entityId : null, diff, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    private void AddAuditLog(
        Guid? actorUserId,
        string actorEmail,
        string action,
        string entitySchema,
        string entityTable,
        Guid? entityId,
        object diff,
        DateTimeOffset now,
        PlatformDbContext? to = null)
    {
        (to ?? db).AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            SourceApp = "samsync",
            Action = action,
            EntitySchema = entitySchema,
            EntityTable = entityTable,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail, data = diff }, JsonOptions),
            OccurredAt = now
        });
    }

    /// <summary>Issue #486: a person field the controller settled (Assignees.Resolve): null keeps <paramref name="current"/>, "" clears it.</summary>
    private static Guid? Assign(string? userId, Guid? current)
        => userId is null ? current : Guid.TryParse(userId, out var id) ? id : null;

    private async Task<SharedUser?> FindUserByEmailAsync(string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        return await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
    }

    private static List<T> DeserializeList<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? []; }
        catch { return []; }
    }

    private static T? DeserializeObject<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json, JsonOptions); }
        catch { return null; }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
