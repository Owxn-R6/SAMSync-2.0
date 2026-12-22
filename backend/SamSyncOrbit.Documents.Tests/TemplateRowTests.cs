using SamSyncOrbit.Documents;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class TemplateRowTests
{
    private static ShowWhenRule Has(string product) => new() { Field = "products", Op = "contains", Value = product };

    private static DocumentBlock Table(params TemplateTableRow[] rows) => new()
    {
        Type = DocumentBlockType.RepeatingTable,
        RefPrefix = "PKG01-",
        Columns =
        [
            new() { Header = "Ref", Field = "ref" },
            new() { Header = "Activity", Field = "text" },
            new() { Header = "In hours", Field = "ih", Total = true },
            new() { Header = "Out of hours", Field = "ooh", Total = true, ShowWhen = new() { Field = "ooh", Op = "equals", Value = "Yes" } }
        ],
        StaticRows = [.. rows]
    };

    private static TemplateTableRow Row(string text, string? product = null, string ih = "", string ooh = "") => new()
    {
        Cells = new() { ["text"] = text, ["ih"] = ih, ["ooh"] = ooh },
        ShowWhen = product is null ? null : Has(product)
    };

    private static string Render(DocumentBlock block, Dictionary<string, List<string>> answers)
    {
        var input = new DocumentModelInput();
        foreach (var kv in answers) input.Answers[kv.Key] = kv.Value;
        var ctx = new DocumentDataResolver().ResolveFromModel(input);
        var schema = new DocumentTemplateSchema
        {
            Sections = [new() { SectionKey = "scope", Title = "Scope", Blocks = [block] }]
        };
        return new DocumentHtmlRenderer().Render(schema, null, ctx).IndexHtml;
    }

    [Fact]
    public void Refs_renumber_after_hidden_rows_and_bands_are_not_numbered()
    {
        var html = Render(
            Table(new TemplateTableRow { Band = "Product A", ShowWhen = Has("A") }, Row("first", "A"), Row("second", "B"), Row("third")),
            new() { ["products"] = ["B"] });

        Assert.DoesNotContain("Product A", html);
        Assert.DoesNotContain("first", html);
        Assert.Contains("<td>PKG01-001</td><td>second</td>", html);
        Assert.Contains("<td>PKG01-002</td><td>third</td>", html);
        Assert.DoesNotContain("PKG01-003", html);
    }

    [Fact]
    public void Days_are_filled_from_answers_totalled_and_the_ooh_column_is_conditional()
    {
        var block = Table(
            Row("a", ih: "{{answers.a_ih}}", ooh: "{{answers.a_ooh}}"),
            Row("b", "B", ih: "{{answers.b_ih}}"),
            Row("hidden", "Z", ih: "99"));
        var answers = new Dictionary<string, List<string>>
        {
            ["products"] = ["B"], ["a_ih"] = ["1.5"], ["a_ooh"] = ["0.5"], ["b_ih"] = ["2"]
        };

        var withoutOoh = Render(block, answers);
        Assert.DoesNotContain("Out of hours", withoutOoh);
        Assert.Contains("<td><strong>Total</strong></td><td><strong></strong></td><td><strong>3.5</strong></td></tr>", withoutOoh);

        answers["ooh"] = ["Yes"];
        var withOoh = Render(block, answers);
        Assert.Contains("Out of hours", withOoh);
        Assert.Contains("<td><strong>3.5</strong></td><td><strong>0.5</strong></td></tr>", withOoh);
    }

    [Fact]
    public void Cells_are_encoded()
    {
        var html = Render(Table(Row("{{answers.evil}}")), new() { ["evil"] = ["<script>alert(1)</script>"] });
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public void A_table_with_no_visible_rows_is_hidden_and_takes_its_section_with_it()
    {
        var html = Render(Table(new TemplateTableRow { Band = "Product A" }, Row("first", "A")), []);
        Assert.DoesNotContain("data-section-key=\"scope\"", html);
    }

    [Theory]
    [InlineData("row")]
    [InlineData("column")]
    [InlineData("null")]
    public void Bad_row_and_column_rules_cannot_be_saved(string where)
    {
        var bad = new ShowWhenRule { Field = "x", Op = "nope" };
        var block = Table(Row("a"));
        if (where == "row") block.StaticRows![0].ShowWhen = bad;
        else if (where == "column") block.Columns![0].ShowWhen = bad;
        else block.StaticRows!.Add(null!);

        Assert.NotNull(ShowWhenRule.ValidateBlocks([block], "Section 1"));
    }

    [Fact]
    public void Rows_round_trip_through_the_schema_json()
    {
        var block = Table(Row("a", "A"));
        var back = DocumentSchemaJson.DeserializeBlocks(DocumentSchemaJson.SerializeBlocks([block]))[0];
        Assert.Equal("PKG01-", back.RefPrefix);
        Assert.Equal("a", back.StaticRows![0].Cells["text"]);
        Assert.Equal("contains", back.StaticRows[0].ShowWhen!.Op);
        Assert.True(back.Columns![2].Total);
    }
}
