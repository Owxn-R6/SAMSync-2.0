using Xunit;

namespace SamSyncOrbit.Documents.Tests;

/// <summary>Statement of Work phase 1 (#202): answer-driven blocks and {{answers.key}} placeholders.</summary>
public class ShowWhenRuleTests
{
    private static readonly Dictionary<string, List<string>> Answers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["deliveryMode"] = ["On-site"],
        ["modules"] = ["SaaS", "Cloud"],
        ["blank"] = ["  "]
    };

    private static ShowWhenRule Leaf(string field, string op, string? value = null, params string[] values)
        => new() { Field = field, Op = op, Value = value, Values = values.Length > 0 ? [.. values] : null };

    [Theory]
    [InlineData("deliveryMode", "equals", "On-site", true)]
    [InlineData("deliveryMode", "EQUALS", "on-site", true)]
    [InlineData("deliveryMode", "equals", "Remote", false)]
    [InlineData("modules", "equals", "SaaS", false)] // a list never equals one value
    [InlineData("deliveryMode", "notEquals", "Remote", true)]
    [InlineData("deliveryMode", "notEquals", "On-site", false)]
    [InlineData("modules", "contains", "cloud", true)]
    [InlineData("modules", "contains", "Hardware", false)]
    [InlineData("deliveryMode", "contains", "On-site", true)]
    [InlineData("deliveryMode", "isSet", null, true)]
    [InlineData("blank", "isSet", null, false)]
    // Unanswered or unknown fields are false for every op, notEquals included.
    [InlineData("missing", "equals", "x", false)]
    [InlineData("missing", "notEquals", "x", false)]
    [InlineData("missing", "isSet", null, false)]
    [InlineData("blank", "notEquals", "x", false)]
    // Unknown or missing ops are false.
    [InlineData("deliveryMode", "startsWith", "On", false)]
    [InlineData("deliveryMode", "", "On-site", false)]
    [InlineData("", "isSet", null, false)]
    public void Leaf_ops(string field, string op, string? value, bool expected)
        => Assert.Equal(expected, ShowWhenRule.Matches(Leaf(field, op, value), Answers));

    [Fact]
    public void In_matches_any_listed_value()
    {
        Assert.True(ShowWhenRule.Matches(Leaf("deliveryMode", "in", null, "Remote", "On-site"), Answers));
        Assert.True(ShowWhenRule.Matches(Leaf("modules", "in", null, "Hardware", "cloud"), Answers));
        Assert.False(ShowWhenRule.Matches(Leaf("deliveryMode", "in", null, "Remote", "Hybrid"), Answers));
        Assert.True(ShowWhenRule.Matches(Leaf("deliveryMode", "in", "On-site"), Answers));
        Assert.False(ShowWhenRule.Matches(Leaf("deliveryMode", "in"), Answers));
    }

    [Fact]
    public void No_rule_or_empty_rule_always_shows()
    {
        Assert.True(ShowWhenRule.Matches(null, Answers));
        Assert.True(ShowWhenRule.Matches(new ShowWhenRule(), Answers));
        Assert.True(ShowWhenRule.Matches(new ShowWhenRule { All = [], Any = [] }, new Dictionary<string, List<string>>()));
    }

    [Fact]
    public void All_and_any_groups()
    {
        var onSite = Leaf("deliveryMode", "equals", "On-site");
        var remote = Leaf("deliveryMode", "equals", "Remote");
        var saas = Leaf("modules", "contains", "SaaS");

        Assert.True(ShowWhenRule.Matches(new ShowWhenRule { All = [onSite, saas] }, Answers));
        Assert.False(ShowWhenRule.Matches(new ShowWhenRule { All = [onSite, remote] }, Answers));
        Assert.True(ShowWhenRule.Matches(new ShowWhenRule { Any = [remote, saas] }, Answers));
        Assert.False(ShowWhenRule.Matches(new ShowWhenRule { Any = [remote, Leaf("missing", "isSet")] }, Answers));
        // Leaf, all and any on one rule are ANDed.
        Assert.False(ShowWhenRule.Matches(new ShowWhenRule { Field = "deliveryMode", Op = "equals", Value = "Remote", Any = [saas] }, Answers));
        // Nested groups, and a bad child makes its group false rather than throwing.
        Assert.True(ShowWhenRule.Matches(new ShowWhenRule { Any = [remote, new ShowWhenRule { All = [onSite, saas] }] }, Answers));
        Assert.False(ShowWhenRule.Matches(new ShowWhenRule { All = [onSite, null!] }, Answers));
    }

    [Fact]
    public void Too_deep_nesting_is_false_and_rejected()
    {
        var rule = Leaf("deliveryMode", "isSet");
        for (var i = 0; i < ShowWhenRule.MaxDepth + 2; i++)
        {
            rule = new ShowWhenRule { All = [rule] };
        }

        Assert.False(ShowWhenRule.Matches(rule, Answers));
        Assert.NotNull(ShowWhenRule.Validate(rule, "Block"));
    }

    [Theory]
    [InlineData("""{ "field": "deliveryMode", "op": "equals", "value": "On-site" }""", true)]
    [InlineData("""{ "any": [{ "field": "a", "op": "isSet" }, { "field": "b", "op": "in", "values": ["x", "y"] }] }""", true)]
    [InlineData("""{ "field": "deliveryMode", "op": "eval", "value": "1" }""", false)]
    [InlineData("""{ "field": "a.b", "op": "isSet" }""", false)]
    [InlineData("""{ "field": "<script>", "op": "isSet" }""", false)]
    [InlineData("""{ "op": "isSet" }""", false)]
    [InlineData("""{ "all": [null] }""", false)]
    public void Validate_accepts_known_shapes_only(string json, bool ok)
    {
        var rule = System.Text.Json.JsonSerializer.Deserialize<ShowWhenRule>(json, DocumentSchemaJson.Default);
        Assert.Equal(ok, ShowWhenRule.Validate(rule, "Block") is null);
    }

    [Fact]
    public void Template_json_with_rules_round_trips()
    {
        const string json = """
            { "sections": [ {
                "sectionKey": "scope", "title": "Scope",
                "showWhen": { "field": "sowType", "op": "isSet" },
                "blocks": [ { "type": "HeadingNarrative", "title": "On-site",
                              "showWhen": { "all": [ { "field": "deliveryMode", "op": "in", "values": ["On-site", "Hybrid"] } ] } } ]
            } ] }
            """;

        var schema = DocumentSchemaJson.DeserializeTemplate(json);
        var again = DocumentSchemaJson.DeserializeTemplate(DocumentSchemaJson.SerializeTemplate(schema));

        Assert.Equal("sowType", again.Sections[0].ShowWhen!.Field);
        var leaf = again.Sections[0].Blocks[0].ShowWhen!.All![0];
        Assert.Equal(("deliveryMode", "in"), (leaf.Field, leaf.Op));
        Assert.Equal(["On-site", "Hybrid"], leaf.Values!);
        Assert.Null(ShowWhenRule.ValidateSchema(again));
        // Templates without rules don't gain a showWhen property when saved.
        Assert.DoesNotContain("showWhen", DocumentSchemaJson.SerializeTemplate(new DocumentTemplateSchema
        {
            Sections = [new DocumentSectionInstance { Blocks = [new DocumentBlock { Type = DocumentBlockType.Divider }] }]
        }));
    }

    // ---- Renderer ----

    private static DocumentRenderContext Context(Dictionary<string, List<string>> answers, DocumentModelInput? input = null)
    {
        input ??= new DocumentModelInput();
        input.Answers = answers;
        return new DocumentDataResolver().ResolveFromModel(input);
    }

    private static DocumentSectionInstance Section(string key, string title, params DocumentBlock[] blocks)
        => new() { SectionKey = key, ModuleKey = key, Title = title, Blocks = [.. blocks] };

    private static DocumentBlock Narrative(string title, ShowWhenRule? rule = null, string? body = null)
        => new() { Type = DocumentBlockType.HeadingNarrative, Title = title, BodyTemplate = body, ShowWhen = rule };

    [Fact]
    public void Renderer_hides_blocks_and_sections_and_the_toc_only_lists_shown_ones()
    {
        var schema = new DocumentTemplateSchema
        {
            Sections =
            [
                Section("toc", "Contents", new DocumentBlock { Type = DocumentBlockType.AutoToc }),
                Section("always", "Always Here", Narrative("Plain block")),
                Section("mixed", "Delivery",
                    Narrative("On-site delivery", Leaf("deliveryMode", "equals", "On-site")),
                    Narrative("Remote delivery", Leaf("deliveryMode", "equals", "Remote"))),
                Section("all-hidden", "Remote Only Section", Narrative("Remote only", Leaf("deliveryMode", "equals", "Remote"))),
                new DocumentSectionInstance
                {
                    SectionKey = "rule-on-section", ModuleKey = "x", Title = "Hardware Section",
                    ShowWhen = Leaf("modules", "contains", "Hardware"),
                    Blocks = [Narrative("Hardware block")]
                }
            ]
        };

        var rendered = new DocumentHtmlRenderer().Render(schema, null, Context(Answers));

        Assert.Contains("Plain block", rendered.IndexHtml);
        Assert.Contains("On-site delivery", rendered.IndexHtml);
        Assert.DoesNotContain("Remote delivery", rendered.IndexHtml);
        Assert.DoesNotContain("Remote only", rendered.IndexHtml);
        Assert.DoesNotContain("Hardware", rendered.IndexHtml);
        Assert.Equal(["Always Here", "Delivery"], rendered.TocEntries.Select(t => t.Title));
        Assert.DoesNotContain("Remote Only Section", rendered.CombinedPreviewHtml);
    }

    [Fact]
    public void Renderer_without_rules_is_unchanged_by_answers()
    {
        var schema = new DocumentTemplateSchema { Sections = [Section("a", "A", Narrative("Block A"), Narrative("Block B"))] };
        var renderer = new DocumentHtmlRenderer();

        var withNone = renderer.Render(schema, null, Context(new(StringComparer.OrdinalIgnoreCase)));
        var withSome = renderer.Render(schema, null, Context(Answers));

        Assert.Equal(withNone.IndexHtml, withSome.IndexHtml);
        Assert.Contains("Block B", withNone.IndexHtml);
    }

    [Fact]
    public void Answer_placeholders_fill_and_join_lists()
    {
        var schema = new DocumentTemplateSchema
        {
            Sections = [Section("s", "Scope for {{answers.deliveryMode}}", Narrative("Mode: {{answers.deliveryMode}}", body: "Modules: {{ answers.modules }}. Missing: [{{answers.nope}}]"))]
        };

        var rendered = new DocumentHtmlRenderer().Render(schema, null, Context(Answers));

        Assert.Contains("Mode: On-site", rendered.IndexHtml);
        Assert.Contains("Modules: SaaS, Cloud. Missing: []", rendered.IndexHtml);
        Assert.Equal("Scope for On-site", rendered.TocEntries.Single().Title);
    }

    [Fact]
    public void Adversarial_answers_are_encoded_everywhere_and_never_re_interpolated()
    {
        var evil = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["scope"] = ["<script>alert(1)</script>"],
            ["list"] = ["<img src=x onerror=alert(2)>", "\"><svg onload=alert(3)>"],
            ["token"] = ["{{Customer_Name}}"]
        };
        var input = new DocumentModelInput { CustomerName = "Contoso" };
        var schema = new DocumentTemplateSchema
        {
            Sections =
            [
                Section("s", "{{answers.scope}}",
                    Narrative("{{answers.scope}}", body: "{{answers.list}} {{answers.token}}"),
                    new DocumentBlock { Type = DocumentBlockType.CustomHtml, HtmlContent = "<p title=\"{{answers.list}}\">{{answers.scope}}</p>" },
                    new DocumentBlock
                    {
                        Type = DocumentBlockType.KeyValueTable,
                        Rows = [new KeyValueTableRow { Label = "Scope", ValueTemplate = "{{answers.scope}}" }]
                    })
            ]
        };

        var rendered = new DocumentHtmlRenderer().Render(schema, null, Context(evil, input));
        var html = rendered.IndexHtml + rendered.CombinedPreviewHtml;

        Assert.DoesNotContain("<script>alert", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img src=x", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<svg", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        // An answer that looks like a placeholder is printed as typed, not resolved.
        Assert.Contains("{{Customer_Name}}", html);
        Assert.DoesNotContain("Contoso", rendered.IndexHtml.Split("<main")[1]);
    }

    [Fact]
    public void Repeating_table_adds_a_days_total_row()
    {
        var input = new DocumentModelInput();
        foreach (var (task, days) in new[] { ("Discovery", "1.5"), ("Build", "3"), ("Notes", "n/a") })
        {
            var row = new DocumentRowContext();
            row.Fields["task"] = task;
            row.Fields["days"] = days;
            input.Tasks.Add(row);
        }
        var block = new DocumentBlock
        {
            Type = DocumentBlockType.RepeatingTable,
            CollectionPath = "tasks",
            Columns = [new() { Header = "Phase", Field = "task" }, new() { Header = "Days", Field = "days" }],
            TotalField = "days",
            TotalLabel = "<b>Total days</b>"
        };
        var schema = new DocumentTemplateSchema { Sections = [Section("effort", "Effort", block)] };

        var html = new DocumentHtmlRenderer().Render(schema, null, Context(new(), input)).IndexHtml;

        Assert.Contains("<tr class=\"total-row\"><td><strong>&lt;b&gt;Total days&lt;/b&gt;</strong></td><td><strong>4.5</strong></td></tr>", html);

        block.TotalField = null;
        Assert.DoesNotContain("total-row", new DocumentHtmlRenderer().Render(schema, null, Context(new(), input)).IndexHtml);
    }

    // ---- Answers from saved document content ----

    [Fact]
    public void Answers_are_read_from_document_content_and_bad_entries_dropped()
    {
        var input = new DocumentModelInput();
        DocumentTabContentProjector.Apply(
            """{ "answers": { "deliveryMode": " On-site ", "modules": ["SaaS", 5, "", "Cloud"], "bad.key": "x", "n": 3 } }""",
            input);

        Assert.Equal(["On-site"], input.Answers["deliveryMode"]);
        Assert.Equal(["SaaS", "Cloud"], input.Answers["modules"]);
        Assert.False(input.Answers.ContainsKey("bad.key"));
        Assert.Empty(input.Answers["n"]);

        var ctx = new DocumentDataResolver().ResolveFromModel(input);
        Assert.Equal("SaaS, Cloud", ctx.ResolveScalar("answers.modules"));
    }

    [Theory]
    [InlineData("""{ "a": "x", "b": ["y", "z"] }""", true)]
    [InlineData("""["a"]""", false)]
    [InlineData("""{ "a": 5 }""", false)]
    [InlineData("""{ "a": ["x", { "y": 1 }] }""", false)]
    [InlineData("""{ "Customer.Name": "x" }""", false)]
    [InlineData("""{ "1abc": "x" }""", false)]
    public void ValidateAnswers(string json, bool ok)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(ok, DocumentTabContentProjector.ValidateAnswers(doc.RootElement) is null);
    }
}
