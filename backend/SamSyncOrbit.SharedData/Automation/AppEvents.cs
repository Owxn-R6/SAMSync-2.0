using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SamSyncOrbit.SharedData.Entities;
using static SamSyncOrbit.SharedData.Automation.RuleFilter;

namespace SamSyncOrbit.SharedData.Automation;

/// <summary>
/// Issue #30: the app events a rule can start from, and the fields its conditions and {{field}} text can use.
/// "customer" and "owner"/"author" are names the engine looks up; the rest is a copy of the record when it happened.
/// </summary>
public static class AppEvents
{
    // KEEP IN STEP: admin-frontend/src/utils/ruleBuilder.ts (EVENTS)
    public const string Trigger = "Event";
    /// <summary>Rule runs started by rule runs stop here, so two rules cannot feed each other for ever.</summary>
    public const int MaxDepth = 3;

    public const string CaseCreated = "case.created", CaseUpdated = "case.updated", CaseClosed = "case.closed",
        RenewalDue = "renewal.due", RenewalExpired = "renewal.expired", CustomerHot = "customer.hot",
        DocumentSigned = "document.signed", TaskOverdue = "task.overdue", NoteAdded = "note.added",
        OrbitHealthChanged = "orbit.health_changed";

    private static readonly (string, Kind)[] CaseFields =
    [
        ("customer", Kind.Text), ("caseNumber", Kind.Text), ("priority", Kind.Text), ("state", Kind.Text),
        ("category", Kind.Text), ("source", Kind.Text), ("isHotCase", Kind.Bool), ("owner", Kind.Text), ("shortDescription", Kind.Text)
    ];

    private static readonly (string, Kind)[] RenewalFields =
        [("customer", Kind.Text), ("licenseCount", Kind.Number), ("billingSchedule", Kind.Text), ("isNoticeServed", Kind.Bool), ("owner", Kind.Text)];

    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, Kind>> Fields =
        new Dictionary<string, IReadOnlyDictionary<string, Kind>>(StringComparer.Ordinal)
        {
            [CaseCreated] = Of(CaseFields),
            [CaseUpdated] = Of([.. CaseFields, ("changed", Kind.Text)]),
            [CaseClosed] = Of(CaseFields),
            [RenewalDue] = Of([.. RenewalFields, ("daysLeft", Kind.Number)]),
            [RenewalExpired] = Of([.. RenewalFields, ("daysOverdue", Kind.Number)]),
            [CustomerHot] = Of([("customer", Kind.Text), ("hotLevel", Kind.Text), ("customerType", Kind.Text)]),
            [DocumentSigned] = Of([("customer", Kind.Text), ("documentName", Kind.Text), ("documentFormat", Kind.Text), ("owner", Kind.Text)]),
            [TaskOverdue] = Of([("customer", Kind.Text), ("taskName", Kind.Text), ("status", Kind.Text), ("owner", Kind.Text), ("daysOverdue", Kind.Number)]),
            [NoteAdded] = Of([("customer", Kind.Text), ("about", Kind.Text), ("author", Kind.Text), ("text", Kind.Text)]),
            [OrbitHealthChanged] = Of([("customer", Kind.Text), ("oldBand", Kind.Text), ("newBand", Kind.Text), ("bandChanged", Kind.Bool),
                ("oldScore", Kind.Number), ("newScore", Kind.Number), ("scoreChange", Kind.Number), ("trend", Kind.Number)])
        };

    private static IReadOnlyDictionary<string, Kind> Of((string, Kind)[] fields)
        => fields.ToDictionary(f => f.Item1, f => f.Item2, StringComparer.Ordinal);

    /// <summary>Case fields whose change is an update; bookkeeping such as UpdatedAt or the ServiceNow sync time is not.</summary>
    public static readonly string[] CaseWatched =
    [
        nameof(SharedCase.State), nameof(SharedCase.Priority), nameof(SharedCase.AssignedUserId), nameof(SharedCase.IsHotCase),
        nameof(SharedCase.ShortDescription), nameof(SharedCase.Category), nameof(SharedCase.AssignmentGroup), nameof(SharedCase.AccountId)
    ];

    public static bool IsClosed(string? state) => !SharedCase.ActiveFor(state, true);

    // Each snapshot keeps the ids the engine turns into names: accountId, and ownerUserId shown as "owner" or "author"
    public static Dictionary<string, object?> Snapshot(SharedCase c) => new()
    {
        ["accountId"] = c.AccountId, ["ownerUserId"] = c.AssignedUserId, ["caseNumber"] = c.CaseNumber, ["priority"] = c.Priority,
        ["state"] = c.State, ["category"] = c.Category, ["source"] = c.CaseSource, ["isHotCase"] = c.IsHotCase, ["shortDescription"] = c.ShortDescription
    };

    public static Dictionary<string, object?> Snapshot(SharedAccountRenewal r, DateOnly today) => new()
    {
        ["accountId"] = r.AccountId, ["ownerUserId"] = r.OwnerUserId, ["licenseCount"] = r.LicenseCount, ["billingSchedule"] = r.BillingSchedule,
        ["isNoticeServed"] = r.IsNoticeServed, ["daysLeft"] = r.EndDate.DayNumber - today.DayNumber, ["daysOverdue"] = today.DayNumber - r.EndDate.DayNumber
    };

    public static Dictionary<string, object?> Snapshot(SamAccountProfile p) => new()
    {
        ["accountId"] = p.AccountId, ["hotLevel"] = p.HotLevelCode, ["customerType"] = p.CustomerType
    };

    public static Dictionary<string, object?> Snapshot(SamDocumentEntity d) => new()
    {
        ["accountId"] = d.AccountId, ["ownerUserId"] = d.ConsultantUserId, ["documentName"] = d.DocumentName, ["documentFormat"] = d.DocumentFormat
    };

    public static Dictionary<string, object?> Snapshot(SamConsultancyTask t, Guid? accountId, DateOnly today) => new()
    {
        ["accountId"] = accountId, ["ownerUserId"] = t.AssignedUserId, ["taskName"] = t.TaskName, ["status"] = t.StatusCode,
        ["daysOverdue"] = t.BookedAt is { } booked ? today.DayNumber - DateOnly.FromDateTime(booked.UtcDateTime).DayNumber : 0
    };

    /// <summary>Issue #545: ORBIT's latest reading for an account against the one before it, copied from what ORBIT saved
    /// (orbit.account_metrics_daily.health_json). Sync scores nothing: band, score and trend are ORBIT's, scoreChange is new minus old.</summary>
    public static Dictionary<string, object?> Snapshot(Guid accountId, string? previousJson, string? latestJson)
    {
        var (oldBand, oldScore, _) = OrbitReading(previousJson);
        var (newBand, newScore, trend) = OrbitReading(latestJson);
        return new()
        {
            ["accountId"] = accountId, ["oldBand"] = oldBand, ["newBand"] = newBand, ["bandChanged"] = oldBand is not null && newBand is not null && oldBand != newBand,
            ["oldScore"] = oldScore, ["newScore"] = newScore, ["scoreChange"] = newScore - oldScore, ["trend"] = trend
        };
    }

    /// <summary>The band changed, or the score fell, between two of ORBIT's readings: what raises <see cref="OrbitHealthChanged"/>.</summary>
    public static bool IsOrbitHealthChange(Dictionary<string, object?> values)
        => values["bandChanged"] is true || values["scoreChange"] is int change && change < 0;

    // KEEP IN STEP with OrbitIndicatorReader.Map: only ORBIT's own bands, scores 0-100 and trends -100 to 100 are copied
    private static (string? Band, int? Score, int? Trend) OrbitReading(string? json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json ?? "{}");
            var r = doc.RootElement;
            if (r.ValueKind != System.Text.Json.JsonValueKind.Object) return (null, null, null);
            var band = r.TryGetProperty("band", out var b) && b.ValueKind == System.Text.Json.JsonValueKind.String && b.GetString() is "green" or "amber" or "red" ? b.GetString() : null;
            return (band, Int(r, "score") is int s and >= 0 and <= 100 ? s : null, Int(r, "trend") is int t and >= -100 and <= 100 ? t : null);
        }
        catch (System.Text.Json.JsonException)
        {
            return (null, null, null);
        }

        static int? Int(System.Text.Json.JsonElement o, string key)
            => o.TryGetProperty(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
    }

    public static Dictionary<string, object?> Snapshot(SharedTimelineNote n) => new()
    {
        ["accountId"] = n.EntityType == "Account" ? n.EntityId : null, ["ownerUserId"] = n.AuthorUserId, ["about"] = n.EntityType,
        ["aboutId"] = n.EntityId, ["text"] = n.Body.Length > 2000 ? n.Body[..2000] : n.Body
    };
}

/// <summary>Issue #30: turns the changes in a save into app events, added to the same save so both are written or neither is.</summary>
public static class AppEventCapture
{
    public static void Capture(PlatformDbContext db)
    {
        db.ChangeTracker.DetectChanges();
        var queued = new HashSet<(string, Guid)>();
        var found = new List<(string Type, Guid Id, Dictionary<string, object?> Values)>();
        foreach (var entry in db.ChangeTracker.Entries())
        {
            switch (entry.Entity)
            {
                // Already queued by a save that failed and is being tried again
                case PlatformAppEvent { } queuedEvent when entry.State == EntityState.Added:
                    queued.Add((queuedEvent.EventType, queuedEvent.EntityId));
                    break;
                case SharedCase c when entry.State == EntityState.Added:
                    found.Add((AppEvents.CaseCreated, c.Id, AppEvents.Snapshot(c)));
                    break;
                case SharedCase c when entry.State == EntityState.Modified:
                {
                    var changed = AppEvents.CaseWatched.Where(p => Changed(entry.Property(p))).ToList();
                    if (changed.Count == 0) break;
                    var values = AppEvents.Snapshot(c);
                    values["changed"] = string.Join(", ", changed);
                    found.Add((AppEvents.CaseUpdated, c.Id, values));
                    if (changed.Contains(nameof(SharedCase.State)) && AppEvents.IsClosed(c.State)
                        && !AppEvents.IsClosed(entry.Property(nameof(SharedCase.State)).OriginalValue as string))
                        found.Add((AppEvents.CaseClosed, c.Id, AppEvents.Snapshot(c)));
                    break;
                }
                case SamAccountProfile p when p.IsHotCustomer
                    && (entry.State == EntityState.Added || (entry.State == EntityState.Modified && Changed(entry.Property(nameof(SamAccountProfile.IsHotCustomer))))):
                    found.Add((AppEvents.CustomerHot, p.AccountId, AppEvents.Snapshot(p)));
                    break;
                case SamDocumentEntity d when entry.State == EntityState.Modified && d.ReviewStatus == "Approved"
                    && Changed(entry.Property(nameof(SamDocumentEntity.ReviewStatus))):
                    found.Add((AppEvents.DocumentSigned, d.Id, AppEvents.Snapshot(d)));
                    break;
                case SharedTimelineNote n when entry.State == EntityState.Added:
                    found.Add((AppEvents.NoteAdded, n.Id, AppEvents.Snapshot(n)));
                    break;
            }
        }

        foreach (var (type, id, values) in found.Where(f => !queued.Contains((f.Type, f.Id))))
            db.AppEvents.Add(New(type, id, values, db.AutomationRuleId, db.AutomationDepth));
    }

    public static PlatformAppEvent New(string type, Guid entityId, Dictionary<string, object?> values, Guid? causedByRuleId = null, int depth = 0, string? dedupeKey = null)
        => new()
        {
            Id = Guid.NewGuid(), EventType = type, EntityId = entityId, AccountId = values.GetValueOrDefault("accountId") as Guid?,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(values), DedupeKey = dedupeKey,
            CausedByRuleId = causedByRuleId, Depth = depth, CreatedAt = DateTimeOffset.UtcNow
        };

    private static bool Changed(PropertyEntry p) => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue);
}

/// <summary>Issue #30: the record a rule run is about, with the fields its conditions and {{field}} text read.
/// Null for schedule runs, which work on many records at once.</summary>
public sealed record RuleRecord(string EventType, Guid EntityId, Guid? AccountId, IReadOnlyDictionary<string, object?> Values)
{
    /// <summary>case, renewal, account, document, task or note.</summary>
    public string Entity => EventType is AppEvents.CustomerHot or AppEvents.OrbitHealthChanged ? "account" : EventType[..EventType.IndexOf('.')];

    /// <summary>What the record actions change: the case itself, else the record's customer. Null when the record has no customer.</summary>
    public RuleSubject? Subject => Entity == "case"
        ? new RuleSubject("Case", EntityId, AccountId)
        : AccountId is { } account ? new RuleSubject("Account", account, account) : null;
}
