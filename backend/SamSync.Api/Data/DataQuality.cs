using SamSync.Api.Models;

namespace SamSync.Api.Data;

/// <summary>Issue #177: one record that fails a check. Link is the SAMSync page where it can be fixed.</summary>
public sealed record DataQualityItem(string Id, string Name, string Link);

public sealed record DataQualityCheck(string Key, string Label, IReadOnlyList<DataQualityItem> Items)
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
        DateOnly.FromDateTime(DateTime.UtcNow),
        await repo.GetActivitiesAsync(null, null, ct));

    public static DataQualityReport Run(
        IReadOnlyList<Account> accounts,
        IReadOnlyList<AccountRenewal> renewals,
        IReadOnlyList<AccountContact> contacts,
        IReadOnlyList<SupportCase> cases,
        IReadOnlyList<ServiceNowAccountMapping> mappings,
        DateOnly today,
        IReadOnlyList<AccountActivity>? activities = null)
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

        static DataQualityItem OfAccount(Account a) => new(a.Id, a.Name, $"/accounts/{a.Id}");
        DataQualityItem OfRenewal(AccountRenewal r) =>
            new(r.Id, $"{activeById[r.AccountId].Name}: {r.StartDate} to {r.EndDate}", $"/accounts/{r.AccountId}?tab=renewals");
        DataQualityItem OfContact(AccountContact c) =>
            new(c.Id, $"{c.FullName} ({activeById[c.AccountId].Name})", $"/accounts/{c.AccountId}");
        DataQualityCheck Accounts(string key, string label, Func<Account, bool> fails) =>
            new(key, label, active.Where(fails).Select(OfAccount).ToList());
        // Issue #486: a name typed before people were picked from the users, that matched nobody (db/098)
        static bool NotAUser(string? name, string? userId) => !string.IsNullOrWhiteSpace(name) && string.IsNullOrEmpty(userId);

        return new DataQualityReport(
        [
            Accounts("no-support-owner", "Accounts with no SAM Support Owner", a => string.IsNullOrWhiteSpace(a.SamSupportOwner)),
            Accounts("no-account-manager", "Accounts with no account manager", a => string.IsNullOrWhiteSpace(a.AccountManager)),
            Accounts("no-main-contact", "Accounts with no Main contact", a => !withMain.Contains(a.Id)),
            Accounts("no-renewal", "Accounts with no renewal", a => !latestEnd.ContainsKey(a.Id)),
            Accounts("renewal-ended", "Accounts whose latest renewal has ended",
                a => latestEnd.TryGetValue(a.Id, out var end) && string.CompareOrdinal(end, todayText) < 0),
            new("renewal-no-products", "Renewals with no applicable products",
                activeRenewals.Where(r => r.ApplicableProductIds.Count == 0).Select(OfRenewal).ToList()),
            new("contact-no-email", "Contacts with no email",
                activeContacts.Where(c => string.IsNullOrWhiteSpace(c.Email)).Select(OfContact).ToList()),
            new("contact-duplicate-email", "Contacts sharing an email on the same account",
                activeContacts.Where(c => !string.IsNullOrWhiteSpace(c.Email))
                    .GroupBy(c => (c.AccountId, Email: c.Email.Trim().ToLowerInvariant()))
                    .Where(g => g.Count() > 1)
                    .SelectMany(g => g.Select(OfContact)).ToList()),
            new("duplicate-accounts", "Possible duplicate accounts",
                active.GroupBy(a => NameKey(a.Name))
                    .Where(g => g.Key.Length > 0 && g.Count() > 1)
                    .SelectMany(g => g.Select(OfAccount)).ToList()),
            new("mapping-pending", "ServiceNow accounts waiting to be mapped",
                mappings.Where(m => m.Status == "Pending")
                    .Select(m => new DataQualityItem(m.Id, m.ServiceNowAccountName, "/mappings")).ToList()),
            Accounts("person-not-a-user", "Accounts naming someone who isn't a Sync user",
                a => NotAUser(a.SamSupportOwner, a.SamSupportOwnerUserId) || NotAUser(a.IntelligenceAnalyst, a.IntelligenceAnalystUserId)
                    || NotAUser(a.L3Escalation, a.L3EscalationUserId) || NotAUser(a.ItxmSpecialist, a.ItxmSpecialistUserId)),
            new("follow-up-owner-not-a-user", "Follow-ups owned by someone who isn't a Sync user",
                (activities ?? []).Where(x => activeById.ContainsKey(x.AccountId) && !x.FollowUpDone && NotAUser(x.FollowUpOwner, x.FollowUpOwnerUserId))
                    .Select(x => new DataQualityItem(x.Id, $"{x.FollowUpOwner} ({activeById[x.AccountId].Name})", $"/accounts/{x.AccountId}")).ToList()),
            new("retired-active-case", "Active cases on a retired account",
                cases.Where(c => c.IsActive && retired.Contains(c.AccountId))
                    .Select(c => new DataQualityItem(c.Id, $"{c.CaseNumber} ({c.AccountName})", $"/cases/{c.Id}")).ToList()),
        ]);
    }

    /// <summary>The name in lower case without a trailing Ltd, Limited, PLC and so on.</summary>
    private static string NameKey(string name)
    {
        var words = name.ToLowerInvariant().Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && CompanySuffixes.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return string.Join(' ', words);
    }
}
