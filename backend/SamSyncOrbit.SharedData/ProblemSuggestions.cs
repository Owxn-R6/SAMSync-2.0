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
/// A single case is also suggested for an existing problem (similar words or same error), and as "recurring" when that
/// problem is Resolved. Issue #682: with <see cref="AiMatching"/> on, both kinds also match by meaning.
/// Worked out in code, so it needs no database extension (pg_trgm isn't on every server).
/// </summary>
public static partial class ProblemSuggestions
{
    public const string JobKey = "problems.suggest";
    public const int WindowDays = 30;
    public const string SimilarText = "Similar text";
    public const string SameCategory = "Same category";
    public const string SameError = "Same error";
    public const string SimilarMeaning = "Similar meaning";
    public const string LooksLike = "Looks like problem";
    public const string Recurring = "Recurring problem";

    // shortcut: one fixed cosine threshold for text-embedding-3-small; tune it against real accept rates before relying on it
    public const double MeaningThreshold = 0.75;

    public sealed record CaseRow(
        Guid Id, Guid AccountId, string? ShortDescription, string? Description, string? Category, string? Subcategory, DateTimeOffset OpenedAt = default);

    /// <summary>A problem and its linked customer cases. <paramref name="ResolvedAt"/> is set only while it is Resolved.</summary>
    public sealed record KnownProblem(Guid Id, string Title, string? Description, DateTimeOffset? ResolvedAt, IReadOnlyList<CaseRow> Cases);

    /// <summary>A group for a new problem, or (with <paramref name="ProblemId"/>) one case that may belong to that problem.</summary>
    public sealed record Candidate(string Rule, string Label, IReadOnlyList<Guid> CaseIds, Guid? ProblemId = null)
    {
        /// <summary>
        /// The rule, the group and its cases: a new case joining a dismissed group makes a new suggestion. A link to a
        /// problem is the rule, the problem and the case, so renaming the problem doesn't bring a dismissed one back.
        /// </summary>
        public string Signature => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{Rule}|{ProblemId?.ToString() ?? Label}|{string.Join(",", CaseIds.Order())}"))).ToLowerInvariant();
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
        foreach (var g in Clusters(cases.Count, (i, j) => Similar(tokens[i], tokens[j])))
        {
            var common = g.Select(i => tokens[i]).Aggregate((a, b) => a.Intersect(b).ToHashSet());
            var label = common.Count > 0 ? string.Join(" ", common.Order()) : cases[g.First()].ShortDescription?.Trim() ?? "";
            AddIfSpread(SimilarText, label.Length > 200 ? label[..200] : label, g.Select(i => cases[i].Id));
        }

        return result;
    }

    /// <summary>Cosine similarity; 0 when either is missing or they are different sizes.</summary>
    public static double Similarity(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length != b.Length) return 0;
        double dot = 0, aa = 0, bb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            aa += a[i] * a[i];
            bb += b[i] * b[i];
        }
        return aa == 0 || bb == 0 ? 0 : dot / Math.Sqrt(aa * bb);
    }

    /// <summary>Groups across 2+ customers whose case embeddings are close, whatever words they use.</summary>
    public static IReadOnlyList<Candidate> FindByMeaning(IReadOnlyList<CaseRow> cases, IReadOnlyDictionary<Guid, float[]> vectors)
    {
        var rows = cases.Where(c => vectors.ContainsKey(c.Id)).ToList();
        var result = new List<Candidate>();
        foreach (var g in Clusters(rows.Count, (i, j) => Similarity(vectors[rows[i].Id], vectors[rows[j].Id]) >= MeaningThreshold))
        {
            if (g.Select(i => rows[i].AccountId).Distinct().Count() < 2) continue;
            var common = g.Select(i => Tokens(rows[i].ShortDescription)).Aggregate((a, b) => a.Intersect(b).ToHashSet());
            var label = common.Count > 0 ? string.Join(" ", common.Order()) : "Cases that describe the same thing";
            result.Add(new Candidate(SimilarMeaning, label.Length > 200 ? label[..200] : label, g.Select(i => rows[i].Id).ToList()));
        }
        return result;
    }

    /// <summary>
    /// For each case, the one problem it looks like: by similar words or the same error, or by meaning where there are
    /// vectors. An open problem comes before a resolved one, which only counts for cases opened after it was resolved.
    /// </summary>
    public static IReadOnlyList<Candidate> FindLinks(
        IReadOnlyList<CaseRow> cases, IReadOnlyList<KnownProblem> problems, IReadOnlyDictionary<Guid, float[]> vectors, IReadOnlySet<string> decided)
    {
        var known = problems.Select(p => (
            Problem: p,
            Words: p.Cases.Select(c => Tokens(c.ShortDescription)).Append(Tokens(p.Title)).ToList(),
            Errors: p.Cases.SelectMany(c => Errors($"{c.ShortDescription}\n{c.Description}")).Concat(Errors($"{p.Title}\n{p.Description}")).ToHashSet())).ToList();
        var result = new List<Candidate>();
        foreach (var c in cases)
        {
            var words = Tokens(c.ShortDescription);
            var errors = Errors($"{c.ShortDescription}\n{c.Description}");
            var vector = vectors.GetValueOrDefault(c.Id);
            var best = known
                .Where(k => k.Problem.ResolvedAt is null || c.OpenedAt > k.Problem.ResolvedAt)
                .Select(k => (
                    k.Problem,
                    Score: k.Words.Any(w => Similar(words, w)) || errors.Overlaps(k.Errors)
                        ? 1
                        : k.Problem.Cases.Select(r => Similarity(vector, vectors.GetValueOrDefault(r.Id))).DefaultIfEmpty().Max()))
                .Where(x => x.Score >= MeaningThreshold)
                .OrderBy(x => x.Problem.ResolvedAt is not null).ThenByDescending(x => x.Score)
                .Select(x => new Candidate(x.Problem.ResolvedAt is null ? LooksLike : Recurring, x.Problem.Title, [c.Id], x.Problem.Id))
                .FirstOrDefault(x => !decided.Contains(x.Signature));
            if (best is not null) result.Add(best);
        }
        return result;
    }

    private static IEnumerable<List<int>> Clusters(int count, Func<int, int, bool> similar)
    {
        var parent = Enumerable.Range(0, count).ToArray();
        int Root(int i) => parent[i] == i ? i : parent[i] = Root(parent[i]);
        for (var i = 0; i < count; i++)
            for (var j = i + 1; j < count; j++)
                if (similar(i, j)) parent[Root(i)] = Root(j);
        return Enumerable.Range(0, count).GroupBy(Root).Where(g => g.Count() > 1).Select(g => g.ToList());
    }

    /// <summary>Cases the rules look at; see the class summary.</summary>
    public static async Task<IReadOnlyList<CaseRow>> OpenCasesAsync(SamSyncDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var since = now.AddDays(-WindowDays);
        return await db.Cases.AsNoTracking()
            .Where(c => c.ArchivedAt == null && c.AnonymisedAt == null && c.IsActive && !c.IsVendorCase && c.AccountId != null && c.OpenedAt >= since
                        && !db.ProblemCases.Any(p => p.CaseId == c.Id && db.Problems.Any(x => x.Id == p.ProblemId && x.ArchivedAt == null)))
            .Select(c => new CaseRow(c.Id, c.AccountId!.Value, c.ShortDescription, c.Description, c.Category, c.Subcategory, c.OpenedAt))
            .ToListAsync(ct);
    }

    /// <summary>Every live problem with its linked customer cases.</summary>
    public static async Task<IReadOnlyList<KnownProblem>> KnownProblemsAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var problems = await db.Problems.AsNoTracking().Where(p => p.ArchivedAt == null).ToListAsync(ct);
        var linked = (await (from l in db.ProblemCases.AsNoTracking()
                             join c in db.Cases.AsNoTracking() on l.CaseId equals c.Id
                             where c.ArchivedAt == null && c.AnonymisedAt == null && !c.IsVendorCase && c.AccountId != null
                             select new { l.ProblemId, c.Id, c.AccountId, c.ShortDescription, c.Description, c.Category, c.Subcategory, c.OpenedAt })
                .ToListAsync(ct))
            .ToLookup(x => x.ProblemId, x => new CaseRow(x.Id, x.AccountId!.Value, x.ShortDescription, x.Description, x.Category, x.Subcategory, x.OpenedAt));
        return problems.Select(p => new KnownProblem(p.Id, p.Title, p.Description,
            p.Status == "Resolved" ? p.ResolvedAt ?? p.UpdatedAt : null, linked[p.Id].ToList())).ToList();
    }

    /// <summary>
    /// Runs the rules and brings the open suggestions in line: new groups are added, open ones no longer found are
    /// removed, and dismissed or accepted ones are never offered again.
    /// </summary>
    public static async Task<(int Open, int Added)> RefreshAsync(SamSyncDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var cases = await OpenCasesAsync(db, now, ct);
        var problems = await KnownProblemsAsync(db, ct);
        var existing = await db.ProblemSuggestions.ToDictionaryAsync(s => s.Signature, ct);
        var decided = existing.Values.Where(s => s.Status != "Open").ToList();

        // Vectors are only used while the switch is on; the engine makes them, so this never calls a model
        var vectors = new Dictionary<Guid, float[]>();
        if (await AiMatching.IsOnAsync(db, ct))
        {
            var ids = cases.Concat(problems.SelectMany(p => p.Cases)).Select(c => c.Id).ToList();
            vectors = await db.CaseVectors.AsNoTracking().Where(v => ids.Contains(v.CaseId)).ToDictionaryAsync(v => v.CaseId, v => v.Vector, ct);
        }

        var rules = Find(cases);
        // A meaning group already covered by the rules, or by a group someone decided on, isn't offered again
        var covered = rules.Select(r => r.CaseIds.ToHashSet())
            .Concat(decided.Select(s => (JsonSerializer.Deserialize<List<Guid>>(s.CaseIdsJson) ?? []).ToHashSet()))
            .ToList();
        var candidates = rules
            .Concat(FindByMeaning(cases, vectors).Where(m => !covered.Any(set => set.IsSupersetOf(m.CaseIds))))
            .Concat(FindLinks(cases, problems, vectors, decided.Select(s => s.Signature).ToHashSet()))
            .DistinctBy(c => c.Signature).ToList();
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
                ProblemId = c.ProblemId,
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
