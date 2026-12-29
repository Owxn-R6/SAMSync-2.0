using SamSyncOrbit.SharedData;

namespace SamSync.Api.Models;

/// <summary>
/// The fixed choices for the account screen's dropdowns. The API rejects any other value, except a
/// value that was saved before the field became a dropdown and is sent back unchanged.
/// KEEP IN STEP with frontend/src/data/accountFieldOptions.ts.
/// </summary>
public static class AccountFieldOptions
{
    /// <summary>Issue #489: how db/099 tells two spellings of one account manager apart (trimmed, single spaces, any case). db/108 keys ITXM Specialist names the same way.</summary>
    public static string AccountManagerKey(string? name)
        => string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    public static readonly IReadOnlyList<string> Platforms = ["Snow Atlas", "SPE", "SLM", "Flexera One", "Xensam", "Dex", "Zluri"];

    /// <summary>Only these platforms have a location. Every other platform must have none.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> PlatformLocations =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Snow Atlas"] = ["UK South", "West Europe"],
            ["SLM"] = ["Local", "Dedicated"],
            ["SPE"] = ["2", "3", "4", "5"],
        };

    /// <summary>Issue #488: managed service types and billing schedules are lists admins edit; these are only the starting values.</summary>
    public static IReadOnlyList<string> ManagedServiceTypes => OptionLists.Seeded[OptionLists.ManagedServiceType];

    public static readonly IReadOnlyList<string> HotLevels = ["Green", "Amber", "Red"];

    /// <summary>KEEP IN STEP with MAX_HOT_TEXT_LENGTH in frontend/src/data/hotCustomers.ts.</summary>
    public const int MaxHotTextLength = 1000;

    public static IReadOnlyList<string> BillingSchedules => OptionLists.Seeded[OptionLists.BillingSchedule];

    /// <summary>The old people list (samsync.lookup_catalog) for SAM Support, Analyst Aligned and L3 Escalation. Replaced by users (issue #486); old names still show.</summary>
    public const string IntelligenceAnalystCategory = "IntelligenceAnalyst";

    /// <summary>The old people list for ITXM Specialist. Replaced by a typed name (issue #535, db/108).</summary>
    public const string ItxmSpecialistCategory = "ItxmSpecialist";

    /// <summary>Issue #486: the ids of the people this kind of work can be given to: active users with "Can be assigned to"
    /// whose team does it (<see cref="TeamWork"/>).</summary>
    public static HashSet<string> AssignableIds(IEnumerable<AppUser> users, string kind) =>
        users.Where(u => u.IsActive && u.CanBeAssigned && TeamWork.Allows(u.TeamName, kind)).Select(u => u.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Issue #486: a person must be someone who can be assigned work. The one already saved can be sent back unchanged,
    /// so a record whose person has left, or can no longer be assigned, still saves.
    /// </summary>
    public static void CheckAssignee(Dictionary<string, string[]> errors, string field, string? userId, string? savedUserId, IReadOnlySet<string> assignable)
    {
        if (string.IsNullOrEmpty(userId) || assignable.Contains(userId)) return;
        if (string.Equals(userId, savedUserId, StringComparison.OrdinalIgnoreCase)) return;
        errors[field] = [$"{field} must be someone who can be assigned work."];
    }

    /// <summary>CheckAssignee for a record with one person.</summary>
    public static Dictionary<string, string[]> AssigneeErrors(string field, string? userId, string? savedUserId, IEnumerable<AppUser> users, string kind)
    {
        var errors = new Dictionary<string, string[]>();
        CheckAssignee(errors, field, userId, savedUserId, AssignableIds(users, kind));
        return errors;
    }

    public static IReadOnlyList<string> LocationsFor(string? platform) =>
        platform is not null && PlatformLocations.TryGetValue(platform, out var locations) ? locations : [];

    /// <summary>
    /// Checks the dropdown fields of an account. <paramref name="existing"/> is the saved account,
    /// or null for a new one. <paramref name="lists"/> are the values offered now (OptionLists.OfferedAsync).
    /// Returns field name to message for each problem.
    /// </summary>
    public static Dictionary<string, string[]> Validate(
        Account account,
        Account? existing,
        IReadOnlyList<AppUser>? users = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? lists = null)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(account.Name)) errors[nameof(Account.Name)] = ["Customer name is required."];

        if (users is not null)
        {
            CheckAssignee(errors, nameof(Account.SamSupportOwnerUserId), account.SamSupportOwnerUserId, existing?.SamSupportOwnerUserId, AssignableIds(users, TeamWork.SamSupport));
            CheckAssignee(errors, nameof(Account.IntelligenceAnalystUserId), account.IntelligenceAnalystUserId, existing?.IntelligenceAnalystUserId, AssignableIds(users, TeamWork.IntelAnalyst));
            CheckAssignee(errors, nameof(Account.L3EscalationUserId), account.L3EscalationUserId, existing?.L3EscalationUserId, AssignableIds(users, TeamWork.L3));
        }

        Check(errors, nameof(Account.Platform), account.Platform, existing?.Platform, Platforms);
        if (account.Platforms is { } list && PlatformListError(list, existing) is { } listError) errors[nameof(Account.Platforms)] = [listError];
        Check(errors, nameof(Account.ManagedServiceType), account.ManagedServiceType, existing?.ManagedServiceType, Offered(lists, OptionLists.ManagedServiceType));
        // Issue #425: a type only means something on a managed account. Only a new value is refused, so older data still saves.
        if (!account.IsManagedService && !string.IsNullOrEmpty(account.ManagedServiceType) && account.ManagedServiceType != existing?.ManagedServiceType)
        {
            errors[nameof(Account.ManagedServiceType)] = ["Only a managed service customer can have a managed service type. Tick Is Managed Service first."];
        }
        Check(errors, nameof(Account.HotEscalationLevel), account.HotEscalationLevel, existing?.HotEscalationLevel, HotLevels);
        if (account.IsHotCustomer && existing?.IsHotCustomer != true && string.IsNullOrWhiteSpace(account.HotReason))
        {
            errors[nameof(Account.HotReason)] = ["Say why the customer is being made HOT."];
        }
        if (account.HotReason is { Length: > MaxHotTextLength }) errors[nameof(Account.HotReason)] = [$"The reason must be {MaxHotTextLength} characters or fewer."];
        if (account.HotResolution is { Length: > MaxHotTextLength }) errors[nameof(Account.HotResolution)] = [$"The resolution must be {MaxHotTextLength} characters or fewer."];
        if (!string.IsNullOrWhiteSpace(account.HotSince))
        {
            var since = Data.HotCustomerRules.ParseSince(account.HotSince);
            if (since is null) errors[nameof(Account.HotSince)] = ["HOT since must be a date."];
            else if (since > DateTimeOffset.UtcNow.AddDays(1)) errors[nameof(Account.HotSince)] = ["HOT since can't be in the future."];
        }

        var platformUnchanged = existing is not null && account.Platform == existing.Platform;
        var locationUnchanged = platformUnchanged && account.PlatformLocation == existing!.PlatformLocation;
        if (!string.IsNullOrEmpty(account.PlatformLocation) && !locationUnchanged)
        {
            var allowed = LocationsFor(account.Platform);
            if (allowed.Count == 0)
            {
                errors[nameof(Account.PlatformLocation)] = [$"{Describe(account.Platform)} has no platform location, so leave it empty."];
            }
            else if (!allowed.Contains(account.PlatformLocation, StringComparer.Ordinal))
            {
                errors[nameof(Account.PlatformLocation)] = [$"Platform location for {account.Platform} must be one of: {string.Join(", ", allowed)}."];
            }
        }

        return errors;
    }

    /// <summary>The same rules for each row as for one platform; a row saved before is accepted as it is.</summary>
    private static string? PlatformListError(List<AccountPlatform> list, Account? existing)
    {
        var saved = existing?.AllPlatforms().Select(p => (p.Platform, p.Location ?? "")).ToHashSet() ?? [];
        foreach (var row in list)
        {
            var location = row.Location ?? "";
            if (saved.Contains((row.Platform, location))) continue;
            if (!Platforms.Contains(row.Platform, StringComparer.Ordinal)) return $"Each platform must be one of: {string.Join(", ", Platforms)}.";
            var allowed = LocationsFor(row.Platform);
            if (location.Length == 0 || allowed.Contains(location, StringComparer.Ordinal)) continue;
            return allowed.Count == 0 ? $"{row.Platform} has no platform location, so leave it empty." : $"Platform location for {row.Platform} must be one of: {string.Join(", ", allowed)}.";
        }
        if (list.Count > 0 && list.Count(p => p.IsMain) != 1) return "Mark exactly one platform as the main one.";
        return list.Select(p => (p.Platform, p.Location ?? "")).Distinct().Count() < list.Count ? "A platform is listed twice." : null;
    }

    /// <summary>Issue #136: how a renewal ended up, or Open while it's being worked.</summary>
    public static readonly IReadOnlyList<string> RenewalOutcomes = ["Open", "Renewed", "At risk", "Lost", "Deferred"];
    /// <summary>What a customer said when told it's ending. KEEP IN STEP: ck_account_renewals_answer in db/118, RENEWAL_ANSWERS in frontend/src/types.ts and orbit's Journey.cs.</summary>
    public static readonly IReadOnlyList<string> RenewalAnswers = ["Staying", "Leaving", "Not sure"];

    /// <summary>
    /// Checks a renewal. <paramref name="existing"/> is the saved renewal, or null for a new one; a new one must name
    /// one of <paramref name="accountIds"/> (issue #410: never fall back to another account).
    /// </summary>
    public static Dictionary<string, string[]> ValidateRenewal(AccountRenewal renewal, AccountRenewal? existing, IReadOnlyCollection<string>? accountIds = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? lists = null, IReadOnlyCollection<string>? services = null)
    {
        var errors = new Dictionary<string, string[]>();
        if (existing is null) CheckAccount(errors, nameof(AccountRenewal.AccountId), renewal.AccountId, accountIds);
        Check(errors, nameof(AccountRenewal.BillingSchedule), renewal.BillingSchedule, existing?.BillingSchedule, Offered(lists, OptionLists.BillingSchedule));
        Check(errors, nameof(AccountRenewal.Outcome), renewal.Outcome, null, RenewalOutcomes);
        if (!string.IsNullOrEmpty(renewal.NextActionDue) && !DateOnly.TryParseExact(renewal.NextActionDue, "yyyy-MM-dd", out _))
            errors[nameof(AccountRenewal.NextActionDue)] = ["NextActionDue must be a date (yyyy-MM-dd)."];
        if (renewal.NextAction?.Length > 500)
            errors[nameof(AccountRenewal.NextAction)] = ["NextAction must be 500 characters or fewer."];
        if (!string.IsNullOrEmpty(renewal.ToldOn) && !DateOnly.TryParseExact(renewal.ToldOn, "yyyy-MM-dd", out _))
            errors[nameof(AccountRenewal.ToldOn)] = ["ToldOn must be a date (yyyy-MM-dd)."];
        if (!string.IsNullOrEmpty(renewal.Answer)) Check(errors, nameof(AccountRenewal.Answer), renewal.Answer, null, RenewalAnswers);
        if (!string.IsNullOrEmpty(renewal.ServiceId) && renewal.ServiceId != existing?.ServiceId && services?.Contains(renewal.ServiceId) != true)
            errors[nameof(AccountRenewal.ServiceId)] = ["ServiceId must be one of the services set up in ORBIT."];
        // numeric(12,2) in db/130
        if (renewal.RenewalValue is < 0 or >= 10_000_000_000m || renewal.RenewalValue is decimal v && decimal.Round(v, 2) != v)
            errors[nameof(AccountRenewal.RenewalValue)] = ["RenewalValue must be between 0 and 9,999,999,999.99, in pounds and pence."];
        return errors;
    }

    /// <summary>KEEP IN STEP with ConsultancyProject in frontend/src/types.ts.</summary>
    public static readonly IReadOnlyList<string> ConsultancyStatuses = ["New", "In Progress", "Awaiting Sign-Off", "Completed"];

    public static readonly IReadOnlyList<string> ConsultancyWorkTypes = ["Healthcheck", "Implementation", "Migration", "Scoping", "Upgrade"];

    /// <summary>
    /// Issue #410: checks a consultancy project. <paramref name="existing"/> is the saved project, or null for a new
    /// one; a new one must name one of <paramref name="accountIds"/>. An older status or work type sent back unchanged is kept.
    /// </summary>
    public static Dictionary<string, string[]> ValidateProject(ConsultancyProject project, ConsultancyProject? existing, IReadOnlyCollection<string>? accountIds = null)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(project.ProjectName)) errors[nameof(ConsultancyProject.ProjectName)] = ["Project name is required."];
        if (existing is null) CheckAccount(errors, nameof(ConsultancyProject.AccountId), project.AccountId, accountIds);
        else
        {
            // The saved row can't hold an empty status or work type.
            if (string.IsNullOrEmpty(project.Status)) errors[nameof(ConsultancyProject.Status)] = ["Status is required."];
            if (string.IsNullOrEmpty(project.WorkType)) errors[nameof(ConsultancyProject.WorkType)] = ["WorkType is required."];
        }
        Check(errors, nameof(ConsultancyProject.Status), project.Status, existing?.Status, ConsultancyStatuses);
        Check(errors, nameof(ConsultancyProject.WorkType), project.WorkType, existing?.WorkType, ConsultancyWorkTypes);
        if (!string.IsNullOrEmpty(project.DueDate) && !DateOnly.TryParseExact(project.DueDate, "yyyy-MM-dd", out _)) errors[nameof(ConsultancyProject.DueDate)] = ["Pick a day."];
        if (project.WaitingOn is { Length: > 200 }) errors[nameof(ConsultancyProject.WaitingOn)] = ["Use 200 letters at most."];
        return errors;
    }

    /// <summary>KEEP IN STEP with ConsultancyTask in frontend/src/types.ts.</summary>
    public static readonly IReadOnlyList<string> TaskStatuses = ["New", "In Progress", "Completed"];

    /// <summary>Only changed values are checked, so an older task still saves. An empty booked date clears it.</summary>
    public static Dictionary<string, string[]> ValidateTask(ConsultancyTask task, ConsultancyTask existing)
    {
        var errors = new Dictionary<string, string[]>();
        Check(errors, nameof(ConsultancyTask.Status), task.Status, existing.Status, TaskStatuses);
        if (task.EstimatedHours != existing.EstimatedHours && task.EstimatedHours is < 0 or > ProjectTemplateTask.MaxHours)
            errors[nameof(ConsultancyTask.EstimatedHours)] = [$"Hours must be from 0 to {ProjectTemplateTask.MaxHours}."];
        if (!string.IsNullOrEmpty(task.BookedDate) && task.BookedDate != existing.BookedDate
            && !(DateOnly.TryParseExact(task.BookedDate, "yyyy-MM-dd", out var booked) && booked.Year is >= 2000 and <= 2099))
            errors[nameof(ConsultancyTask.BookedDate)] = ["Pick a day from 2000 to 2099."];
        return errors;
    }

    private static void CheckAccount(Dictionary<string, string[]> errors, string field, string? accountId, IReadOnlyCollection<string>? accountIds)
    {
        if (string.IsNullOrWhiteSpace(accountId)) errors[field] = ["Pick a customer."];
        else if (accountIds is not null && !accountIds.Contains(accountId)) errors[field] = ["That customer doesn't exist."];
    }

    public static IReadOnlyList<string> Offered(IReadOnlyDictionary<string, IReadOnlyList<string>>? lists, string category) =>
        lists?.GetValueOrDefault(category) ?? OptionLists.Seeded[category];

    private static void Check(Dictionary<string, string[]> errors, string field, string? value, string? existingValue, IReadOnlyList<string> allowed)
    {
        if (string.IsNullOrEmpty(value)) return;
        if (allowed.Contains(value, StringComparer.Ordinal)) return;
        if (existingValue is not null && value == existingValue) return; // older value, sent back unchanged
        errors[field] = [$"{field} must be one of: {string.Join(", ", allowed)}."];
    }

    private static string Describe(string? platform) => string.IsNullOrEmpty(platform) ? "A customer with no platform" : platform;
}
