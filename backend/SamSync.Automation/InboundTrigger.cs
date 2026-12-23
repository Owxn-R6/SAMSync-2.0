using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

public sealed class InboundSecret
{
    public Guid RuleId { get; set; }
    public string SecretHash { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>db/055. Its own context: only the engine touches this table.</summary>
public sealed class InboundDbContext(DbContextOptions<InboundDbContext> options) : DbContext(options)
{
    public DbSet<InboundSecret> Secrets => Set<InboundSecret>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<InboundSecret>().ToTable("automation_inbound_secrets", "platform").HasKey(s => s.RuleId);
        b.Entity<InboundSecret>().Property(s => s.RuleId).ValueGeneratedNever();
    }
}

public sealed record InboundCall(string? Secret, string? Payload);

/// <summary>Calls accepted per rule per minute. shortcut: counted per replica; count in the database if the engine runs many.</summary>
public sealed class InboundRuleLimiter
{
    public const int PerMinute = 60;

    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(id =>
        RateLimitPartition.GetFixedWindowLimiter(id, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = PerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));

    public bool TryTake(Guid ruleId) => _limiter.AttemptAcquire(ruleId).IsAcquired;
}

public static class InboundTrigger
{
    /// <summary>A new secret for the rule, replacing any old one. Returned once; only its hash is kept.</summary>
    public static async Task<string> NewSecretAsync(InboundDbContext db, Guid ruleId, CancellationToken ct)
    {
        var secret = "whk_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var row = await db.Secrets.FirstOrDefaultAsync(s => s.RuleId == ruleId, ct);
        if (row is null) db.Secrets.Add(row = new InboundSecret { RuleId = ruleId });
        row.SecretHash = Hash(secret);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return secret;
    }

    public static async Task<(int Status, string? Error, bool Notified)> ReceiveAsync(
        PlatformDbContext db, InboundDbContext secrets, IMessageBus bus, InboundRuleLimiter limiter,
        Guid ruleId, InboundCall call, CancellationToken ct, IServiceProvider? services = null)
    {
        var rule = await db.AutomationRules.FirstOrDefaultAsync(r => r.Id == ruleId, ct);
        var stored = await secrets.Secrets.AsNoTracking().FirstOrDefaultAsync(s => s.RuleId == ruleId, ct);
        // One answer for no such rule and wrong secret, so rule ids cannot be probed
        if (rule is not { TriggerType: InboundPayload.Trigger, IsBuiltIn: false } || stored is null || string.IsNullOrEmpty(call.Secret)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(call.Secret)), Encoding.ASCII.GetBytes(stored.SecretHash)))
            return (401, "Unknown endpoint or wrong secret.", false);
        // After the secret check, so a stranger cannot use up the rule's allowance
        if (!limiter.TryTake(ruleId)) return (429, "Too many calls for this rule. Try again in a minute.", false);
        if (!rule.IsEnabled) return (409, "This rule is switched off.", false);
        if (Encoding.UTF8.GetByteCount(call.Payload ?? "") > InboundPayload.MaxBytes) return (413, "The payload is too large.", false);

        JsonElement payload;
        try
        {
            using var doc = JsonDocument.Parse(call.Payload ?? "");
            payload = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return (400, "The body is not valid JSON.", false);
        }
        if (payload.ValueKind != JsonValueKind.Object) return (400, "The body must be a JSON object.", false);
        var sample = InboundPayload.Sample(rule.ConditionsJson);
        if (sample is { } shape && InboundPayload.ShapeError(shape, payload) is { } wrong) return (422, wrong, false);

        var now = DateTimeOffset.UtcNow;
        var run = new PlatformAutomationJobRun
        {
            Id = Guid.NewGuid(), JobName = $"rule:{rule.Name}", TargetApp = rule.TargetApp, RuleId = rule.Id,
            TriggerSource = InboundPayload.Trigger, Status = "Succeeded", StartedAt = now, FinishedAt = now
        };
        var notified = false;
        try
        {
            object summary = new { conditionsMet = false };
            if (RuleFilter.Matches(RuleFilter.Read(rule.ConditionsJson), InboundPayload.Fields(sample), InboundPayload.Values(payload)))
            {
                var filled = new PlatformAutomationRule
                {
                    Id = rule.Id, Name = rule.Name, TargetApp = rule.TargetApp, ConditionsJson = "{}",
                    ActionsJson = InboundPayload.Render(rule.ActionsJson, payload)
                };
                // Publishing saves, so the run is added first and written with the notification
                db.AutomationJobRuns.Add(run);
                (_, notified) = await ScheduledAutomationWorker.ExecuteCustomActionsAsync(filled, run.Id, db, bus, ct, services: services);
                summary = new { conditionsMet = true };
            }
            else
            {
                db.AutomationJobRuns.Add(run);
            }
            // Never the payload itself: it may hold personal data or secrets
            run.SummaryJson = JsonSerializer.Serialize(summary);
            rule.LastRunStatus = "Succeeded";
        }
        catch (InvalidOperationException ex)
        {
            if (db.Entry(run).State == EntityState.Detached) db.AutomationJobRuns.Add(run);
            run.Status = rule.LastRunStatus = "Failed";
            run.SummaryJson = JsonSerializer.Serialize(new { error = ex.Message });
        }
        rule.LastRunAt = rule.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return run.Status == "Succeeded" ? (202, null, notified) : (500, "The rule could not run. See its history.", false);
    }

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
