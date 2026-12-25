using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>An account's contracted hours for the period holding a day: bought, spent (time entries dated in the period) and left.
/// Left goes below zero when the customer has used more than they bought.</summary>
public sealed record ContractHoursBalance(DateOnly PeriodStart, DateOnly PeriodEnd, decimal Hours, decimal Used)
{
    public decimal Remaining => Hours - Used;
    public decimal RemainingPercent => Hours <= 0 ? 0 : Math.Round(Remaining / Hours * 100, 1, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Issue #552: prepaid hours per contract period. Periods are PeriodMonths long from PeriodStart; unused hours don't roll over.
/// Used by the Sync API (the account page) and the "Contract Hours Running Low" rule, so both agree on the balance.
/// </summary>
public static class ContractHours
{
    public static readonly int[] PeriodLengths = [1, 3, 6, 12];

    /// <summary>The period holding <paramref name="day"/>: [start, end). Before the first period begins, the first period.</summary>
    public static (DateOnly Start, DateOnly End) PeriodOf(SamContractHours contract, DateOnly day)
    {
        // Always AddMonths from the first start, so a period starting on the 31st doesn't creep to the 28th
        DateOnly Start(int k) => contract.PeriodStart.AddMonths(k * contract.PeriodMonths);
        var n = day <= contract.PeriodStart ? 0 : ((day.Year - contract.PeriodStart.Year) * 12 + day.Month - contract.PeriodStart.Month) / contract.PeriodMonths;
        while (n > 0 && Start(n) > day) n--;
        return (Start(n), Start(n + 1));
    }

    public static async Task<ContractHoursBalance> BalanceAsync(PlatformDbContext db, SamContractHours contract, DateOnly day, CancellationToken ct)
    {
        var (start, end) = PeriodOf(contract, day);
        var used = await db.TimeEntries.AsNoTracking()
            .Where(t => t.AccountId == contract.AccountId && t.ArchivedAt == null && t.EntryDate >= start && t.EntryDate < end)
            .SumAsync(t => (decimal?)t.Hours, ct) ?? 0;
        return new(start, end, contract.HoursPerPeriod, used);
    }
}
