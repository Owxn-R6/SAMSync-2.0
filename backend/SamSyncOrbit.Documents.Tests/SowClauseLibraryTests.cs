using System.Text.RegularExpressions;
using SamSyncOrbit.Documents;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class SowClauseLibraryTests
{
    private static readonly SowClauseLibrary Library = SowClauseLibrary.Load();
    private static readonly DocumentTemplateSchema Schema = DocumentSchemaJson.DeserializeTemplate(
        DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().Templates.Single(t => t.TemplateKey == SowClauseLibrary.TemplateKey).SchemaJson);
    private static readonly SupplierDetails Supplier = new("Example Supplier Ltd", "00000000", "1 Example Street");

    private static (DocumentRenderContext Ctx, string Html) Render(Dictionary<string, List<string>> answers)
    {
        var input = new DocumentModelInput();
        foreach (var kv in answers) input.Answers[kv.Key] = [.. kv.Value];
        var ctx = new DocumentDataResolver().ResolveFromModel(input);
        return (ctx, new DocumentHtmlRenderer(Supplier).Render(Schema, null, ctx).IndexHtml);
    }

    private static Dictionary<string, List<string>> Answers(string type, string basis = "per_order") => new()
    {
        ["sow_type"] = [type], ["products"] = ["Snow Atlas"], ["commercial_basis"] = [basis]
    };

    private static IEnumerable<ShowWhenRule> Leaves(ShowWhenRule? rule)
        => rule is null ? [] : (rule.All ?? []).Concat(rule.Any ?? []).SelectMany(Leaves).Prepend(rule).Where(r => r.Field is not null);

    [Fact]
    public void Ids_are_unique_and_rules_and_types_are_real()
    {
        Assert.Equal(175, Library.Clauses.Count);
        Assert.Equal(73, Library.Clauses.Count(c => c.LegalReview));
        Assert.Equal(Library.Clauses.Count, Library.Clauses.Select(c => c.Id).Distinct().Count());
        var keys = Library.Questions.Select(q => q.Key).ToHashSet();
        Assert.All(Library.Clauses.SelectMany(c => Leaves(c.ShowWhen)), r => Assert.Contains(r.Field!, keys));
        Assert.All(Library.RequiredDays.Values.SelectMany(d => Leaves(d.ShowWhen)), r => Assert.Contains(r.Field!, keys));
        Assert.All(Library.Clauses, c => Assert.All(c.SowTypes, t => Assert.Contains(t, SowClauseLibrary.TypeNames.Keys)));
        Assert.All(Library.Clauses, c => Assert.Contains(Library.Sections, s => s.SectionKey == c.SectionKey));
        Assert.All(Library.RequiredDays.Keys, k => Assert.Contains(k, keys));
        Assert.Null(ShowWhenRule.ValidateSchema(Schema));
        var json = DocumentSchemaJson.SerializeTemplate(Schema);
        Assert.All(Regex.Matches(json, @"answers\.(\w+)").Select(m => m.Groups[1].Value).Where(k => !k.StartsWith("supplier_")),
            k => Assert.Contains(k, keys));
        Assert.DoesNotMatch(@"(?i)£|\$\d|\bGBP\b|[\w.+-]+@[\w-]+\.\w+", json);
    }

    [Fact]
    public void Sow_type_and_commercial_basis_switch_the_wording()
    {
        var upgrade = Render(Answers("Upgrade")).Html;
        var install = Render(Answers("Installation", "fixed")).Html;
        Assert.Contains("Upgrade Snow License Manager to version", upgrade);
        Assert.DoesNotContain("Upgrade Snow License Manager to version", install);
        Assert.Contains("as set out in the Customer's order", System.Net.WebUtility.HtmlDecode(upgrade));
        Assert.DoesNotContain("on a fixed price basis", upgrade);
        Assert.Contains("on a fixed price basis", install);
        Assert.Contains("on a time and materials basis", Render(Answers("Installation", "tm")).Html);
        Assert.Contains("5 Working Days", install);
        Assert.DoesNotContain("legal review", install, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Blank_days_and_placeholders_block_issue_until_filled()
    {
        var answers = Answers("Installation");
        var (ctx, html) = Render(answers);
        var blockers = SowIssueCheck.Blockers(Schema, ctx, html);
        Assert.Contains("Snow Atlas: in hours (days)", blockers);
        Assert.Contains("Customer journey: in hours (days)", blockers);
        Assert.DoesNotContain("Snow Atlas: out of hours (days)", blockers);

        foreach (var q in Schema.CustomFields.Where(f => !answers.ContainsKey(f.Key) && f.DefaultValue is null && f.FieldType is not ("select" or "yesno" or "multiselect")))
            answers[q.Key] = ["1"];
        (ctx, html) = Render(answers);
        // Choices left open only matter when a clause that shows prints them.
        foreach (var q in Schema.CustomFields.Where(f => SowIssueCheck.Blockers(Schema, ctx, html).Contains(f.Label)))
            answers[q.Key] = [q.Options?[0] ?? "1"];
        (ctx, html) = Render(answers);
        Assert.Null(SowIssueCheck.Error(Schema, ctx, html));

        foreach (var text in new[] { "[insert connectors]", "TBC" })
        {
            answers["history_items"] = answers["dpa_url"] = [text];
            (ctx, html) = Render(answers);
            Assert.Contains($"the text \"{text}\"", SowIssueCheck.Error(Schema, ctx, html));
        }
    }

    [Fact]
    public void Unset_supplier_details_block_issue()
    {
        var input = new DocumentModelInput();
        var ctx = new DocumentDataResolver().ResolveFromModel(input);
        var html = new DocumentHtmlRenderer().Render(Schema, null, ctx).IndexHtml;
        Assert.Contains("Supplier registered details (server settings)", SowIssueCheck.Blockers(Schema, ctx, html));
    }
}
