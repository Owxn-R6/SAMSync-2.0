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
        };

    public static readonly IReadOnlyList<string> ManagedServiceTypes = ["QBR", "Tier 1", "Tier 2"];

    public static readonly IReadOnlyList<string> HotLevels = ["Green", "Orange", "Red"];

    public static readonly IReadOnlyList<string> BillingSchedules = ["1 Year", "3 Years"];

    public static IReadOnlyList<string> LocationsFor(string? platform) =>
        platform is not null && PlatformLocations.TryGetValue(platform, out var locations) ? locations : [];

    /// <summary>
    /// Checks the dropdown fields of an account. <paramref name="existing"/> is the saved account,
    /// or null for a new one. Returns field name to message for each problem.
    /// </summary>
    public static Dictionary<string, string[]> Validate(Account account, Account? existing)
    {
        var errors = new Dictionary<string, string[]>();

        Check(errors, nameof(Account.Platform), account.Platform, existing?.Platform, Platforms);
        Check(errors, nameof(Account.ManagedServiceType), account.ManagedServiceType, existing?.ManagedServiceType, ManagedServiceTypes);
        Check(errors, nameof(Account.HotEscalationLevel), account.HotEscalationLevel, existing?.HotEscalationLevel, HotLevels);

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

    /// <summary>Checks a renewal's billing schedule. <paramref name="existing"/> is the saved value, or null.</summary>
    public static Dictionary<string, string[]> ValidateRenewal(AccountRenewal renewal, AccountRenewal? existing)
    {
        var errors = new Dictionary<string, string[]>();
        Check(errors, nameof(AccountRenewal.BillingSchedule), renewal.BillingSchedule, existing?.BillingSchedule, BillingSchedules);
        return errors;
    }

    private static void Check(Dictionary<string, string[]> errors, string field, string? value, string? existingValue, IReadOnlyList<string> allowed)
    {
        if (string.IsNullOrEmpty(value)) return;
        if (allowed.Contains(value, StringComparer.Ordinal)) return;
        if (existingValue is not null && value == existingValue) return; // older value, sent back unchanged
        errors[field] = [$"{field} must be one of: {string.Join(", ", allowed)}."];
    }

    private static string Describe(string? platform) => string.IsNullOrEmpty(platform) ? "An account with no platform" : platform;
}
