using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

public sealed record CaseJournalEntry(string CaseSysId, string CreatedBy, DateTimeOffset CreatedAt);

/// <summary>A journal writer as ServiceNow knows them: sys_user's user_name, sys_id and email, and their group names.</summary>
public sealed record CaseJournalAuthor(string UserName, string? SysId, string? Email, IReadOnlyList<string> Groups);

public sealed record CaseJournal(IReadOnlyList<CaseJournalEntry> Entries, IReadOnlySet<string> ReadCaseIds, IReadOnlyList<string> IntegrationUsers,
    IReadOnlyList<CaseJournalAuthor> Authors);

/// <summary>Issue #150: reads who wrote ServiceNow case comments and work notes. Never writes to ServiceNow.</summary>
public interface ICaseJournalReader
{
    Task<CaseJournal> ReadAsync(PlatformDbContext db, IReadOnlyCollection<string> caseSysIds, DateTimeOffset since, CancellationToken ct);
}

public sealed class ServiceNowCaseJournalReader(ConnectorSyncWorker worker) : ICaseJournalReader
{
    public Task<CaseJournal> ReadAsync(PlatformDbContext db, IReadOnlyCollection<string> caseSysIds, DateTimeOffset since, CancellationToken ct)
        => worker.ReadServiceNowJournalAsync(db, caseSysIds, since, ct);
}

/// <summary>Issue #150: keeps each open ServiceNow case's last reply from our team; a customer's own comment doesn't count (owner decision, 24 Dec).</summary>
public static class CaseResponses
{
    private const int Chunk = 50;

    /// <summary>
    /// Reads the journals of open ServiceNow cases and stores the newest entry written by our team: not an automated user, not a
    /// contact on the case's account, and either a Sync user (by ServiceNow sys_id or email) or a member of the case's assignment
    /// group. Anyone else counts as the customer.
    /// </summary>
    public static async Task<int> RefreshAsync(PlatformDbContext db, ICaseJournalReader reader, EscalationThresholds thresholds, DateTimeOffset now, CancellationToken ct)
    {
        var cases = (await db.Cases
            .Where(c => c.ArchivedAt == null && c.IsActive && !c.IsVendorCase && c.ServicenowCaseId != null)
            .ToListAsync(ct))
            .Where(c => SharedCase.ActiveFor(c.State, c.IsActive))
            .ToList();
        var syncUsers = await db.Users.AsNoTracking().Where(u => u.ArchivedAt == null).Select(u => new { u.Email, u.ServicenowUserId }).ToListAsync(ct);
        var syncEmails = syncUsers.Select(u => u.Email.Trim()).Where(e => e.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var syncSysIds = syncUsers.Select(u => u.ServicenowUserId?.Trim()).OfType<string>().Where(i => i.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var read = 0;
        foreach (var chunk in cases.Chunk(Chunk))
        {
            // Older entries can't be newer than what is stored
            var since = chunk.Min(c => c.LastHumanResponseAt is { } at && at > c.OpenedAt ? at : c.OpenedAt);
            var journal = await reader.ReadAsync(db, chunk.Select(c => c.ServicenowCaseId!).ToList(), since, ct);
            var automated = new HashSet<string>(thresholds.AutomatedUsers.Concat(journal.IntegrationUsers), StringComparer.OrdinalIgnoreCase);
            var authors = journal.Authors.ToLookup(a => a.UserName.Trim(), StringComparer.OrdinalIgnoreCase);
            var accountIds = chunk.Select(c => c.AccountId).OfType<Guid>().Distinct().ToList();
            var contacts = (await db.Contacts.AsNoTracking().Where(k => k.ArchivedAt == null && accountIds.Contains(k.AccountId))
                    .Select(k => new { k.AccountId, k.Email, k.SnowPortalUsername }).ToListAsync(ct))
                .ToLookup(k => (Guid?)k.AccountId);
            var byCase = chunk.ToDictionary(c => c.ServicenowCaseId!, StringComparer.Ordinal);
            bool OurTeam(CaseJournalEntry e)
            {
                var by = e.CreatedBy.Trim();
                if (automated.Contains(by) || !byCase.TryGetValue(e.CaseSysId, out var c)) return false;
                var who = authors[by].ToList();
                bool Is(string? a, string? b) => !string.IsNullOrWhiteSpace(a) && string.Equals(a.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
                if (contacts[c.AccountId].Any(k => Is(k.SnowPortalUsername, by) || Is(k.Email, by) || who.Any(a => Is(k.Email, a.Email)))) return false;
                return syncEmails.Contains(by)
                    || who.Any(a => syncSysIds.Contains(a.SysId?.Trim() ?? "") || syncEmails.Contains(a.Email?.Trim() ?? "") || a.Groups.Any(g => Is(g, c.AssignmentGroup)));
            }
            var latest = journal.Entries.Where(OurTeam)
                .GroupBy(e => e.CaseSysId)
                .ToDictionary(g => g.Key, g => g.Max(e => e.CreatedAt));
            // A case whose journal couldn't be read keeps what was stored, and its checked time, so nothing is guessed
            foreach (var c in chunk.Where(c => journal.ReadCaseIds.Contains(c.ServicenowCaseId!)))
            {
                if (latest.TryGetValue(c.ServicenowCaseId!, out var at) && (c.LastHumanResponseAt is null || at > c.LastHumanResponseAt)) c.LastHumanResponseAt = at;
                c.HumanResponseCheckedAt = now;
                read++;
            }
        }
        await db.SaveChangesAsync(ct);
        return read;
    }
}
