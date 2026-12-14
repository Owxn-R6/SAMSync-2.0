using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Api.Auth;
using Orbit.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace Orbit.Api.Controllers;

public interface IOrbitServiceNowGateway
{
    Task<Guid?> FindActiveConnectionIdAsync(Guid? accountId, CancellationToken ct = default);
    Task<Guid?> ResolveAccountIdAsync(string? key, string? name, CancellationToken ct = default);
    Task<(Guid JobId, Guid EntityId)?> FindExistingOutboundJobAsync(string idempotencyKey, CancellationToken ct = default)
        => Task.FromResult<(Guid JobId, Guid EntityId)?>(null);
    Task<Guid> CreateLocalCaseAsync(
        Guid? accountId,
        string shortDescription,
        string description,
        string priority,
        OrbitActor actor,
        CancellationToken ct = default);
}

public sealed class DemoOrbitServiceNowGateway : IOrbitServiceNowGateway
{
    public Task<Guid?> FindActiveConnectionIdAsync(Guid? accountId, CancellationToken ct = default)
        => Task.FromResult<Guid?>(null);

    public Task<Guid?> ResolveAccountIdAsync(string? key, string? name, CancellationToken ct = default)
        => Task.FromResult<Guid?>(null);

    public Task<Guid> CreateLocalCaseAsync(
        Guid? accountId,
        string shortDescription,
        string description,
        string priority,
        OrbitActor actor,
        CancellationToken ct = default)
        => Task.FromResult(Guid.NewGuid());
}

public sealed class PostgresOrbitServiceNowGateway(PlatformDbContext db) : IOrbitServiceNowGateway
{
    public async Task<Guid?> FindActiveConnectionIdAsync(Guid? accountId, CancellationToken ct = default)
    {
        return await db.PlatformConnections.AsNoTracking()
            .Where(c => c.ArchivedAt == null
                     && c.IsEnabled
                     && c.PlatformType == "ServiceNow"
                     && (c.AccountId == null || (accountId != null && c.AccountId == accountId)))
            .OrderByDescending(c => accountId != null && c.AccountId == accountId)
            .ThenBy(c => c.CreatedAt)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<Guid?> ResolveAccountIdAsync(string? key, string? name, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(key))
        {
            var trimmedKey = key.Trim();
            var byLegacy = await db.AccountIdentifiers.AsNoTracking()
                .Where(i => i.ArchivedAt == null && i.AccountId != null && i.IdentifierValue == trimmedKey)
                .Select(i => i.AccountId)
                .FirstOrDefaultAsync(ct);
            if (byLegacy.HasValue) return byLegacy;

            var slug = trimmedKey.StartsWith("atlas:", StringComparison.OrdinalIgnoreCase)
                ? trimmedKey["atlas:".Length..]
                : trimmedKey;
            var bySlug = await db.AccountIdentifiers.AsNoTracking()
                .Where(i => i.ArchivedAt == null && i.AccountId != null && i.IdentifierType == "snow_atlas_slug" && i.IdentifierValue == slug)
                .Select(i => i.AccountId)
                .FirstOrDefaultAsync(ct);
            if (bySlug.HasValue) return bySlug;
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            var trimmedName = name.Trim().ToLowerInvariant();
            var byName = await db.Accounts.AsNoTracking()
                .Where(a => a.ArchivedAt == null && a.Name.ToLower() == trimmedName)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);
            if (byName.HasValue) return byName;
        }

        return null;
    }

    public async Task<(Guid JobId, Guid EntityId)?> FindExistingOutboundJobAsync(string idempotencyKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey)) return null;
        var trimmed = idempotencyKey.Trim();
        var existing = await db.OutboundSyncJobs.AsNoTracking()
            .Where(j => j.IdempotencyKey == trimmed)
            .Select(j => new { j.Id, j.EntityId })
            .FirstOrDefaultAsync(ct);
        return existing is null ? null : (existing.Id, existing.EntityId);
    }

    public async Task<Guid> CreateLocalCaseAsync(
        Guid? accountId,
        string shortDescription,
        string description,
        string priority,
        OrbitActor actor,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var caseId = Guid.NewGuid();
        var caseNumber = $"CS-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";

        db.Cases.Add(new SharedCase
        {
            Id = caseId,
            AccountId = accountId,
            CaseSource = "Internal",
            CaseNumber = caseNumber,
            IsActive = true,
            Priority = string.IsNullOrWhiteSpace(priority) ? "P3" : priority.Trim(),
            State = "Open",
            ShortDescription = shortDescription,
            Description = description,
            OpenedAt = now,
            CreatedAt = now,
            CreatedByUserId = actor.UserId,
            UpdatedAt = now,
            UpdatedByUserId = actor.UserId
        });

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = actor.UserId,
            SourceApp = "orbit",
            Action = "CaseCreated",
            EntitySchema = "shared",
            EntityTable = "cases",
            EntityId = caseId,
            DiffJson = System.Text.Json.JsonSerializer.Serialize(new { caseNumber, shortDescription, actor = actor.Name }),
            OccurredAt = now
        });

        await db.SaveChangesAsync(ct);
        return caseId;
    }
}

/// <summary>
/// The same /api/* routes the ORBIT web UI calls in the PowerShell build (Dashboard.ps1 Invoke-Request), so the screens are
/// ported as they are. Reads come from <see cref="IOrbitReadModel"/> (sample data until the connectors are ported);
/// edits go to <see cref="IOrbitStateStore"/> (orbit.* / shared.* with an audit row, or memory in local demo mode).
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Policy = OrbitPolicies.AnyAuthenticated)]
public sealed class OrbitController(
    IOrbitReadModel read,
    IOrbitStateStore store,
    ILogger<OrbitController> log,
    IOutboundSyncDispatcher? outboundDispatcher = null,
    IOrbitServiceNowGateway? serviceNowGateway = null) : ControllerBase
{
    internal const string NotConnected = "Not connected yet in the SAMSync build of ORBIT: the live connectors (Snow Atlas, Snow License Manager, Aternity, ServiceNow, Microsoft 365) are still being ported. You're seeing ORBIT's sample data.";
    internal const string ServiceNowNotConnected = "ServiceNow isn't connected in the SAMSync build of ORBIT yet.";

    /// <summary>GET routes answered straight from the read model.</summary>
    private static readonly HashSet<string> ReadRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "trends", "engagement", "commercial", "tech", "tech/detail", "diagnostics", "devices", "agents", "report",
        "case-stats", "queue-stats", "changes", "elp", "elp/book", "engagement/setup", "export/atlas-users",
        "atlas-case", "snow-case", "tech-case",
    };

    /// <summary>Settings a person may change from the screen. Connections (and anything secret) are not on this list.</summary>
    private static readonly HashSet<string> EditableSettings = new(StringComparer.Ordinal)
    {
        "morningSummary", "flexera", "qbrEmailTo", "fullscreen", "alerts", "localNotifications", "setupComplete", "pollSeconds",
        "caseDefaults", "caseTemplates", "elpSweep",
    };

    private OrbitActor Actor => new(
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null,
        User.Identity?.Name ?? "unknown");

    // ------------------------------------------------------------------ state, settings

    [HttpGet("state")]
    public async Task<IActionResult> State([FromQuery] int since, [FromQuery] string? have, CancellationToken ct)
    {
        if (await read.GetAsync("state", Request.Query, ct) is not JsonObject s) return NotFound(new { error = "Not found" });

        s["displayName"] = Actor.Name;
        if (s["ms"] is JsonObject ms) ms["user"] = Actor.Name;
        s["muted"] = ActiveMutes(await store.GetDocAsync("muted", ct));
        s["customerNotes"] = await store.GetDocAsync("customerNotes", ct);
        s["qbr"] = await store.GetDocAsync("qbr", ct);

        var events = s["events"] as JsonArray ?? new JsonArray();
        var seq = s["seq"]?.DeepClone();
        var lastPoll = s["lastPoll"]?.DeepClone();
        s.Remove("events"); s.Remove("seq"); s.Remove("lastPoll"); s.Remove("hash");

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.ToJsonString())))[..24];
        var newEvents = new JsonArray(events.Where(e => (e?["id"]?.GetValue<int>() ?? 0) > since).Select(e => e!.DeepClone()).ToArray());
        if (!string.IsNullOrEmpty(have) && have == hash)
            return Ok(new JsonObject { ["unchanged"] = true, ["hash"] = hash, ["seq"] = seq, ["lastPoll"] = lastPoll, ["events"] = newEvents });

        s["hash"] = hash; s["seq"] = seq; s["lastPoll"] = lastPoll; s["events"] = newEvents;
        return Ok(s);
    }

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken ct) => Ok(await SettingsAsync(ct));

    [HttpPost("settings")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> SaveSettings([FromBody] JsonObject body, CancellationToken ct)
    {
        var prefs = await store.GetDocAsync("settings", ct);
        var changed = false;
        foreach (var (key, value) in body)
        {
            // Connections, sign-ins and secrets are never saved from here: they move to shared.platform_connections + Key Vault
            if (!EditableSettings.Contains(key)) continue;
            if ((prefs[key]?.ToJsonString() ?? "null") == (value?.ToJsonString() ?? "null")) continue;
            prefs[key] = value?.DeepClone();
            changed = true;
        }
        if (changed) await store.SaveDocAsync("settings", prefs, Actor, "settings.update", ct);

        var state = await read.GetAsync("state", Request.Query, ct) as JsonObject;
        return Ok(new JsonObject
        {
            ["ok"] = true,
            ["settings"] = await SettingsAsync(ct),
            ["sn"] = state?["sn"]?.DeepClone(),
            ["ms"] = state?["ms"]?.DeepClone(),
        });
    }

    private async Task<JsonObject> SettingsAsync(CancellationToken ct)
    {
        var s = await read.GetAsync("settings", Request.Query, ct) as JsonObject ?? new JsonObject();
        foreach (var (key, value) in await store.GetDocAsync("settings", ct)) s[key] = value?.DeepClone();
        s["displayName"] = Actor.Name;
        if (s["serviceNow"] is JsonObject sn) sn["redirectUri"] = string.Empty;
        return s;
    }

    // ------------------------------------------------------------------ reads from the read model

    [HttpGet("{*route}")]
    public async Task<IActionResult> Read(string route, CancellationToken ct)
    {
        if (!ReadRoutes.Contains(route)) return NotFound(new { error = "Not found" });
        var node = await read.GetAsync(route, Request.Query, ct);
        return node is null ? Ok(new { error = NotConnected }) : Ok(node);
    }

    [HttpGet("customer-cases")]
    [HttpGet("customer-cases/months")]
    [HttpGet("raise-case")]
    [HttpGet("engagement/plan-case")]
    public IActionResult ServiceNowReads() => Ok(new { error = ServiceNowNotConnected });

    [HttpPost("raise-case")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> RaiseCase([FromBody] JsonObject? body, CancellationToken ct)
    {
        if (serviceNowGateway is null || outboundDispatcher is null)
        {
            return Ok(new { ok = false, error = ServiceNowNotConnected });
        }

        var key = Line(body?["key"], 200);
        if (key.Length == 0) key = Request.Query["key"].FirstOrDefault()?.Trim() ?? string.Empty;
        var kind = Line(body?["kind"], 60);
        if (kind.Length == 0) kind = Request.Query["kind"].FirstOrDefault()?.Trim() ?? "tech";
        var name = Line(body?["name"] ?? body?["customer"], 120);
        var title = Line(body?["title"] ?? body?["shortDescription"], 200);
        var description = ((string?)body?["description"] ?? string.Empty).Trim();
        if (description.Length > 4000) description = description[..4000];
        var priority = Line(body?["priority"], 20);
        if (priority.Length == 0) priority = "P3";

        Guid? accountId = Guid.TryParse((string?)body?["accountId"], out var aid) ? aid : null;
        if (!accountId.HasValue)
        {
            accountId = await serviceNowGateway.ResolveAccountIdAsync(key, name, ct);
        }

        var connectionId = await serviceNowGateway.FindActiveConnectionIdAsync(accountId, ct);
        if (!connectionId.HasValue)
        {
            return Ok(new { ok = false, error = ServiceNowNotConnected });
        }

        if (key.Length == 0 && title.Length == 0 && name.Length == 0)
        {
            return Ok(new { ok = false, error = "Which customer or issue?" });
        }

        var shortDescription = title.Length > 0
            ? title
            : (name.Length > 0 ? $"{name} - {kind}" : $"{key} - {kind}");

        var idempotencyKey = Line(body?["idempotencyKey"], 120);
        if (idempotencyKey.Length > 0)
        {
            var existing = await serviceNowGateway.FindExistingOutboundJobAsync(idempotencyKey, ct);
            if (existing.HasValue)
            {
                return Ok(new
                {
                    ok = true,
                    queued = true,
                    deduplicated = true,
                    jobId = existing.Value.JobId,
                    caseId = existing.Value.EntityId,
                    connectionId = connectionId.Value,
                    status = "Pending"
                });
            }
        }

        var caseId = await serviceNowGateway.CreateLocalCaseAsync(
            accountId,
            shortDescription,
            description.Length > 0 ? description : shortDescription,
            priority,
            Actor,
            ct);

        if (idempotencyKey.Length == 0)
        {
            idempotencyKey = $"orbit:raise-case:{caseId:N}";
        }

        var jobId = await outboundDispatcher.EnqueueAsync(new OutboundSyncJobRequest(
            ConnectionId: connectionId.Value,
            SourceApp: "orbit",
            EntityTable: "shared.cases",
            EntityId: caseId,
            Operation: "Create",
            ExternalId: null,
            IdempotencyKey: idempotencyKey,
            Payload: new
            {
                caseId,
                accountId,
                key,
                kind,
                customerName = name,
                short_description = shortDescription,
                description = description.Length > 0 ? description : shortDescription,
                priority,
                raisedBy = Actor.Name
            }), ct);

        return Ok(new
        {
            ok = true,
            queued = true,
            jobId,
            caseId,
            connectionId = connectionId.Value,
            status = "Pending"
        });
    }

    [HttpPost("engagement/plan-case")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> RaiseEngagementPlanCase([FromBody] JsonObject? body, CancellationToken ct)
    {
        if (serviceNowGateway is null || outboundDispatcher is null)
        {
            return Ok(new { ok = false, error = ServiceNowNotConnected });
        }

        var customerId = Line(body?["id"] ?? body?["customerId"], 200);
        if (customerId.Length == 0) customerId = Request.Query["id"].FirstOrDefault()?.Trim() ?? string.Empty;
        var entryId = Line(body?["entryId"] ?? body?["planId"], 120);
        if (entryId.Length == 0) entryId = Request.Query["entryId"].FirstOrDefault()?.Trim() ?? string.Empty;
        var name = Line(body?["name"] ?? body?["customer"], 120);
        var title = Line(body?["title"] ?? body?["shortDescription"] ?? body?["text"], 200);
        var description = ((string?)body?["description"] ?? (string?)body?["text"] ?? string.Empty).Trim();
        if (description.Length > 4000) description = description[..4000];
        var priority = Line(body?["priority"], 20);
        if (priority.Length == 0) priority = "P3";

        Guid? accountId = Guid.TryParse((string?)body?["accountId"], out var aid) ? aid : null;
        if (!accountId.HasValue)
        {
            accountId = await serviceNowGateway.ResolveAccountIdAsync(customerId, name, ct);
        }

        var connectionId = await serviceNowGateway.FindActiveConnectionIdAsync(accountId, ct);
        if (!connectionId.HasValue)
        {
            return Ok(new { ok = false, error = ServiceNowNotConnected });
        }

        if (entryId.Length == 0 && customerId.Length == 0 && title.Length == 0)
        {
            return Ok(new { ok = false, error = "Which engagement plan item?" });
        }

        var shortDescription = title.Length > 0
            ? title
            : $"Engagement plan action {(entryId.Length > 0 ? entryId : customerId)}";

        var idempotencyKey = Line(body?["idempotencyKey"], 120);
        if (idempotencyKey.Length == 0 && entryId.Length > 0)
        {
            idempotencyKey = $"orbit:plan-case:{(customerId.Length > 0 ? customerId : "cust")}:{entryId}";
        }

        if (idempotencyKey.Length > 0)
        {
            var existing = await serviceNowGateway.FindExistingOutboundJobAsync(idempotencyKey, ct);
            if (existing.HasValue)
            {
                return Ok(new
                {
                    ok = true,
                    queued = true,
                    deduplicated = true,
                    jobId = existing.Value.JobId,
                    caseId = existing.Value.EntityId,
                    connectionId = connectionId.Value,
                    status = "Pending"
                });
            }
        }

        var caseId = await serviceNowGateway.CreateLocalCaseAsync(
            accountId,
            shortDescription,
            description.Length > 0 ? description : shortDescription,
            priority,
            Actor,
            ct);

        if (idempotencyKey.Length == 0)
        {
            idempotencyKey = $"orbit:plan-case:{caseId:N}";
        }

        var jobId = await outboundDispatcher.EnqueueAsync(new OutboundSyncJobRequest(
            ConnectionId: connectionId.Value,
            SourceApp: "orbit",
            EntityTable: "shared.cases",
            EntityId: caseId,
            Operation: "Create",
            ExternalId: null,
            IdempotencyKey: idempotencyKey,
            Payload: new
            {
                caseId,
                accountId,
                customerId,
                entryId,
                customerName = name,
                short_description = shortDescription,
                description = description.Length > 0 ? description : shortDescription,
                priority,
                raisedBy = Actor.Name
            }), ct);

        return Ok(new
        {
            ok = true,
            queued = true,
            jobId,
            caseId,
            connectionId = connectionId.Value,
            status = "Pending"
        });
    }

    [HttpGet("engagement/customer")]
    public async Task<IActionResult> EngagementCustomer([FromQuery] string id, CancellationToken ct)
    {
        if (await read.GetAsync("engagement/customer", Request.Query, ct) is not JsonObject d) return Ok(new { error = "Unknown customer." });
        var (plan, outcomes) = await store.GetPlanAsync(id, ct);
        if (plan.Count > 0) d["plan"] = plan;
        if (outcomes.Count > 0) d["outcomes"] = outcomes;
        return Ok(d);
    }

    [HttpGet("engagement/config")]
    public async Task<IActionResult> EngagementConfig(CancellationToken ct)
    {
        var saved = await store.GetDocAsync("engagementConfig", ct);
        if (saved.Count > 0) return Ok(new JsonObject { ["config"] = saved });
        return Ok(await read.GetAsync("engagement/config", Request.Query, ct) ?? new JsonObject { ["config"] = new JsonObject() });
    }

    [HttpPost("engagement/config")]
    [Authorize(Policy = OrbitPolicies.OrbitAdmin)]
    public async Task<IActionResult> SaveEngagementConfig([FromBody] JsonObject body, CancellationToken ct)
    {
        if ((string?)body["op"] == "reset")
        {
            await store.SaveDocAsync("engagementConfig", new JsonObject(), Actor, "engagement.config.reset", ct);
            return Ok(new JsonObject { ["error"] = null, ["config"] = (await read.GetAsync("engagement/config", Request.Query, ct))?["config"]?.DeepClone() });
        }

        var current = (await EngagementConfigNode(ct)).DeepClone().AsObject();
        if (body["weights"] is JsonObject w && current["weights"] is JsonObject cw)
        {
            foreach (var (k, v) in w)
                if (cw.ContainsKey(k) && TryNumber(v, out var n) && n is >= 0 and <= 100) cw[k] = n;
        }
        foreach (var k in new[] { "amber", "green", "redHoldPct" })
            if (TryNumber(body[k], out var n) && n is >= 0 and <= 100) current[k] = n;
        if (TryNumber(current["amber"], out var amber) && TryNumber(current["green"], out var green) && amber >= green)
            return Ok(new { error = "Amber has to be below green." });
        current["standard"] = false;

        await store.SaveDocAsync("engagementConfig", current, Actor, "engagement.config.update", ct);
        return Ok(new JsonObject { ["error"] = null, ["config"] = current.DeepClone() });
    }

    private async Task<JsonObject> EngagementConfigNode(CancellationToken ct)
    {
        var saved = await store.GetDocAsync("engagementConfig", ct);
        return saved.Count > 0 ? saved : ((await read.GetAsync("engagement/config", Request.Query, ct))?["config"] as JsonObject ?? new JsonObject());
    }

    // ------------------------------------------------------------------ customer notes, mutes, QBRs, analysts, archive

    [HttpPost("customer-notes")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> SaveCustomerNotes([FromBody] JsonObject body, CancellationToken ct)
    {
        var name = Line(body["name"], 120);
        var key = NameKey(name);
        if (key.Length == 0) return Ok(new { error = "Which customer?" });

        var all = await store.GetDocAsync("customerNotes", ct);
        var old = all[key] as JsonObject;
        JsonNode? Keep(string f) => body.ContainsKey(f) ? body[f]?.DeepClone() : old?[f]?.DeepClone();

        var qty = int.TryParse(Keep("licensedQty")?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) && q is > 0 and < 10_000_000 ? q : (int?)null;
        var done = new JsonArray((Keep("done") as JsonArray ?? new JsonArray())
            .OfType<JsonObject>().Where(d => !string.IsNullOrEmpty((string?)d["k"])).Take(40)
            .Select(d => (JsonNode)new JsonObject { ["k"] = Line(d["k"], 160), ["d"] = Date(d["d"]) }).ToArray());
        var notes = ((string?)body["notes"] ?? string.Empty).Trim();
        if (notes.Length > 2000) notes = notes[..2000];

        var rec = new JsonObject
        {
            ["name"] = name,
            ["contact"] = Line(body["contact"], 200),
            ["accountManager"] = Line(body["accountManager"], 120),
            ["renewalOwner"] = Line(body["renewalOwner"], 120),
            ["softcatRenewal"] = Date(body["softcatRenewal"]),
            ["notes"] = notes,
            ["snAccount"] = Line(Keep("snAccount"), 100).Replace('^', ' '),
            ["snowRenewal"] = Date(Keep("snowRenewal")),
            ["licensedQty"] = qty,
            ["archived"] = Date(Keep("archived")),
            ["done"] = done,
            ["updated"] = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
        var hasAny = rec.Where(p => p.Key is not ("name" or "updated" or "done")).Any(p => p.Value is not null && p.Value.ToString().Length > 0) || done.Count > 0;
        if (hasAny) all[key] = rec; else all.Remove(key);

        await store.SaveDocAsync("customerNotes", all, Actor, "customer_notes.update", ct);
        return Ok(new JsonObject { ["error"] = null, ["customerNotes"] = all.DeepClone() });
    }

    [HttpPost("mute")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> Mute([FromBody] JsonObject body, CancellationToken ct)
    {
        var name = Line(body["name"], 120);
        var key = NameKey(name);
        if (key.Length == 0) return Ok(new { error = "Which customer?" });

        var days = TryNumber(body["days"], out var d) ? (int)Math.Clamp(d, 0, 90) : 0;
        var contacted = (string?)body["reason"] == "contacted";
        if (contacted) days = 90;

        var all = ActiveMutes(await store.GetDocAsync("muted", ct));
        DateTimeOffset? until = days > 0 ? DateTimeOffset.UtcNow.AddDays(days) : null;
        if (until is not null && contacted)
        {
            var on = Date(body["contactedOn"]);
            if (on.Length == 0 || DateOnly.Parse(on, CultureInfo.InvariantCulture) > DateOnly.FromDateTime(DateTime.UtcNow))
                on = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var caseNo = new string(((string?)body["caseNumber"] ?? string.Empty).Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').Take(40).ToArray());
            var note = Line(body["note"], 300);
            all[key] = new JsonObject
            {
                ["name"] = name, ["until"] = until.Value.ToString("o"), ["reason"] = "contacted", ["contactedOn"] = on,
                ["caseNumber"] = caseNo.Length > 0 ? caseNo : null, ["note"] = note.Length > 0 ? note : null,
                ["by"] = Actor.Name, ["clearOnRecover"] = true,
            };
        }
        else if (until is not null) all[key] = new JsonObject { ["name"] = name, ["until"] = until.Value.ToString("o") };
        else all.Remove(key);

        await store.SaveDocAsync("muted", all, Actor, until is null ? "customer.unmute" : "customer.mute", ct);
        var orbitKey = (string?)body["key"];
        if (!string.IsNullOrEmpty(orbitKey))
            await store.MirrorAccountSettingAsync(orbitKey, until, contacted ? "contacted" : until is null ? null : "muted", null, Actor, ct);
        return Ok(new JsonObject { ["error"] = null, ["muted"] = all.DeepClone() });
    }

    [HttpPost("qbr")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> Qbr([FromBody] JsonObject body, CancellationToken ct)
    {
        var key = (string?)body["key"] ?? string.Empty;
        if (!IsCustomerKey(key)) return Ok(new { error = "Unknown customer." });

        var all = await store.GetDocAsync("qbr", ct);
        var cur = all[key] as JsonObject;
        var date = body.ContainsKey("date") ? ((string?)body["date"] ?? string.Empty).Trim() : (string?)cur?["date"] ?? string.Empty;
        if (date.Length > 0 && !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return Ok(new { error = "Use a date like 2026-12-15." });
        var actions = body.ContainsKey("actions") ? ((string?)body["actions"] ?? string.Empty).Trim() : (string?)cur?["actions"] ?? string.Empty;
        if (actions.Length > 2000) actions = actions[..2000];
        var name = Line(body["name"], 120);
        if (name.Length == 0) name = (string?)cur?["name"] ?? string.Empty;

        if (date.Length > 0 || actions.Length > 0)
        {
            var sameDate = (string?)cur?["date"] == date;
            all[key] = new JsonObject
            {
                ["date"] = date.Length > 0 ? date : null, ["name"] = name,
                ["warned"] = sameDate ? cur?["warned"]?.DeepClone() : null,
                ["actions"] = actions.Length > 0 ? actions : null,
                ["emailedTwoWeeks"] = sameDate ? cur?["emailedTwoWeeks"]?.DeepClone() : null,
            };
        }
        else all.Remove(key);

        await store.SaveDocAsync("qbr", all, Actor, "qbr.update", ct);
        return Ok(new JsonObject { ["error"] = null, ["qbr"] = all.DeepClone() });
    }

    [HttpGet("analysts")]
    public async Task<IActionResult> Analysts(CancellationToken ct) =>
        Ok(new JsonObject { ["ok"] = true, ["map"] = await store.GetDocAsync("analysts", ct) });

    [HttpPost("analysts")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> SetAnalyst([FromBody] JsonObject body, CancellationToken ct)
    {
        var key = (string?)body["key"] ?? string.Empty;
        var name = ((string?)body["name"] ?? string.Empty).Trim();
        if (!IsCustomerKey(key)) return Ok(new { ok = false, error = "Unknown customer." });
        if (name.Length > 60 || name.IndexOfAny(new[] { '<', '>', '"' }) >= 0) return Ok(new { ok = false, error = "Use a plain name, up to 60 characters." });

        var map = await store.GetDocAsync("analysts", ct);
        if (name.Length > 0) map[key] = name; else map.Remove(key);
        await store.SaveDocAsync("analysts", map, Actor, "analyst.update", ct);
        return Ok(new JsonObject { ["ok"] = true, ["map"] = map.DeepClone() });
    }

    [HttpPost("atlas/lapsed")]
    [Authorize(Policy = OrbitPolicies.OrbitAdmin)]
    public async Task<IActionResult> AtlasLapsed([FromBody] JsonObject body, CancellationToken ct)
    {
        var id = (string?)body["id"] ?? string.Empty;
        var action = (string?)body["action"];
        if (action is not ("archive" or "restore" or "keep")) return Ok(new { error = "Archive, keep or restore?" });
        if (id.Length is 0 or > 30 || !id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')) return Ok(new { error = "Unknown customer." });

        var all = await store.GetDocAsync("lapsed", ct);
        all[id] = new JsonObject { ["action"] = action, ["at"] = DateTimeOffset.UtcNow.ToString("o"), ["by"] = Actor.Name };
        await store.SaveDocAsync("lapsed", all, Actor, "atlas.lapsed." + action, ct);
        if (action != "keep") await store.MirrorAccountSettingAsync("atlas:" + id, null, null, action == "archive", Actor, ct);
        return Ok(new { error = (string?)null, ok = true });
    }

    // ------------------------------------------------------------------ engagement plan and outcomes

    [HttpPost("engagement/plan")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> EngagementPlan([FromBody] JsonObject body, CancellationToken ct)
    {
        var id = (string?)body["id"] ?? string.Empty;
        if (id.Length == 0) return Ok(new { error = "Unknown customer." });
        var (plan, outcomes) = await store.GetPlanAsync(id, ct);
        var op = (string?)body["op"];
        var entryId = (string?)body["entryId"];
        JsonObject? added = null;

        if (op == "remove") plan = new JsonArray(plan.Where(p => (string?)p?["id"] != entryId).Select(p => p!.DeepClone()).ToArray());
        else if (op is "done" or "undone")
        {
            foreach (var p in plan.OfType<JsonObject>().Where(p => (string?)p["id"] == entryId))
                p["done"] = op == "done" ? DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        }
        else
        {
            var text = Line(body["text"], 300);
            if (text.Length == 0) return Ok(new { error = "Write what you did." });
            var date = Date(body["date"]);
            added = new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString("N")[..12],
                ["date"] = date.Length > 0 ? date : DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["kind"] = (string?)body["kind"] == "win" ? "win" : "action",
                ["text"] = text,
                ["amount"] = TryNumber(body["amount"], out var amt) && amt is > 0 and < 1e9 ? (JsonNode?)Math.Round(amt, 2) : null,
                ["currency"] = "GBP",
                ["score"] = null,
                ["done"] = null,
            };
            plan.Add(added.DeepClone());
            while (plan.Count > 200) plan.RemoveAt(0);
        }

        await store.SavePlanAsync(id, plan, outcomes, Actor, "engagement.plan." + (op ?? "add"), ct);
        return Ok(new JsonObject { ["error"] = null, ["plan"] = plan.DeepClone(), ["added"] = added });
    }

    [HttpPost("engagement/outcome")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> EngagementOutcome([FromBody] JsonObject body, CancellationToken ct)
    {
        var id = (string?)body["id"] ?? string.Empty;
        if (id.Length == 0) return Ok(new { error = "Unknown customer." });
        var (plan, outcomes) = await store.GetPlanAsync(id, ct);

        if ((string?)body["op"] == "remove")
        {
            var oid = (string?)body["outcomeId"];
            outcomes = new JsonArray(outcomes.Where(o => (string?)o?["id"] != oid).Select(o => o!.DeepClone()).ToArray());
        }
        else
        {
            var outcome = (string?)body["outcome"];
            if (outcome is not ("renewed" or "downgraded" or "lost")) return Ok(new { error = "Pick renewed, downgraded or lost." });
            var date = Date(body["date"]);
            if (date.Length == 0) date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var kind = (string?)body["kind"] == "Softcat service" ? "Softcat service" : "Snow Atlas";
            outcomes = new JsonArray(outcomes.Where(o => !((string?)o?["date"] == date && (string?)o?["kind"] == kind)).Select(o => o!.DeepClone()).ToArray());
            outcomes.Add(new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString("N")[..12], ["date"] = date, ["kind"] = kind, ["outcome"] = outcome,
                ["reason"] = Line(body["reason"], 300), ["score"] = null, ["band"] = null,
                ["recorded"] = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            });
            while (outcomes.Count > 50) outcomes.RemoveAt(0);
        }

        await store.SavePlanAsync(id, plan, outcomes, Actor, "engagement.outcome", ct);
        return Ok(new JsonObject { ["error"] = null, ["outcomes"] = outcomes.DeepClone() });
    }

    // ------------------------------------------------------------------ suggestions & changes

    private static readonly HashSet<string> SuggestAreas = new(StringComparer.Ordinal) { "reports", "screens", "data", "scores", "alerts", "bug", "other" };

    [HttpGet("suggestions")]
    public async Task<IActionResult> Suggestions(CancellationToken ct)
    {
        var doc = await store.GetDocAsync("suggestions", ct);
        return Ok(new JsonObject
        {
            ["to"] = "OrbitSAM@softcat.com",
            ["sending"] = false,
            ["items"] = doc["items"]?.DeepClone() ?? new JsonArray(),
        });
    }

    [HttpPost("suggestions")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public async Task<IActionResult> AddSuggestion([FromBody] JsonObject body, CancellationToken ct)
    {
        var subject = ((string?)body["subject"] ?? string.Empty).Trim();
        var desc = ((string?)body["description"] ?? string.Empty).Trim();
        var area = (string?)body["area"] ?? string.Empty;
        if (subject.Length == 0) return Ok(new { ok = false, error = "Add a subject." });
        if (desc.Length == 0) return Ok(new { ok = false, error = "Add a description." });
        if (!SuggestAreas.Contains(area)) return Ok(new { ok = false, error = "Pick an area." });
        var kind = (string?)body["kind"] is "suggestion" or "change" or "bug" ? (string)body["kind"]! : "suggestion";
        var imp = (string?)body["importance"] is "nice" or "helps" or "blocking" ? (string)body["importance"]! : "nice";

        var item = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString("N")[..10], ["at"] = DateTimeOffset.UtcNow.ToString("o"),
            ["kind"] = kind, ["area"] = area, ["importance"] = imp,
            ["subject"] = subject.Length > 150 ? subject[..150] : subject,
            ["description"] = desc.Length > 5000 ? desc[..5000] : desc,
            ["from"] = Actor.Name, ["screen"] = Line(body["screen"], 60), ["version"] = "SAMSync build",
            ["to"] = "OrbitSAM@softcat.com", ["status"] = "saved",
            // Graph /me/sendMail (Mail.Send, on behalf of the signed-in person) comes with the Microsoft 365 connector
            ["note"] = "Saved in ORBIT. Emailing turns on when the Microsoft 365 connector is added to the SAMSync build.",
        };
        var doc = await store.GetDocAsync("suggestions", ct);
        var items = doc["items"] as JsonArray ?? new JsonArray();
        items.Insert(0, item.DeepClone());
        while (items.Count > 500) items.RemoveAt(items.Count - 1);
        doc["items"] = items;
        await store.SaveDocAsync("suggestions", doc, Actor, "suggestion.create", ct);
        return Ok(new JsonObject { ["ok"] = true, ["item"] = item });
    }

    // ------------------------------------------------------------------ small things

    [HttpPost("client-error")]
    public IActionResult ClientError([FromBody] JsonObject? body)
    {
        // A drawing error in the page. Only the place and the first line, never page data.
        var where = Line(body?["where"], 80);
        var msg = Line(body?["message"] ?? body?["msg"], 200);
        log.LogWarning("ORBIT page error at {Where}: {Message}", where, msg);
        return Ok(new { ok = true });
    }

    [HttpPost("refresh")]
    [HttpPost("local/retry")]
    [HttpPost("local/windows-settings")]
    public IActionResult NoOp() => Ok(new { ok = true });

    /// <summary>Live connector actions: not ported yet (the screens show the message).</summary>
    [HttpPost("summary/now")]
    [HttpPost("snow/check")]
    [HttpPost("snow/test")]
    [HttpPost("snow/discover")]
    [HttpPost("snow/forget")]
    [HttpPost("atlas/check")]
    [HttpPost("atlas/test")]
    [HttpPost("atlas/permissions")]
    [HttpPost("aternity/access")]
    [HttpPost("engagement/check")]
    [HttpPost("commercial/check")]
    [HttpPost("elp")]
    [HttpPost("elp/sweep")]
    [HttpPost("qbr/email")]
    [HttpPost("report/pdf")]
    [HttpPost("login")]
    [HttpPost("signout")]
    [HttpPost("servicenow/disconnect")]
    [Authorize(Policy = OrbitPolicies.OrbitWrite)]
    public IActionResult NotPortedYet() => Ok(new { ok = false, error = NotConnected });

    [HttpPost("export/atlas-users")]
    [Authorize(Policy = OrbitPolicies.OrbitAdmin)]
    public IActionResult ExportAtlasUsers() => Ok(new { ok = false, error = NotConnected });

    /// <summary>Desktop-only features that don't exist on the platform (doc 06, "Not ported").</summary>
    [HttpPost("share")]
    [HttpPost("backup/secrets-export")]
    [HttpPost("backup/secrets-import")]
    public IActionResult NotOnPlatform() =>
        StatusCode(StatusCodes.Status410Gone, new { ok = false, error = "Not in the SAMSync build: ORBIT's data is in the shared database, and connection secrets are kept in Azure Key Vault." });

    // ------------------------------------------------------------------ helpers

    private static JsonObject ActiveMutes(JsonObject all)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var key in all.Select(p => p.Key).ToList())
        {
            var until = (string?)all[key]?["until"];
            if (!DateTimeOffset.TryParse(until, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var u) || u <= now) all.Remove(key);
        }
        return all;
    }

    /// <summary>ORBIT's customer-name key (Get-NameKey): lower case, single spaces.</summary>
    internal static string NameKey(string name) =>
        string.Join(' ', name.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static bool IsCustomerKey(string key) =>
        key.Length <= 200 && (key.StartsWith("atlas:", StringComparison.Ordinal) || key.StartsWith("spe:", StringComparison.Ordinal) || key.StartsWith("aternity:", StringComparison.Ordinal));

    private static string Line(JsonNode? v, int max)
    {
        var s = v is JsonValue jv && jv.TryGetValue<string>(out var str) ? str : v?.ToString() ?? string.Empty;
        s = string.Join(' ', s.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
        return s.Length > max ? s[..max] : s;
    }

    private static string Date(JsonNode? v)
    {
        var s = Line(v, 10);
        return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? s : string.Empty;
    }

    private static bool TryNumber(JsonNode? v, out double n)
    {
        n = 0;
        if (v is not JsonValue jv) return false;
        if (jv.TryGetValue<double>(out n)) return true;
        if (jv.TryGetValue<int>(out var i)) { n = i; return true; }
        return jv.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n);
    }
}
