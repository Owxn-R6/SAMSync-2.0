using Microsoft.EntityFrameworkCore;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #488: the dropdown lists admins can change, kept as rows of samsync.lookup_catalog (reference data, so the
/// live rows are copied to the demo database). Retired rows stay on the records that use them but aren't offered.
/// </summary>
public static class OptionLists
{
    public const string BillingSchedule = "BillingSchedule";
    public const string ActivityType = "ActivityType";

    /// <summary>The lists, their names in the admin console, and the values db/092 starts them with.</summary>
    public static readonly IReadOnlyList<(string Category, string Label, string[] Seed)> All =
    [
        (BillingSchedule, "Billing schedule", ["1 Year", "3 Years"]),
        (ActivityType, "Customer activity type", ["Call", "Meeting", "Email", "QBR", "Workshop", "Site visit", "Other"]),
    ];

    public static bool IsList(string? category) => All.Any(l => l.Category == category);

    /// <summary>The starting values, for the in-memory store and for a database db/092 hasn't reached yet.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Seeded { get; } =
        All.ToDictionary(l => l.Category, l => (IReadOnlyList<string>)l.Seed);

    /// <summary>Case and spacing don't make a different value.</summary>
    public static string Tidy(string value) => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));


    /// <summary>The values offered now, in the admins' order, for every list.</summary>
    public static async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> OfferedAsync(SamSyncDbContext db, CancellationToken ct = default)
    {
        var categories = All.Select(l => l.Category).ToList();
        var rows = await db.LookupCatalog.AsNoTracking()
            .Where(l => categories.Contains(l.Category))
            .OrderBy(l => l.SortOrder).ThenBy(l => l.DisplayName)
            .Select(l => new { l.Category, l.DisplayName, l.IsActive })
            .ToListAsync(ct);
        // A list with no rows at all is one db/092 hasn't seeded yet, not one an admin emptied
        return All.ToDictionary(l => l.Category, l => rows.Any(r => r.Category == l.Category)
            ? (IReadOnlyList<string>)rows.Where(r => r.Category == l.Category && r.IsActive).Select(r => r.DisplayName).ToList()
            : l.Seed);
    }

    /// <summary>
    /// A rename corrects the value, so the records holding the old spelling take the new one. Saves; returns how many
    /// records changed. Run against each database (live and demo), since records are customer data.
    /// </summary>
    public static async Task<int> RenameOnRecordsAsync(SamSyncDbContext db, string category, string from, string to, CancellationToken ct = default)
    {
        var changed = 0;
        switch (category)
        {
            case BillingSchedule:
                foreach (var a in await db.Accounts.Where(a => a.BillingSchedule == from).ToListAsync(ct)) { a.BillingSchedule = to; changed++; }
                foreach (var r in await db.AccountRenewals.Where(r => r.BillingSchedule == from).ToListAsync(ct)) { r.BillingSchedule = to; changed++; }
                break;
            case ActivityType:
                foreach (var a in await db.AccountActivities.Where(a => a.ActivityType == from).ToListAsync(ct)) { a.ActivityType = to; changed++; }
                break;
        }
        await db.SaveChangesAsync(ct);
        return changed;
    }
}
