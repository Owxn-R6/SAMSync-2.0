using System.Text.RegularExpressions;

namespace SamSyncOrbit.Documents;

/// <summary>
/// A declarative rule that decides whether a block or section shows, based on the document's
/// answers (for example the Statement of Work questions). There are no expression strings and
/// nothing is evaluated as code: a rule is a field, an op and a value, or an all/any group.
/// A leaf, all and any on the same rule are combined with AND. An empty rule is true.
/// An unknown op, a missing field name or an unanswered question makes the leaf false.
/// </summary>
public sealed partial class ShowWhenRule
{
    public const int MaxDepth = 8;
    public const int MaxChildren = 50;
    public const int MaxValues = 50;
    public const int MaxValueLength = 500;

    public static readonly IReadOnlySet<string> Ops = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "equals", "notEquals", "in", "contains", "isSet"
    };

    public string? Field { get; set; }
    public string? Op { get; set; }
    public string? Value { get; set; }
    /// <summary>Choices for the "in" op.</summary>
    public List<string>? Values { get; set; }
    public List<ShowWhenRule>? All { get; set; }
    public List<ShowWhenRule>? Any { get; set; }

    public static bool Matches(ShowWhenRule? rule, IReadOnlyDictionary<string, List<string>> answers)
        => rule is null || rule.Evaluate(answers, 0);

    private bool Evaluate(IReadOnlyDictionary<string, List<string>> answers, int depth)
    {
        if (depth > MaxDepth) return false;

        var hasLeaf = !string.IsNullOrWhiteSpace(Field) || !string.IsNullOrWhiteSpace(Op);
        if (hasLeaf && !EvaluateLeaf(answers)) return false;
        if (All is { Count: > 0 } && !All.All(r => r is not null && r.Evaluate(answers, depth + 1))) return false;
        if (Any is { Count: > 0 } && !Any.Any(r => r is not null && r.Evaluate(answers, depth + 1))) return false;
        return true;
    }

    private bool EvaluateLeaf(IReadOnlyDictionary<string, List<string>> answers)
    {
        if (string.IsNullOrWhiteSpace(Field) || !answers.TryGetValue(Field.Trim(), out var given)) return false;

        var set = given.Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
        if (set.Count == 0) return false;

        var value = Value?.Trim() ?? string.Empty;
        bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        return Op?.Trim().ToLowerInvariant() switch
        {
            "isset" => true,
            "equals" => set.Count == 1 && Same(set[0], value),
            "notequals" => !(set.Count == 1 && Same(set[0], value)),
            "contains" => set.Any(v => Same(v, value)),
            "in" => set.Any(v => (Values ?? []).Append(value).Any(c => c.Length > 0 && Same(v, c.Trim()))),
            _ => false
        };
    }

    /// <summary>Returns why the rule can't be saved, or null when it is fine.</summary>
    public static string? Validate(ShowWhenRule? rule, string where) => rule?.Validate(where, 0);

    /// <summary>Checks every block's rule; returns the first problem or null.</summary>
    public static string? ValidateBlocks(IEnumerable<DocumentBlock>? blocks, string where)
        => (blocks ?? []).Select((b, i) => ValidateBlock(b, $"{where} block {i + 1}")).FirstOrDefault(e => e is not null);

    private static string? ValidateBlock(DocumentBlock? block, string where)
    {
        if (block is null) return null;
        if (block.StaticRows?.Any(r => r is null || r.Cells is null) ?? false)
            return $"{where}: staticRows can't hold empty entries.";

        return new[] { block.ShowWhen }
            .Concat((block.StaticRows ?? []).Select(r => r.ShowWhen))
            .Concat((block.Columns ?? []).Select(c => c?.ShowWhen))
            .Select(rule => Validate(rule, where))
            .FirstOrDefault(e => e is not null);
    }

    /// <summary>Checks every section and block rule in a template; returns the first problem or null.</summary>
    public static string? ValidateSchema(DocumentTemplateSchema schema)
        => (schema.Sections ?? []).Select((s, i) =>
                Validate(s.ShowWhen, $"Section {i + 1}") ?? ValidateBlocks(s.Blocks, $"Section {i + 1}"))
            .FirstOrDefault(e => e is not null)
           ?? (schema.CustomFields ?? []).Select(f => Validate(f?.ShowWhen, $"Field {f?.Key}")).FirstOrDefault(e => e is not null);

    private string? Validate(string where, int depth)
    {
        if (depth > MaxDepth) return $"{where}: showWhen is nested more than {MaxDepth} levels deep.";

        if (!string.IsNullOrWhiteSpace(Field) || !string.IsNullOrWhiteSpace(Op))
        {
            if (string.IsNullOrWhiteSpace(Field) || !AnswerKeyRegex().IsMatch(Field.Trim()))
                return $"{where}: showWhen.field must be an answer key (letters, digits and _).";
            if (string.IsNullOrWhiteSpace(Op) || !Ops.Contains(Op.Trim()))
                return $"{where}: showWhen.op must be one of {string.Join(", ", Ops)}.";
        }

        if ((Value?.Length ?? 0) > MaxValueLength || (Values?.Any(v => v is null || v.Length > MaxValueLength) ?? false))
            return $"{where}: showWhen values must be text of at most {MaxValueLength} characters.";
        if ((Values?.Count ?? 0) > MaxValues || (All?.Count ?? 0) > MaxChildren || (Any?.Count ?? 0) > MaxChildren)
            return $"{where}: showWhen has too many entries.";

        foreach (var child in (All ?? []).Concat(Any ?? []))
        {
            if (child is null) return $"{where}: showWhen groups can't hold empty entries.";
            var error = child.Validate(where, depth + 1);
            if (error is not null) return error;
        }
        return null;
    }

    /// <summary>What an answer key may look like (also used when answers are saved).</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    internal static partial Regex AnswerKeyRegex();
}
