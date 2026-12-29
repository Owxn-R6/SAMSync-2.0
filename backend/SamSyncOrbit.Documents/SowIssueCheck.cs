using System.Net;
using System.Text.RegularExpressions;

namespace SamSyncOrbit.Documents;

/// <summary>What still stops a Statement of Work being issued (issue #202). Call after rendering, which fills defaults.</summary>
public static partial class SowIssueCheck
{
    public static List<string> Blockers(DocumentTemplateSchema schema, DocumentRenderContext ctx, string html)
    {
        var found = new List<string>();
        var labels = schema.CustomFields.Where(f => f.Answer)
            .GroupBy(f => $"answers.{f.Key}").ToDictionary(g => g.Key, g => g.First().Label);

        // Days have no defaults and are never optional, also in templates saved before they were marked required.
        foreach (var q in schema.CustomFields.Where(f => f.Answer && (f.Required || f.Key.StartsWith("days_", StringComparison.Ordinal))))
        {
            if (ShowWhenRule.Matches(q.ShowWhen, ctx.Answers) && string.IsNullOrWhiteSpace(ctx.ResolveScalar($"answers.{q.Key}")))
                found.Add(q.Label);
        }

        // A blank token in library wording leaves a hole in a clause.
        foreach (var section in schema.Sections.Where(s => ShowWhenRule.Matches(s.ShowWhen, ctx.Answers)))
        {
            foreach (var block in section.Blocks.Where(b => b.IsShown(ctx.Answers)))
            {
                var texts = (block.StaticRows ?? [])
                    .Where(r => r.ClauseId is not null && ShowWhenRule.Matches(r.ShowWhen, ctx.Answers))
                    .SelectMany(r => r.Cells.Values)
                    .Append(block.ClauseId is null ? null : block.BodyTemplate);
                foreach (var key in texts.SelectMany(t => Token().Matches(t ?? string.Empty)).Select(m => m.Groups[1].Value))
                {
                    if (!string.IsNullOrWhiteSpace(ctx.ResolveScalar(key))) continue;
                    found.Add(key.StartsWith("answers.supplier_", StringComparison.Ordinal)
                        ? "Supplier registered details (server settings)"
                        : labels.GetValueOrDefault(key, key));
                }
            }
        }

        var text = WebUtility.HtmlDecode(Tag().Replace(NotText().Replace(html, " "), " "));
        found.AddRange(Placeholder().Matches(text).Select(m => $"the text \"{m.Value}\""));

        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string? Error(DocumentTemplateSchema schema, DocumentRenderContext ctx, string html)
        => Blockers(schema, ctx, html) is { Count: > 0 } found
            ? $"This Statement of Work can't be issued yet. Still to fill in: {string.Join("; ", found)}."
            : null;

    [GeneratedRegex(@"\{\{\s*([\w.]+)\s*\}\}")]
    private static partial Regex Token();

    [GeneratedRegex(@"<(style|head)\b.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex NotText();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\[[^\]\r\n]{0,80}\b(insert|TBC|TBA|customer name)\b[^\]\r\n]{0,80}\]|\bTBC\b", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholder();
}
