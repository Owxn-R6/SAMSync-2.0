using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

public sealed record CaseJournalEntry(string CaseSysId, string CreatedBy, DateTimeOffset CreatedAt);

public sealed record CaseJournal(IReadOnlyList<CaseJournalEntry> Entries, IReadOnlySet<string> ReadCaseIds, IReadOnlyList<string> IntegrationUsers);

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

/// <summary>Issue #150: keeps each open ServiceNow case's last response by a person (owner decision, 24 Dec).</summary>
public static class CaseResponses
{
    private const int Chunk = 50;

    /// <summary>Reads the journals of open ServiceNow cases and stores the newest entry not written by an automated user.</summary>
    public static async Task<int> RefreshAsync(PlatformDbContext db, ICaseJournalReader reader, EscalationThresholds thresholds, DateTimeOffset now, CancellationToken ct)
    {
        var cases = (await db.Cases
            .Where(c => c.ArchivedAt == null && c.IsActive && !c.IsVendorCase && c.ServicenowCaseId != null)
            .ToListAsync(ct))
            .Where(c => SharedCase.ActiveFor(c.State, c.IsActive))
            .ToList();
        var read = 0;
        foreach (var chunk in cases.Chunk(Chunk))
        {
            // Older entries can't be newer than what is stored
            var since = chunk.Min(c => c.LastHumanResponseAt is { } at && at > c.OpenedAt ? at : c.OpenedAt);
            var journal = await reader.ReadAsync(db, chunk.Select(c => c.ServicenowCaseId!).ToList(), since, ct);
            var automated = new HashSet<string>(thresholds.AutomatedUsers.Concat(journal.IntegrationUsers), StringComparer.OrdinalIgnoreCase);
            var latest = journal.Entries.Where(e => !automated.Contains(e.CreatedBy.Trim()))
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
