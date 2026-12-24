namespace SamSync.Api.Models;

/// <summary>
/// The fixed choices for the account screen's dropdowns. The API rejects any other value, except a
/// value that was saved before the field became a dropdown and is sent back unchanged.
/// KEEP IN STEP with frontend/src/data/accountFieldOptions.ts.
/// </summary>
public static class AccountFieldOptions
{
    public static readonly IReadOnlyList<string> Platforms = ["Snow Atlas", "SPE", "SLM", "Flexera One", "Xensam"];

    /// <summary>Only these platforms have a location. Every other platform must have none.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> PlatformLocations =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["Snow Atlas"] = ["UK South", "West Europe"],
            ["SLM"] = ["Local", "Dedicated"],
            ["SPE"] = ["2", "3", "4", "5"],
        };

    public static readonly IReadOnlyList<string> ManagedServiceTypes = ["QBR", "Tier 1", "Tier 2"];

    public static readonly IReadOnlyList<string> HotLevels = ["Green", "Amber", "Red"];

    /// <summary>KEEP IN STEP with MAX_HOT_TEXT_LENGTH in frontend/src/data/hotCustomers.ts.</summary>
    public const int MaxHotTextLength = 1000;

    public static readonly IReadOnlyList<string> BillingSchedules = ["1 Year", "3 Years"];

    public static IReadOnlyList<string> LocationsFor(string? platform) =>
        platform is not null && PlatformLocations.TryGetValue(platform, out var locations) ? locations : [];

    /// <summary>
    /// Checks the dropdown fields of an account. <paramref name="existing"/> is the saved account,
    /// or null for a new one. Returns field name to message for each problem.
    /// </summary>
    public static Dictionary<string, string[]> Validate(
        Account account,
        Account? existing,
        IReadOnlyCollection<AppUser>? users = null)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(account.Name)) errors[nameof(Account.Name)] = ["Account name is required."];

        if (users is not null)
        {
            // Issue #486: the people fields are users who can be assigned to; these also fill in the ids and names
            Person(errors, users, nameof(Account.SamSupportOwner), "SAM Support Owner", account.SamSupportOwnerUserId, account.SamSupportOwner,
                existing?.SamSupportOwnerUserId, existing?.SamSupportOwner, (id, name) => (account.SamSupportOwnerUserId, account.SamSupportOwner) = (id, name));
            Person(errors, users, nameof(Account.IntelligenceAnalyst), "Analyst Aligned", account.IntelligenceAnalystUserId, account.IntelligenceAnalyst,
                existing?.IntelligenceAnalystUserId, existing?.IntelligenceAnalyst, (id, name) => (account.IntelligenceAnalystUserId, account.IntelligenceAnalyst) = (id, name));
            Person(errors, users, nameof(Account.L3Escalation), "L3 Escalation", account.L3EscalationUserId, account.L3Escalation,
                existing?.L3EscalationUserId, existing?.L3Escalation, (id, name) => (account.L3EscalationUserId, account.L3Escalation) = (id, name));
            Person(errors, users, nameof(Account.ItxmSpecialist), "ITXM Specialist", account.ItxmSpecialistUserId, account.ItxmSpecialist,
                existing?.ItxmSpecialistUserId, existing?.ItxmSpecialist, (id, name) => (account.ItxmSpecialistUserId, account.ItxmSpecialist) = (id, name));
        }

        Check(errors, nameof(Account.Platform), account.Platform, existing?.Platform, Platforms);
        Check(errors, nameof(Account.ManagedServiceType), account.ManagedServiceType, existing?.ManagedServiceType, ManagedServiceTypes);
        // Issue #425: a type only means something on a managed account. Only a new value is refused, so older data still saves.
        if (!account.IsManagedService && !string.IsNullOrEmpty(account.ManagedServiceType) && account.ManagedServiceType != existing?.ManagedServiceType)
        {
            errors[nameof(Account.ManagedServiceType)] = ["Only a managed service account can have a managed service type. Tick Is Managed Service first."];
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

    /// <summary>Issue #136: how a renewal ended up, or Open while it's being worked.</summary>
    public static readonly IReadOnlyList<string> RenewalOutcomes = ["Open", "Renewed", "At risk", "Lost", "Deferred"];

    /// <summary>
    /// Checks a renewal. <paramref name="existing"/> is the saved renewal, or null for a new one; a new one must name
    /// one of <paramref name="accountIds"/> (issue #410: never fall back to another account).
    /// </summary>
    public static Dictionary<string, string[]> ValidateRenewal(AccountRenewal renewal, AccountRenewal? existing, IReadOnlyCollection<string>? accountIds = null)
    {
        var errors = new Dictionary<string, string[]>();
        if (existing is null) CheckAccount(errors, nameof(AccountRenewal.AccountId), renewal.AccountId, accountIds);
        Check(errors, nameof(AccountRenewal.BillingSchedule), renewal.BillingSchedule, existing?.BillingSchedule, BillingSchedules);
        Check(errors, nameof(AccountRenewal.Outcome), renewal.Outcome, null, RenewalOutcomes);
        if (!string.IsNullOrEmpty(renewal.NextActionDue) && !DateOnly.TryParseExact(renewal.NextActionDue, "yyyy-MM-dd", out _))
            errors[nameof(AccountRenewal.NextActionDue)] = ["NextActionDue must be a date (yyyy-MM-dd)."];
        if (renewal.NextAction?.Length > 500)
            errors[nameof(AccountRenewal.NextAction)] = ["NextAction must be 500 characters or fewer."];
        return errors;
    }

    /// <summary>KEEP IN STEP with ConsultancyProject in frontend/src/types.ts.</summary>
    public static readonly IReadOnlyList<string> ConsultancyStatuses = ["New", "In Progress", "Awaiting Sign-Off", "Completed"];

    public static readonly IReadOnlyList<string> ConsultancyWorkTypes = ["Healthcheck", "Implementation", "Migration", "Scoping", "Upgrade"];

    /// <summary>
    /// Issue #410: checks a consultancy project. <paramref name="existing"/> is the saved project, or null for a new
    /// one; a new one must name one of <paramref name="accountIds"/>. An older status or work type sent back unchanged is kept.
    /// </summary>
    public static Dictionary<string, string[]> ValidateProject(ConsultancyProject project, ConsultancyProject? existing, IReadOnlyCollection<string>? accountIds = null,
        IReadOnlyCollection<AppUser>? users = null)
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
        if (users is not null)
        {
            Person(errors, users, nameof(ConsultancyProject.Consultant), "Consultant", project.ConsultantUserId, project.Consultant,
                existing?.ConsultantUserId, existing?.Consultant, (id, name) => (project.ConsultantUserId, project.Consultant) = (id, name));
            Person(errors, users, nameof(ConsultancyProject.OwnerName), "Owner", project.OwnerUserId, project.OwnerName,
                existing?.OwnerUserId, existing?.OwnerName, (id, name) => (project.OwnerUserId, project.OwnerName) = (id, name));
        }
        return errors;
    }

    private static void CheckAccount(Dictionary<string, string[]> errors, string field, string? accountId, IReadOnlyCollection<string>? accountIds)
    {
        if (string.IsNullOrWhiteSpace(accountId)) errors[field] = ["Pick an account."];
        else if (accountIds is not null && !accountIds.Contains(accountId)) errors[field] = ["That account doesn't exist."];
    }

    private static void Check(Dictionary<string, string[]> errors, string field, string? value, string? existingValue, IReadOnlyList<string> allowed)
    {
        if (string.IsNullOrEmpty(value)) return;
        if (allowed.Contains(value, StringComparer.Ordinal)) return;
        if (existingValue is not null && value == existingValue) return; // older value, sent back unchanged
        errors[field] = [$"{field} must be one of: {string.Join(", ", allowed)}."];
    }

    private static void Person(Dictionary<string, string[]> errors, IReadOnlyCollection<AppUser> users, string field, string label,
        string? userId, string? name, string? existingUserId, string? existingName, Action<string?, string> set)
    {
        if (Assignees.Settle(users, label, userId, name, existingUserId, existingName, set) is { } error) errors[field] = [error];
    }

    private static string Describe(string? platform) => string.IsNullOrEmpty(platform) ? "An account with no platform" : platform;
}
