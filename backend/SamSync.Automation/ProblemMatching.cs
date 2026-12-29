using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>
/// Issue #682: keeps the case embeddings that meaning-based problem matching compares
/// (<see cref="ProblemSuggestions.RefreshAsync"/> does the comparing). Stores vectors by case ID, never the text.
/// </summary>
public sealed class ProblemMatching(AiService ai, ILogger<ProblemMatching>? logger = null)
{
    private const int Batch = 100;

    /// <summary>Embeds the cases that are new or changed. Returns how many.</summary>
    public async Task<int> UpdateVectorsAsync(SamSyncDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        // A case that is archived or anonymised loses its vector, whether matching is on or off
        var gone = await db.CaseVectors
            .Where(v => db.Cases.Any(c => c.Id == v.CaseId && (c.ArchivedAt != null || c.AnonymisedAt != null)))
            .ToListAsync(ct);
        if (gone.Count > 0)
        {
            db.CaseVectors.RemoveRange(gone);
            await db.SaveChangesAsync(ct);
        }

        if (!await AiMatching.IsOnAsync(db, ct) || await ai.EmbeddingDeploymentAsync(ct) is not { } deployment) return 0;

        var cases = (await ProblemSuggestions.OpenCasesAsync(db, now, ct))
            .Concat((await ProblemSuggestions.KnownProblemsAsync(db, ct)).SelectMany(p => p.Cases))
            .DistinctBy(c => c.Id).ToList();
        var ids = cases.Select(c => c.Id).ToList();
        var summaries = await db.CaseSummaries.AsNoTracking().Where(s => ids.Contains(s.CaseId) && s.SummaryJson != null)
            .ToDictionaryAsync(s => s.CaseId, s => s.SummaryJson!, ct);
        var vectors = await db.CaseVectors.Where(v => ids.Contains(v.CaseId)).ToDictionaryAsync(v => v.CaseId, ct);

        var stale = cases
            .Select(c => (c.Id, Text: Text(c, summaries.GetValueOrDefault(c.Id))))
            .Select(x => (x.Id, x.Text, Hash: CaseText.Hash($"{deployment}\n{x.Text}")))
            .Where(x => !vectors.TryGetValue(x.Id, out var v) || v.TextHash != x.Hash)
            .ToList();

        var done = 0;
        foreach (var batch in stale.Chunk(Batch))
        {
            var made = await ai.EmbedAsync(db, batch.Select(x => x.Text).ToList(), ct);
            if (made is null) break; // today's spend limit
            for (var i = 0; i < batch.Length; i++)
            {
                if (!vectors.TryGetValue(batch[i].Id, out var row)) db.CaseVectors.Add(row = new SamCaseVector { CaseId = batch[i].Id });
                row.Model = deployment;
                row.TextHash = batch[i].Hash;
                row.Vector = made[i];
                row.CreatedAt = now;
            }
            await db.SaveChangesAsync(ct);
            done += batch.Length;
        }
        logger?.LogInformation("Embedded {Count} case(s) for problem matching.", done);
        return done;
    }

    /// <summary>The short description, the description without sign-offs, and the summary's key facts.</summary>
    private static string Text(ProblemSuggestions.CaseRow c, string? summaryJson)
    {
        var description = CaseText.Clean(c.Description, cut: true);
        var facts = "";
        if (summaryJson is not null)
        {
            using var doc = JsonDocument.Parse(summaryJson);
            if (doc.RootElement.TryGetProperty("key_facts", out var f) && f.ValueKind == JsonValueKind.Array)
                facts = string.Join("\n", f.EnumerateArray().Select(x => x.ToString()));
        }
        return $"{CaseText.Clean(c.ShortDescription, cut: false)}\n{(description.Length > 3_000 ? description[..3_000] : description)}\n{facts}".Trim();
    }
}
