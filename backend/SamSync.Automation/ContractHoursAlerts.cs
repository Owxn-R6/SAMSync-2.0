using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>The "Contract Hours Running Low" rule's conditions: alert when less than this percent of the period's hours is left.</summary>
public sealed record ContractHoursAlertSettings(int ThresholdPercent = 20);

/// <summary>
/// Issue #552: a built-in rule, off until an admin turns it on, that tells an account's owner (its SAM Support person, as the other
/// owner alerts do; all Leads when it has none) when the hours left in the contract's current period drop below the threshold.
/// Once per period (samsync.contract_hours.alerted_period); a new period starts afresh.
/// </summary>
public static class ContractHoursAlerts
{
    public const string JobKey = "contracts.hours_low";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Unreadable or out of range (1 to 99) means the default 20.</summary>
    public static ContractHoursAlertSettings Parse(string? json)
    {
        try
        {
            var s = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ContractHoursAlertSettings>(json, Json);
            return s is { ThresholdPercent: >= 1 and <= 99 } ? s : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public static async Task<(object Summary, bool PublishedNotification)> RunAsync(string conditionsJson, PlatformDbContext db, IMessageBus bus, DateOnly today, CancellationToken ct)
    {
        var threshold = Parse(conditionsJson).ThresholdPercent;
        var contracts = await (from c in db.ContractHours
                               join a in db.Accounts on c.AccountId equals a.Id
                               where a.ArchivedAt == null && a.RetiredAt == null
                               select new { Contract = c, a.Name }).ToListAsync(ct);
        var accountIds = contracts.Select(x => x.Contract.AccountId).ToList();
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        var owners = (await db.AccountProfiles.AsNoTracking().Where(p => accountIds.Contains(p.AccountId) && p.ArchivedAt == null).ToListAsync(ct))
            .Select(p => (p.AccountId, Owner: Escalations.OwnerOf(p, lookups, users).Id))
            .Where(x => x.Owner is Guid id && users.ContainsKey(id))
            .GroupBy(x => x.AccountId)
            .ToDictionary(g => g.Key, g => g.First().Owner!.Value);

        var low = 0;
        var sent = 0;
        foreach (var x in contracts)
        {
            var c = x.Contract;
            var balance = await ContractHours.BalanceAsync(db, c, today, ct);
            if (today < balance.PeriodStart || balance.RemainingPercent >= threshold) continue;
            low++;
            if (c.AlertedPeriod == balance.PeriodStart) continue;
            c.AlertedPeriod = balance.PeriodStart;
            // Issue #28: publishing saves, so the alert and the note that it was sent are written together
            await bus.PublishAsync("samsync", "samsync.contract.hours_low", new
            {
                recipientUserId = owners.TryGetValue(c.AccountId, out var o) ? o : (Guid?)null,
                recipientRoles = new[] { "Lead" },
                channels = new[] { "in_app" },
                accountId = c.AccountId,
                title = balance.Remaining <= 0 ? $"Contract hours used up: {x.Name}" : $"Contract hours running low: {x.Name}",
                message = $"{x.Name} has {balance.Remaining:0.##} of {balance.Hours:0.##} contracted hours left ({balance.RemainingPercent:0.#}%) in the period ending {balance.PeriodEnd.AddDays(-1):d MMM yyyy}.",
                deepLinkUrl = $"/accounts/{c.AccountId}?tab=consultancy",
            }, ct: ct);
            sent++;
        }
        return (new { threshold, low, sent }, sent > 0);
    }
}
