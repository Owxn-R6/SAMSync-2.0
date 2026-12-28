using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #547: a named set of escalation limits (working hours by priority, like the "escalations.check" rule's) that a managed
/// service customer's contract can pick (samsync.account_profiles.sla_policy_id, db/124). Admins keep the list in the admin
/// console; it is one JSON row in shared.app_settings (key <see cref="Key"/>). HOT customers still get half.
/// </summary>
public sealed record SlaPolicy(Guid Id, string Name, double P1Hours, double P2Hours, double P3Hours, double P4Hours)
{
    public const string Key = "escalation_sla_policies";

    public EscalationThresholds Thresholds => new(P1Hours, P2Hours, P3Hours, P4Hours);

    /// <summary>An unreadable or invalid row means no policies, so every customer uses the rule's limits.</summary>
    public static IReadOnlyList<SlaPolicy> Parse(string? json) => SettingList.Parse<SlaPolicy>(json, Validate);

    public static async Task<IReadOnlyList<SlaPolicy>> ReadAsync(PlatformDbContext db, CancellationToken ct)
        => Parse(await SettingList.ReadAsync(db, Key, ct));

    /// <summary>Null when the list can be saved, otherwise what's wrong. Hour limits match <see cref="EscalationThresholds.Parse"/>.</summary>
    public static string? Validate(IReadOnlyList<SlaPolicy> policies)
    {
        if (policies.Count > 50) return "Keep it to 50 SLA policies.";
        if (SettingList.NameError(policies.Select(p => (p.Id, (string?)p.Name)), "SLA policy") is { } error) return error;
        if (policies.Any(p => new[] { p.P1Hours, p.P2Hours, p.P3Hours, p.P4Hours }.Any(h => h is < 0.25 or > 2000)))
            return "Each limit must be between 0.25 and 2000 working hours.";
        return null;
    }
}

/// <summary>One task of a <see cref="ProjectTemplate"/>: booked DueDays calendar days after the project's booked date.</summary>
public sealed record ProjectTemplateTask(string Name, int EstimatedHours, int DueDays)
{
    /// <summary>The most hours a task can have, in a template or edited later.</summary>
    public const int MaxHours = 1000;
}

/// <summary>
/// Issue #547: a reusable task list for a consultancy offering, offered when a project is created. Admins keep the list in the
/// admin console; it is one JSON row in shared.app_settings (key <see cref="Key"/>).
/// </summary>
public sealed record ProjectTemplate(Guid Id, string Name, IReadOnlyList<ProjectTemplateTask> Tasks)
{
    public const string Key = "consultancy_project_templates";

    public static IReadOnlyList<ProjectTemplate> Parse(string? json) => SettingList.Parse<ProjectTemplate>(json, Validate);

    public static async Task<IReadOnlyList<ProjectTemplate>> ReadAsync(PlatformDbContext db, CancellationToken ct)
        => Parse(await SettingList.ReadAsync(db, Key, ct));

    public static string? Validate(IReadOnlyList<ProjectTemplate> templates)
    {
        if (templates.Count > 50) return "Keep it to 50 project templates.";
        if (SettingList.NameError(templates.Select(t => (t.Id, (string?)t.Name)), "template") is { } error) return error;
        foreach (var t in templates)
        {
            if (t.Tasks is not { Count: > 0 and <= 100 }) return $"\"{t.Name}\" needs between 1 and 100 tasks.";
            if (t.Tasks.Any(k => string.IsNullOrWhiteSpace(k?.Name) || k.Name.Trim().Length > 200)) return $"Every task in \"{t.Name}\" needs a name of up to 200 characters.";
            if (t.Tasks.Any(k => k.EstimatedHours is < 0 or > ProjectTemplateTask.MaxHours)) return $"Task hours in \"{t.Name}\" must be between 0 and {ProjectTemplateTask.MaxHours}.";
            if (t.Tasks.Any(k => k.DueDays is < 0 or > 730)) return $"Due days in \"{t.Name}\" must be between 0 and 730.";
        }
        return null;
    }
}

internal static class SettingList
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<T> Parse<T>(string? json, Func<IReadOnlyList<T>, string?> validate)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            var list = JsonSerializer.Deserialize<List<T>>(json, Json);
            return list is not null && !list.Any(x => x is null) && validate(list) is null ? list : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static Task<string?> ReadAsync(PlatformDbContext db, string key, CancellationToken ct)
        => db.AppSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);

    public static string? NameError(IEnumerable<(Guid Id, string? Name)> items, string noun)
    {
        var list = items.ToList();
        if (list.Any(i => i.Id == Guid.Empty) || list.Select(i => i.Id).Distinct().Count() != list.Count) return $"Each {noun} needs an id of its own.";
        if (list.Any(i => string.IsNullOrWhiteSpace(i.Name) || i.Name.Trim().Length > 100)) return $"Each {noun} needs a name of up to 100 characters.";
        if (list.Select(i => i.Name!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != list.Count) return $"Each {noun} needs a different name.";
        return null;
    }
}
