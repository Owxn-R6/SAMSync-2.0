using SamSyncOrbit.SharedData;
using SamSync.Api.Models;

namespace SamSync.Api.Data;

/// <summary>Issue #177: one record that fails a check. Link is the SAMSync page where it can be fixed.</summary>
public sealed record DataQualityItem(string Id, string Name, string Link);

/// <param name="Fix">One line on how to fix a record in this check.</param>
public sealed record DataQualityCheck(string Key, string Label, string Fix, IReadOnlyList<DataQualityItem> Items)
{
    public int Count => Items.Count;
}

public sealed record DataQualityReport(IReadOnlyList<DataQualityCheck> Checks)
{
    public int Total => Checks.Sum(c => c.Count);
}

/// <summary>
/// The data quality checks, worked out from what either repository returns. Retired accounts are left out
/// of everything except the check for their still-active cases.
/// </summary>
public static class DataQuality
{
    private static readonly string[] CompanySuffixes = ["ltd", "limited", "plc", "llp", "inc"];

    public static async Task<DataQualityReport> ReadAsync(ISamSyncRepository repo, CancellationToken ct) => Run(
        await repo.GetAccountsAsync(ct),
        await repo.GetRenewalsAsync(null, ct),
        await repo.GetContactsAsync(ct),
        await repo.GetCasesAsync(ct: ct),
        await repo.GetMappingsAsync(ct),
        LondonClock.Today(),
        await repo.GetActivitiesAsync(null, null, ct),
        await repo.GetAccountProductsAsync(ct));

    public static DataQualityReport Run(
        IReadOnlyList<Account> accounts,
        IReadOnlyList<AccountRenewal> renewals,
        IReadOnlyList<AccountContact> contacts,
        IReadOnlyList<SupportCase> cases,
        IReadOnlyList<ServiceNowAccountMapping> mappings,
        DateOnly today,
        IReadOnlyList<AccountActivity>? activities = null,
        IReadOnlyList<AccountProduct>? products = null)
    {
        var active = accounts.Where(a => !a.IsRetired).ToList();
        var activeById = active.ToDictionary(a => a.Id);
        var retired = accounts.Where(a => a.IsRetired).Select(a => a.Id).ToHashSet();
        var activeRenewals = renewals.Where(r => activeById.ContainsKey(r.AccountId)).ToList();
        var activeContacts = contacts.Where(c => activeById.ContainsKey(c.AccountId)).ToList();
        var withMain = activeContacts.Where(c => c.ContactRole == ContactRoles.Main).Select(c => c.AccountId).ToHashSet();
        // End dates are yyyy-MM-dd, so text order is date order.
        var latestEnd = activeRenewals.GroupBy(r => r.AccountId).ToDictionary(g => g.Key, g => g.Max(r => r.EndDate)!);
        var todayText = today.ToString("yyyy-MM-dd");
        var onRenewal = renewals.SelectMany(r => r.ApplicableProductIds).ToHashSet();

        static DataQualityItem OfAccount(Account a) => new(a.Id, a.Name, $"/accounts/{a.Id}");
        DataQualityItem OfRenewal(AccountRenewal r) =>
            new(r.Id, $"{activeById[r.AccountId].Name}: {r.StartDate} to {r.EndDate}", $"/accounts/{r.AccountId}?tab=renewals");
        DataQualityItem OfContact(AccountContact c) =>
            new(c.Id, $"{c.FullName} ({activeById[c.AccountId].Name})", $"/accounts/{c.AccountId}");
        DataQualityCheck Accounts(string key, string label, string fix, Func<Account, bool> fails) =>
            new(key, label, fix, active.Where(fails).Select(OfAccount).ToList());
        // Issue #486: a name typed before people were picked from the users, that matched nobody (db/098)
        static bool NotAUser(string? name, string? userId) => !string.IsNullOrWhiteSpace(name) && string.IsNullOrEmpty(userId);

        return new DataQualityReport(
        [
            Accounts("no-support-owner", "Customers with no SAM Support Owner", "Open the customer and pick a SAM Support Owner.", a => string.IsNullOrWhiteSpace(a.SamSupportOwner)),
            Accounts("no-account-manager", "Accounts with no account manager", "Open the customer and set the account manager.", a => string.IsNullOrWhiteSpace(a.AccountManager)),
            Accounts("no-main-contact", "Customers with no Main contact", "Open the customer and make one contact the Main contact.", a => !withMain.Contains(a.Id)),
            Accounts("no-renewal", "Customers with no renewal", "Open the customer and add its renewal.", a => !latestEnd.ContainsKey(a.Id)),
            Accounts("renewal-ended", "Customers whose latest renewal has ended",
                "Add the new renewal, or retire the customer if the customer has left.",
                a => latestEnd.TryGetValue(a.Id, out var end) && string.CompareOrdinal(end, todayText) < 0),
            new("managed-no-renewal", "Managed service with no renewal",
                "Open the customer's renewal and tick SAM Intelligence, or end the product if they no longer take it.",
                (products ?? []).Where(p => p.ProductName == ProductCatalog.SamIntelligence && p.EndedAt is null
                        && !onRenewal.Contains(p.Id) && activeById.ContainsKey(p.AccountId))
                    .Select(p => new DataQualityItem(p.Id, activeById[p.AccountId].Name, $"/accounts/{p.AccountId}?tab=products")).ToList()),
            new("renewal-no-products", "Renewals with no applicable products", "Open the renewal and tick the products it covers.",
                activeRenewals.Where(r => r.ApplicableProductIds.Count == 0).Select(OfRenewal).ToList()),
            // Issue #177: only renewals with a split recorded; a renewal with none shows its total on the account page.
            new("allocation-mismatch", "Renewals whose licence allocations don't add up to the licence count",
                "Open the renewal and make the products' licences add up to its licence count.",
                activeRenewals.Where(r => r.ProductAllocations.Count > 0 && r.ProductAllocations.Sum(x => x.LicenseCount) != r.LicenseCount)
                    .Select(OfRenewal).ToList()),
            new("contact-no-email", "Contacts with no email", "Open the customer and add the contact's email.",
                activeContacts.Where(c => string.IsNullOrWhiteSpace(c.Email)).Select(OfContact).ToList()),
            new("contact-duplicate-email", "Contacts sharing an email at the same customer",
                "Open the customer and remove or correct the repeated contact.",
                activeContacts.Where(c => !string.IsNullOrWhiteSpace(c.Email))
                    .GroupBy(c => (c.AccountId, Email: c.Email.Trim().ToLowerInvariant()))
                    .Where(g => g.Count() > 1)
                    .SelectMany(g => g.Select(OfContact)).ToList()),
            new("duplicate-accounts", "Possible duplicate customers", "Check whether they are the same customer; if so, retire the spare.",
                active.GroupBy(a => NameKey(a.Name))
                    .Where(g => g.Key.Length > 0 && g.Count() > 1)
                    .SelectMany(g => g.Select(OfAccount)).ToList()),
            new("mapping-pending", "ServiceNow accounts waiting to be mapped", "Map each one to its Sync customer, or ignore it.",
                mappings.Where(m => m.Status == "Pending")
                    .Select(m => new DataQualityItem(m.Id, m.ServiceNowAccountName, "/mappings")).ToList()),
            Accounts("person-not-a-user", "Customers naming someone who isn't a Sync user",
                "Open the customer and pick the person from the Sync users.",
                a => NotAUser(a.SamSupportOwner, a.SamSupportOwnerUserId) || NotAUser(a.IntelligenceAnalyst, a.IntelligenceAnalystUserId)
                    || NotAUser(a.L3Escalation, a.L3EscalationUserId)),
            new("follow-up-owner-not-a-user", "Follow-ups owned by someone who isn't a Sync user",
                "Open the follow-up and pick its owner from the Sync users.",
                (activities ?? []).Where(x => activeById.ContainsKey(x.AccountId) && !x.FollowUpDone && NotAUser(x.FollowUpOwner, x.FollowUpOwnerUserId))
                    .Select(x => new DataQualityItem(x.Id, $"{x.FollowUpOwner} ({activeById[x.AccountId].Name})", $"/accounts/{x.AccountId}")).ToList()),
            new("retired-active-case", "Active cases on a retired customer", "Close the case, or un-retire the customer if they are still with us.",
                cases.Where(c => c.IsActive && retired.Contains(c.AccountId))
                    .Select(c => new DataQualityItem(c.Id, $"{c.CaseNumber} ({c.AccountName})", $"/cases/{c.Id}")).ToList()),
        ]);
    }

    /// <summary>The name's letters and digits in lower case, without a leading The or a trailing Ltd, Limited, PLC and so on: Eco-Online is EcoOnline.</summary>
    private static string NameKey(string name)
    {
        var words = name.ToLowerInvariant().Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && CompanySuffixes.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        if (words.Count > 1 && words[0] == "the") words.RemoveAt(0);
        return string.Concat(string.Concat(words).Where(char.IsLetterOrDigit));
    }
}
