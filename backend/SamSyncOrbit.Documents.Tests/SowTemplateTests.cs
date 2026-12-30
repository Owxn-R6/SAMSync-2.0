using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Documents;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class SowTemplateTests
{
    private static readonly DocumentTemplateSchema Schema = DocumentSchemaJson.DeserializeTemplate(
        DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().Templates.Single(t => t.TemplateKey == "statement-of-work").SchemaJson);

    private static RenderedDocumentBundle Render(Dictionary<string, List<string>> answers, SupplierDetails? supplier = null)
    {
        var input = new DocumentModelInput();
        foreach (var kv in answers) input.Answers[kv.Key] = kv.Value;
        return new DocumentHtmlRenderer(supplier).Render(Schema, null, new DocumentDataResolver().ResolveFromModel(input));
    }

    [Fact]
    public void Rules_are_valid_and_every_question_used_is_defined()
    {
        Assert.Null(ShowWhenRule.ValidateSchema(Schema));
        var keys = Schema.CustomFields.Select(f => f.Key).ToHashSet();
        var json = DocumentSchemaJson.SerializeTemplate(Schema);
        var used = Regex.Matches(json, @"answers\.(\w+)|""field"":""(products|connectors|\w+_\w+|agents)""")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        Assert.All(used.Where(k => !k.StartsWith("supplier_")), key => Assert.Contains(key, keys));
    }

    [Fact]
    public void Sections_are_numbered_over_what_shows_and_the_toc_has_no_page_numbers()
    {
        var bare = Render([]);
        Assert.DoesNotContain(bare.TocEntries, e => e.Title.Contains("Products and Services") || e.Title.Contains("On-Premises"));
        Assert.DoesNotContain(bare.TocEntries, e => e.Title.Contains("Document Approval"));
        Assert.Contains(bare.TocEntries, e => e.Title == "3.5.2 Dependencies");
        Assert.Contains("class=\"toc-list\"", bare.IndexHtml);

        var full = Render(new() { ["products"] = ["Snow Atlas"], ["on_prem"] = ["Yes"], ["include_signoff"] = ["Yes"] });
        Assert.Contains(full.TocEntries, e => e.Title == "2.3 Products and Services Purchased");
        Assert.Contains(full.TocEntries, e => e.Title == "3.5.4 Dependencies");
        Assert.Contains(full.TocEntries, e => e.Title == "5 Document Approval");
        Assert.Contains("<h2>2.3 Products and Services Purchased</h2>", full.IndexHtml);
        Assert.Contains("valid for 90 days", full.IndexHtml);
    }

    [Fact]
    public void Short_sections_share_pages_and_the_version_prints()
    {
        Assert.DoesNotContain(Schema.Sections, s => s.PageBreakBefore);
        var html = Render([]).IndexHtml;
        // The only forced break is the one after the table of contents.
        Assert.Single(Regex.Matches(html, "class=\"page-break\""));
        Assert.Contains("<div class=\"cover-meta-label\">Version</div><div class=\"cover-meta-val\">1.0</div>", html);
        Assert.Contains("<td class=\"kv-label\">Version</td><td>1.0</td>", html);
    }

    [Fact]
    public void Days_table_shows_out_of_hours_only_when_selected()
    {
        var answers = new Dictionary<string, List<string>>
        {
            ["products"] = ["Snow Atlas"], ["days_atlas_ih"] = ["3"], ["days_journey_ih"] = ["1.5"], ["days_atlas_ooh"] = ["1"]
        };
        var html = Render(answers).IndexHtml;
        Assert.DoesNotContain("Out of hours (days)", html);
        Assert.Contains("<strong>4.5</strong>", html);
        Assert.Contains("1 day = 7.5 hours", html);
        Assert.Contains("7.5 hours of effort.", html);

        answers["ooh_work"] = ["Yes"];
        Assert.Contains("Out of hours (days)", Render(answers).IndexHtml);
    }

    [Fact]
    public void Supplier_details_come_from_configuration_and_unset_lines_are_left_out()
    {
        // An answer can't stand in for a missing setting.
        var answers = new Dictionary<string, List<string>> { ["supplier_company_number"] = ["typed"] };
        var none = Render(answers).IndexHtml;
        Assert.DoesNotContain("Supplier details", none);
        Assert.DoesNotContain("typed", none);

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SUPPLIER_REGISTERED_NAME"] = "Example <Supplier> Ltd",
            ["Supplier:RegisteredAddress"] = "1 Example Street\nExampletown",
            ["Supplier:VatNumber"] = "GB 000 0000 00"
        }).Build();
        var html = Render(answers, SupplierDetails.From(config)).IndexHtml;
        Assert.Contains("Example &lt;Supplier&gt; Ltd", html);
        Assert.Contains("1 Example Street<br />Exampletown", html);
        Assert.Contains("GB 000 0000 00", html);
        Assert.DoesNotContain("Company number", html);
    }

    [Fact]
    public void Days_are_only_asked_for_products_in_scope()
    {
        var answers = new Dictionary<string, List<string>> { ["products"] = ["Snow Atlas"] };
        List<string> Asked() => Schema.CustomFields
            .Where(f => f.Key.StartsWith("days_") && ShowWhenRule.Matches(f.ShowWhen, answers))
            .Select(f => f.Key).ToList();

        Assert.Equal(["days_atlas_ih", "days_journey_ih"], Asked());
        answers["ooh_work"] = ["Yes"];
        Assert.Equal(["days_atlas_ih", "days_atlas_ooh", "days_journey_ih", "days_journey_ooh"], Asked());
    }

    [Fact]
    public void There_is_no_money_in_the_template()
    {
        var json = DocumentSchemaJson.SerializeTemplate(Schema);
        Assert.DoesNotMatch(@"(?i)£|\$\d|\b(price|pricing|cost|costs|fee|fees|charge|charges|chargeable|rate card|invoice|GBP)\b", json);
    }

    [Theory]
    [InlineData("SLM", "days_slm_ih", "days_slm_ooh", "Snow License Manager environment", new[] { "SLM", "SIS", "SIM" })]
    [InlineData("SPE", "days_spe_ih", "days_spe_ooh", "SPE tenant", new[] { "SPE", "SIS", "SIM" })]
    [InlineData("Flexera One", "days_flexera_ih", "days_flexera_ooh", "Flexera One environment", new[] { "Flexera One" })]
    [InlineData("Xensam", "days_xensam_ih", "days_xensam_ooh", "Xensam environment", new[] { "Xensam" })]
    public void All_Sync_platforms_have_scoped_activities_deliverables_glossary_and_effort_fields(
        string platform, string ihField, string oohField, string deliverableFragment, string[] glossaryTerms)
    {
        var answers = new Dictionary<string, List<string>> { ["products"] = [platform], [ihField] = ["2"] };
        var asked = Schema.CustomFields
            .Where(f => f.Key.StartsWith("days_") && ShowWhenRule.Matches(f.ShowWhen, answers))
            .Select(f => f.Key).ToList();
        Assert.Equal([ihField, "days_journey_ih"], asked);

        answers["ooh_work"] = ["Yes"];
        asked = Schema.CustomFields
            .Where(f => f.Key.StartsWith("days_") && ShowWhenRule.Matches(f.ShowWhen, answers))
            .Select(f => f.Key).ToList();
        Assert.Equal([ihField, oohField, "days_journey_ih", "days_journey_ooh"], asked);

        var html = Render(answers).IndexHtml;
        Assert.Contains(platform, html);
        Assert.Contains(deliverableFragment, html);
        foreach (var term in glossaryTerms)
            Assert.Contains($"<td>{term}</td>", html);
    }
}
