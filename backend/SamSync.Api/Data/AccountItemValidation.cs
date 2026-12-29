using System.Globalization;
using SamSync.Api.Models;

namespace SamSync.Api.Data;

/// <summary>Checks contacts and account products sent from the account page before they are saved.</summary>
public static class AccountItemValidation
{
    /// <summary>Same values as the ck_contacts_permission constraint on shared.contacts.</summary>
    public static readonly IReadOnlyList<string> Permissions =
        ["Viewer", "Viewer with reports", "User", "Administrator", "System Administrator", "Licensing Administrator"];

    /// <summary>Contacts inactive this long are flagged on healthchecks.</summary>
    public const int InactiveDaysForHealthcheckFlag = 90;

    public const string Champion = "Champion";
    public const string DecisionMaker = "Decision maker";

    /// <summary>KEEP IN STEP with STAKEHOLDER_ROLES and INFLUENCE_LEVELS in frontend/src/data/stakeholders.ts and the checks in db/046.</summary>
    public static readonly IReadOnlyList<string> StakeholderRoles =
        [Champion, DecisionMaker, "Technical lead", "Influencer", "User", "Finance", "Detractor"];
    public static readonly IReadOnlyList<string> InfluenceLevels = ["High", "Medium", "Low"];

    private const int MaxNameLength = 200;
    private const int MaxTextLength = 2000;

    /// <summary>The allowed spelling of a permission typed with different case or spacing, or null. db/162 does the same to saved rows.</summary>
    public static string? CanonicalPermission(string? value)
    {
        static string Key(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
        return value is null ? null : Permissions.FirstOrDefault(p => string.Equals(Key(p), Key(value), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary><paramref name="savedPermission"/> is the value already saved, which is kept even if it isn't on the list
    /// (issue #726: ServiceNow sync saves none). Normalises the contact's permission.</summary>
    public static string? ValidateContact(AccountContact contact, string? savedPermission = null)
    {
        var name = contact.FullName?.Trim() ?? string.Empty;
        if (name.Length == 0) return "Full name is required.";
        if (name.Length > MaxNameLength) return $"Full name must be {MaxNameLength} characters or fewer.";
        if (string.IsNullOrWhiteSpace(contact.AccountId)) return "Customer is required.";
        if (CanonicalPermission(contact.AccountPermission) is { } permission) contact.AccountPermission = permission;
        else if (savedPermission is null || contact.AccountPermission != savedPermission) return $"Customer permission must be one of: {string.Join(", ", Permissions)}.";
        if (!string.IsNullOrEmpty(contact.StakeholderRole) && !StakeholderRoles.Contains(contact.StakeholderRole))
            return $"Stakeholder role must be one of: {string.Join(", ", StakeholderRoles)}.";
        if (!string.IsNullOrEmpty(contact.Influence) && !InfluenceLevels.Contains(contact.Influence))
            return $"Influence must be one of: {string.Join(", ", InfluenceLevels)}.";
        if ((contact.Email?.Length ?? 0) > 320) return "Email must be 320 characters or fewer.";
        if (!string.IsNullOrWhiteSpace(contact.Email) && !contact.Email.Contains('@')) return "Email must be a valid address.";
        if (!IsBlankOrDate(contact.InviteDate)) return "Invite date must be a date (yyyy-MM-dd).";
        if (!IsBlankOrDate(contact.LastActivityDate)) return "Last activity date must be a date (yyyy-MM-dd).";
        string?[] texts = [contact.ApplicationUsername, contact.ApplicationRole, contact.ServiceNowId];
        if (texts.Any(t => (t?.Length ?? 0) > MaxNameLength)) return $"Text fields must be {MaxNameLength} characters or fewer.";
        return null;
    }

    public static string? ValidateProduct(AccountProduct product)
    {
        var name = product.ProductName?.Trim() ?? string.Empty;
        if (name.Length == 0) return "Product name is required.";
        if (name.Length > MaxNameLength) return $"Product name must be {MaxNameLength} characters or fewer.";
        if (string.IsNullOrWhiteSpace(product.AccountId)) return "Customer is required.";
        string?[] shortTexts = [product.ProductSet, product.ProductVendor, product.OrderReference, product.Schedule];
        if (shortTexts.Any(t => (t?.Length ?? 0) > MaxNameLength)) return $"Text fields must be {MaxNameLength} characters or fewer.";
        if ((product.TestingNote?.Length ?? 0) > MaxTextLength) return $"Testing note must be {MaxTextLength} characters or fewer.";
        return null;
    }

    /// <summary>A renewal's product links and allocations. <paramref name="allowedProductIds"/> is the account's products
    /// plus any already linked to the renewal.</summary>
    public static string? ValidateRenewalProducts(AccountRenewal renewal, IReadOnlySet<string> allowedProductIds)
    {
        var ids = renewal.ApplicableProductIds;
        if (!ids.All(allowedProductIds.Contains)) return "Applicable products must be products of this customer.";
        var allocations = renewal.ProductAllocations;
        if (allocations.Any(a => a is null || !ids.Contains(a.ProductId))) return "Allocations must be for applicable products.";
        if (allocations.DistinctBy(a => a.ProductId).Count() != allocations.Count) return "Each product can only have one allocation.";
        if (allocations.Any(a => a.LicenseCount < 0)) return "Allocated licences can't be negative.";
        return null;
    }

    /// <summary>
    /// <paramref name="types"/> are the activity types offered now (issue #488: admins edit the list); a type the
    /// activity already had is kept even once it's retired.
    /// </summary>
    public static string? ValidateActivity(AccountActivity activity, DateTimeOffset now, IReadOnlyList<string>? types = null, string? existingType = null)
    {
        types ??= SamSyncOrbit.SharedData.OptionLists.Seeded[SamSyncOrbit.SharedData.OptionLists.ActivityType];
        if (string.IsNullOrWhiteSpace(activity.AccountId)) return "Customer is required.";
        if (!types.Contains(activity.Type) && activity.Type != existingType) return $"Type must be one of: {string.Join(", ", types)}.";
        var date = ParseDate(activity.Date);
        if (date is null) return "Date must be a date (yyyy-MM-dd).";
        // A day's grace for people ahead of UTC. A future date would count as a touch that hasn't happened.
        if (date > now.AddDays(1)) return "Date can't be in the future. Use the follow-up date for what comes next.";
        if (string.IsNullOrWhiteSpace(activity.Summary)) return "Summary is required.";
        if (activity.Summary.Length > MaxTextLength || (activity.Outcome?.Length ?? 0) > MaxTextLength
            || (activity.Attendees?.Length ?? 0) > MaxTextLength) return $"Text must be {MaxTextLength} characters or fewer.";
        if (!IsBlankOrDate(activity.FollowUpDate)) return "Follow-up date must be a date (yyyy-MM-dd).";
        if ((activity.FollowUpOwner?.Length ?? 0) > MaxNameLength) return $"Follow-up owner must be {MaxNameLength} characters or fewer.";
        return null;
    }

    public static DateTimeOffset? ParseDate(string? value)
        => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
            : null;

    public static bool IsFlagged(DateTimeOffset? lastActive, DateTimeOffset now)
        => lastActive is not null && lastActive <= now.AddDays(-InactiveDaysForHealthcheckFlag);

    private static bool IsBlankOrDate(string? value) => string.IsNullOrWhiteSpace(value) || ParseDate(value) is not null;
}
