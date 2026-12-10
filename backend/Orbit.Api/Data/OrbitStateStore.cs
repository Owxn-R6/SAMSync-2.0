using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Orbit.Api.Data;

/// <summary>Who made a change, for shared.audit_log.</summary>
public sealed record OrbitActor(Guid? UserId, string Name);

/// <summary>
/// ORBIT's own editable data: what config.json and engagement.json held in the PowerShell build
/// (customer notes, mutes, QBR dates, analysts, settings, engagement weights, plans, outcomes, suggestions).
/// Never holds a secret: connection credentials live in Key Vault, named by shared.platform_connections.key_vault_secret_ref.
/// </summary>
public interface IOrbitStateStore
{
    /// <summary>One named document, e.g. "muted" or "customerNotes". An empty object when nothing is saved yet.</summary>
    Task<JsonObject> GetDocAsync(string name, CancellationToken ct);

    Task SaveDocAsync(string name, JsonObject value, OrbitActor actor, string action, CancellationToken ct);

    /// <summary>An engagement plan and outcomes for one ORBIT customer key or engagement id.</summary>
    Task<(JsonArray Plan, JsonArray Outcomes)> GetPlanAsync(string id, CancellationToken ct);

    Task SavePlanAsync(string id, JsonArray plan, JsonArray outcomes, OrbitActor actor, string action, CancellationToken ct);

    /// <summary>Mirrors a mute or an archive onto orbit.account_settings when the customer is a known shared.accounts row.</summary>
    Task MirrorAccountSettingAsync(string orbitKey, DateTimeOffset? mutedUntil, string? muteReason, bool? lapsedArchived, OrbitActor actor, CancellationToken ct);

    string Mode { get; }
}

/// <summary>Local demo mode: kept in memory, gone on restart (like the PowerShell build's demo mode).</summary>
public sealed class InMemoryOrbitStateStore : IOrbitStateStore
{
    private readonly ConcurrentDictionary<string, string> _docs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Plan, string Outcomes)> _plans = new(StringComparer.OrdinalIgnoreCase);

    public string Mode => "memory";

    public Task<JsonObject> GetDocAsync(string name, CancellationToken ct) =>
        Task.FromResult(_docs.TryGetValue(name, out var raw) ? (JsonNode.Parse(raw) as JsonObject ?? new JsonObject()) : new JsonObject());

    public Task SaveDocAsync(string name, JsonObject value, OrbitActor actor, string action, CancellationToken ct)
    {
        _docs[name] = value.ToJsonString();
        return Task.CompletedTask;
    }

    public Task<(JsonArray Plan, JsonArray Outcomes)> GetPlanAsync(string id, CancellationToken ct) =>
        Task.FromResult(_plans.TryGetValue(id, out var p)
            ? ((JsonNode.Parse(p.Plan) as JsonArray) ?? new JsonArray(), (JsonNode.Parse(p.Outcomes) as JsonArray) ?? new JsonArray())
            : (new JsonArray(), new JsonArray()));

    public Task SavePlanAsync(string id, JsonArray plan, JsonArray outcomes, OrbitActor actor, string action, CancellationToken ct)
    {
        _plans[id] = (plan.ToJsonString(), outcomes.ToJsonString());
        return Task.CompletedTask;
    }

    public Task MirrorAccountSettingAsync(string orbitKey, DateTimeOffset? mutedUntil, string? muteReason, bool? lapsedArchived, OrbitActor actor, CancellationToken ct) =>
        Task.CompletedTask;
}

/// <summary>
/// Database mode: documents in orbit.configurations ("orbit.&lt;name&gt;"), plans in orbit.engagement_plans, mutes and archives
/// mirrored to orbit.account_settings, and one shared.audit_log row (source_app = 'orbit') for every change.
/// Customers are found through shared.account_identifiers (identifier_type 'orbit_legacy_key', e.g. "atlas:contoso-pharma").
/// </summary>
public sealed class PostgresOrbitStateStore(OrbitDbContext orbit, PlatformDbContext platform, IConfiguration config, IHostEnvironment env) : IOrbitStateStore
{
    public const string LegacyKeyType = "orbit_legacy_key";

    public string Mode => "postgres";

    private string Stage => config["ORBIT_CONFIG_STAGE"] is { Length: > 0 } s ? s : env.IsProduction() ? "Production" : "Staging";

    public async Task<JsonObject> GetDocAsync(string name, CancellationToken ct)
    {
        var row = await orbit.Configurations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.ConfigKey == "orbit." + name && c.EnvironmentStage == Stage && c.IsActive, ct);
        return row is null ? new JsonObject() : (JsonNode.Parse(row.ValueJson) as JsonObject ?? new JsonObject());
    }

    public async Task SaveDocAsync(string name, JsonObject value, OrbitActor actor, string action, CancellationToken ct)
    {
        var key = "orbit." + name;
        var row = await orbit.Configurations.FirstOrDefaultAsync(c => c.ConfigKey == key && c.EnvironmentStage == Stage, ct);
        var before = row?.ValueJson;
        if (row is null)
        {
            row = new OrbitConfiguration { Id = Guid.NewGuid(), ConfigKey = key, EnvironmentStage = Stage };
            orbit.Configurations.Add(row);
        }
        row.ValueJson = value.ToJsonString();
        row.IsActive = true;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedByUserId = await KnownUserAsync(actor, ct);
        await orbit.SaveChangesAsync(ct);
        await AuditAsync(actor, action, "configurations", row.Id, new { key, before = Parse(before), after = value }, ct);
    }

    public async Task<(JsonArray Plan, JsonArray Outcomes)> GetPlanAsync(string id, CancellationToken ct)
    {
        var accountId = await ResolveAccountAsync(id, ct);
        if (accountId is null)
        {
            var doc = await GetDocAsync("engagementPlans", ct);
            return (doc[id]?["plan"]?.DeepClone() as JsonArray ?? new JsonArray(), doc[id]?["outcomes"]?.DeepClone() as JsonArray ?? new JsonArray());
        }
        var row = await orbit.EngagementPlans.AsNoTracking()
            .Where(p => p.AccountId == accountId && p.ArchivedAt == null)
            .OrderByDescending(p => p.UpdatedAt)
            .FirstOrDefaultAsync(ct);
        return row is null
            ? (new JsonArray(), new JsonArray())
            : ((JsonNode.Parse(row.PlanItemsJson) as JsonArray) ?? new JsonArray(), (JsonNode.Parse(row.OutcomesJson) as JsonArray) ?? new JsonArray());
    }

    public async Task SavePlanAsync(string id, JsonArray plan, JsonArray outcomes, OrbitActor actor, string action, CancellationToken ct)
    {
        var accountId = await ResolveAccountAsync(id, ct);
        if (accountId is null)
        {
            // Not linked to a shared.accounts row yet: keep it with ORBIT's settings until it is mapped
            var doc = await GetDocAsync("engagementPlans", ct);
            doc[id] = new JsonObject { ["plan"] = plan.DeepClone(), ["outcomes"] = outcomes.DeepClone() };
            await SaveDocAsync("engagementPlans", doc, actor, action, ct);
            return;
        }

        var userId = await KnownUserAsync(actor, ct);
        var row = await orbit.EngagementPlans.Where(p => p.AccountId == accountId && p.ArchivedAt == null)
            .OrderByDescending(p => p.UpdatedAt).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new OrbitEngagementPlan { Id = Guid.NewGuid(), AccountId = accountId.Value, Title = "Engagement plan", CreatedByUserId = userId, OwnerUserId = userId };
            orbit.EngagementPlans.Add(row);
        }
        row.PlanItemsJson = plan.ToJsonString();
        row.OutcomesJson = outcomes.ToJsonString();
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedByUserId = userId;
        await orbit.SaveChangesAsync(ct);
        await AuditAsync(actor, action, "engagement_plans", row.Id, new { id, planItems = plan.Count, outcomes = outcomes.Count }, ct);
    }

    public async Task MirrorAccountSettingAsync(string orbitKey, DateTimeOffset? mutedUntil, string? muteReason, bool? lapsedArchived, OrbitActor actor, CancellationToken ct)
    {
        var accountId = await ResolveAccountAsync(orbitKey, ct);
        if (accountId is null) return;
        var row = await platform.OrbitAccountSettings.FirstOrDefaultAsync(s => s.AccountId == accountId, ct);
        if (row is null)
        {
            row = new OrbitAccountSetting { AccountId = accountId.Value };
            platform.OrbitAccountSettings.Add(row);
        }
        if (lapsedArchived is null) { row.MutedUntil = mutedUntil; row.MuteReason = muteReason; }
        else row.IsLapsedArchived = lapsedArchived.Value;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedByUserId = await KnownUserAsync(actor, ct);
        await platform.SaveChangesAsync(ct);
        await AuditAsync(actor, lapsedArchived is null ? "account.mute" : "account.lapsed", "account_settings", accountId,
            new { orbitKey, mutedUntil, muteReason, lapsedArchived }, ct);
    }

    /// <summary>"atlas:contoso-pharma", "spe:spe2:Contoso Retail" or a bare engagement id -> shared.accounts.id.</summary>
    private async Task<Guid?> ResolveAccountAsync(string key, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var candidates = key.Contains(':') ? new[] { key } : new[] { key, "atlas:" + key };
        return await platform.AccountIdentifiers.AsNoTracking()
            .Where(i => i.IdentifierType == LegacyKeyType && candidates.Contains(i.IdentifierValue) && i.AccountId != null)
            .Select(i => i.AccountId)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>The actor's shared.users id, only when it really exists (the FK columns need a real user).</summary>
    private async Task<Guid?> KnownUserAsync(OrbitActor actor, CancellationToken ct) =>
        actor.UserId is { } id && await platform.Users.AsNoTracking().AnyAsync(u => u.Id == id, ct) ? id : null;

    private async Task AuditAsync(OrbitActor actor, string action, string table, Guid? entityId, object diff, CancellationToken ct)
    {
        platform.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = await KnownUserAsync(actor, ct),
            SourceApp = "orbit",
            Action = action,
            EntitySchema = "orbit",
            EntityTable = table,
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(diff),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await platform.SaveChangesAsync(ct);
    }

    private static JsonNode? Parse(string? raw) => string.IsNullOrEmpty(raw) ? null : JsonNode.Parse(raw);
}
