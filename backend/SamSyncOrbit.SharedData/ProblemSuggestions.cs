using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <summary>
/// Issue #485: simple rules that spot open cases across two or more customers that may be one problem (AI later, #141).
/// A case counts when it is open, not a vendor case, has a customer, was opened in the last <see cref="WindowDays"/>
/// days and isn't linked to a problem yet. A group is suggested when its cases span 2+ customers and:
///   - Similar text: their short descriptions share most of their words (token overlap, see <see cref="Similar"/>);
///   - Same category: the same support category and subcategory (not "Other");
///   - Same error: the same error code or exception name in the short description or description.
/// Worked out in code, so it needs no database extension (pg_trgm isn't on every server).
/// </summary>
public static partial class ProblemSuggestions
{
    public const string JobKey = "problems.suggest";
    public const int WindowDays = 30;
    public const string SimilarText = "Similar text";
    public const string SameCategory = "Same category";
    public const string SameError = "Same error";

    public sealed record CaseRow(Guid Id, Guid AccountId, string? ShortDescription, string? Description, string? Category, string? Subcategory);

    public sealed record Candidate(string Rule, string Label, IReadOnlyList<Guid> CaseIds)
    {
        /// <summary>The rule, the group and its cases: a new case joining a dismissed group makes a new suggestion.</summary>
        public string Signature => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{Rule}|{Label}|{string.Join(",", CaseIds.Order())}"))).ToLowerInvariant();
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "not", "are", "was", "but", "from", "this", "that", "has", "have", "can", "cannot",
        "our", "you", "your", "all", "any", "after", "when", "into", "out", "been", "being", "does", "doesnt", "dont",
        "isnt", "wont", "please", "help", "issue", "problem", "case", "customer", "request", "need", "still",
    };

    /// <summary>The words that carry meaning: lower case, 3+ letters, no stop words or bare numbers.</summary>
    public static HashSet<string> Tokens(string? text)
    {
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in WordPattern().Matches((text ?? "").ToLowerInvariant().Replace("'", "")))
        {
            var w = m.Value;
            if (w.Length >= 3 && !StopWords.Contains(w) && !w.All(char.IsAsciiDigit)) tokens.Add(w);
        }
        return tokens;
    }

    /// <summary>Two short descriptions are similar when they share 2+ words and at least half of all their words (Jaccard).</summary>
    public static bool Similar(IReadOnlySet<string> a, IReadOnlySet<string> b)
    {
        var shared = a.Count(b.Contains);
        return shared >= 2 && shared * 2 >= a.Count + b.Count - shared;
    }

    /// <summary>Error codes and exception names in the text, written one way: "0x80070005", "error 401", "ORA-12154", "TimeoutException".</summary>
    public static HashSet<string> Errors(string? text)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return found;
        foreach (Match m in HexPattern().Matches(text)) found.Add(m.Value.ToLowerInvariant());
        foreach (Match m in CodePattern().Matches(text)) found.Add(m.Value.ToUpperInvariant());
        foreach (Match m in ExceptionPattern().Matches(text)) found.Add(m.Value);
        foreach (Match m in NumberedErrorPattern().Matches(text)) found.Add($"error {m.Groups[1].Value}");
        return found;
    }

    public static IReadOnlyList<Candidate> Find(IReadOnlyList<CaseRow> cases)
    {
        var result = new List<Candidate>();
        var accountOf = cases.ToDictionary(c => c.Id, c => c.AccountId);
        void AddIfSpread(string rule, string label, IEnumerable<Guid> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Select(id => accountOf[id]).Distinct().Count() >= 2) result.Add(new Candidate(rule, label, list));
        }

        foreach (var g in cases.Where(c => !string.IsNullOrWhiteSpace(c.Category) && c.Category != "Other")
                     .GroupBy(c => string.IsNullOrWhiteSpace(c.Subcategory) ? c.Category!.Trim() : $"{c.Category!.Trim()}{CaseCategories.Separator}{c.Subcategory.Trim()}"))
            AddIfSpread(SameCategory, g.Key, g.Select(c => c.Id));

        foreach (var g in cases.SelectMany(c => Errors($"{c.ShortDescription}\n{c.Description}").Select(e => (e, c.Id))).GroupBy(x => x.e))
            AddIfSpread(SameError, g.Key, g.Select(x => x.Id));

        // Clusters of similar short descriptions (union-find over similar pairs), labelled by the words they all share
        var tokens = cases.Select(c => Tokens(c.ShortDescription)).ToList();
        var parent = Enumerable.Range(0, cases.Count).ToArray();
        int Root(int i) => parent[i] == i ? i : parent[i] = Root(parent[i]);
        for (var i = 0; i < cases.Count; i++)
            for (var j = i + 1; j < cases.Count; j++)
                if (Similar(tokens[i], tokens[j])) parent[Root(i)] = Root(j);
        foreach (var g in Enumerable.Range(0, cases.Count).GroupBy(Root).Where(g => g.Count() > 1))
        {
            var common = g.Select(i => tokens[i]).Aggregate((a, b) => a.Intersect(b).ToHashSet());
            var label = common.Count > 0 ? string.Join(" ", common.Order()) : cases[g.First()].ShortDescription?.Trim() ?? "";
            AddIfSpread(SimilarText, label.Length > 200 ? label[..200] : label, g.Select(i => cases[i].Id));
        }

        return result;
    }

    /// <summary>Cases the rules look at; see the class summary.</summary>
    public static async Task<IReadOnlyList<CaseRow>> OpenCasesAsync(PlatformDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var since = now.AddDays(-WindowDays);
        return await db.Cases.AsNoTracking()
            .Where(c => c.ArchivedAt == null && c.IsActive && !c.IsVendorCase && c.AccountId != null && c.OpenedAt >= since
                        && !db.ProblemCases.Any(p => p.CaseId == c.Id && db.Problems.Any(x => x.Id == p.ProblemId && x.ArchivedAt == null)))
            .Select(c => new CaseRow(c.Id, c.AccountId!.Value, c.ShortDescription, c.Description, c.Category, c.Subcategory))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Runs the rules and brings the open suggestions in line: new groups are added, open ones no longer found are
    /// removed, and dismissed or accepted ones are never offered again.
    /// </summary>
    public static async Task<(int Open, int Added)> RefreshAsync(PlatformDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var candidates = Find(await OpenCasesAsync(db, now, ct)).DistinctBy(c => c.Signature).ToList();
        var existing = await db.ProblemSuggestions.ToDictionaryAsync(s => s.Signature, ct);
        var found = candidates.Select(c => c.Signature).ToHashSet();
        db.ProblemSuggestions.RemoveRange(existing.Values.Where(s => s.Status == "Open" && !found.Contains(s.Signature)));
        var added = 0;
        foreach (var c in candidates.Where(c => !existing.ContainsKey(c.Signature)))
        {
            db.ProblemSuggestions.Add(new SamProblemSuggestion
            {
                Id = Guid.NewGuid(),
                Signature = c.Signature,
                Rule = c.Rule,
                Label = c.Label,
                CaseIdsJson = JsonSerializer.Serialize(c.CaseIds),
                CreatedAt = now,
            });
            added++;
        }
        await db.SaveChangesAsync(ct);
        return (candidates.Count(c => !existing.TryGetValue(c.Signature, out var s) || s.Status == "Open"), added);
    }

    [GeneratedRegex(@"[a-z0-9]+")]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"\b0x[0-9a-fA-F]{4,}\b")]
    private static partial Regex HexPattern();

    [GeneratedRegex(@"\b[A-Z]{2,5}-\d{3,6}\b")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"\b[A-Z][A-Za-z]+Exception\b")]
    private static partial Regex ExceptionPattern();

    [GeneratedRegex(@"\b(?:error|status|code|http)\s*(?:code)?\s*[:#]?\s*(\d{3,5})\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberedErrorPattern();
}
