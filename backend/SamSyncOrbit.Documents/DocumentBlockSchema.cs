using System.Text.Json;
using System.Text.Json.Serialization;

namespace SamSyncOrbit.Documents;

public static class DocumentSchemaJson
{
    public static readonly JsonSerializerOptions Default = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static DocumentTemplateSchema DeserializeTemplate(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new DocumentTemplateSchema();
        }

        return JsonSerializer.Deserialize<DocumentTemplateSchema>(json, Default) ?? new DocumentTemplateSchema();
    }

    public static string SerializeTemplate(DocumentTemplateSchema schema)
        => JsonSerializer.Serialize(schema, Default);

    public static List<DocumentBlock> DeserializeBlocks(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<DocumentBlock>>(json, Default) ?? [];
    }

    public static string SerializeBlocks(IEnumerable<DocumentBlock> blocks)
        => JsonSerializer.Serialize(blocks, Default);

    public static VisibilityRule DeserializeVisibilityRule(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new VisibilityRule();
        }

        return JsonSerializer.Deserialize<VisibilityRule>(json, Default) ?? new VisibilityRule();
    }

    public static string SerializeVisibilityRule(VisibilityRule rule)
        => JsonSerializer.Serialize(rule, Default);
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DocumentBlockType
{
    CoverPage,
    AutoToc,
    HeadingNarrative,
    KeyValueTable,
    RepeatingTable,
    KpiGrid,
    RecommendationsList,
    SignOffBlock,
    PageBreak,
    Divider,
    CustomHtml
}

public sealed class DocumentTemplateSchema
{
    public PageSettings PageSettings { get; set; } = new();
    public List<DocumentSectionInstance> Sections { get; set; } = [];
    public List<CustomFieldDefinition> CustomFields { get; set; } = [];
}

public sealed class PageSettings
{
    public string Size { get; set; } = "A4";
    public string Orientation { get; set; } = "portrait";
    public double MarginTopMm { get; set; } = 16;
    public double MarginRightMm { get; set; } = 12;
    public double MarginBottomMm { get; set; } = 18;
    public double MarginLeftMm { get; set; } = 12;
    public bool ShowHeaderLogo { get; set; } = true;
    public bool ShowFooter { get; set; } = true;
    public bool ShowPageNumbers { get; set; } = true;
}

public sealed class DocumentSectionInstance
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SectionKey { get; set; } = string.Empty;
    public string ModuleKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? LegacyTag { get; set; }
    public VisibilityRule VisibilityRule { get; set; } = new();
    /// <summary>Answer-based rule; null means the section always shows.</summary>
    public ShowWhenRule? ShowWhen { get; set; }
    public bool PageBreakBefore { get; set; }
    public bool IncludeInToc { get; set; } = true;
    /// <summary>1 to 3 numbers the heading (1, 2.1, 3.4.1) and the renderer prints it; 0 leaves headings to the blocks.</summary>
    public int Level { get; set; }
    public List<DocumentBlock> Blocks { get; set; } = [];
}

public sealed class VisibilityRule
{
    public string? WhenFlag { get; set; }
    public string? CollectionPath { get; set; }
    public int MinRows { get; set; }
    public bool NegateFlag { get; set; }
}

public sealed class CustomFieldDefinition
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string FieldType { get; set; } = "text";
    public string? DefaultValue { get; set; }
    public bool Required { get; set; }
    public List<string>? Options { get; set; }
    /// <summary>A guided question: its value is saved in the document's answers, not its custom fields.</summary>
    public bool Answer { get; set; }
    /// <summary>The questions form only asks when this matches; null means always.</summary>
    public ShowWhenRule? ShowWhen { get; set; }
}

public sealed class DocumentBlock
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DocumentBlockType Type { get; set; }
    public string? Title { get; set; }
    /// <summary>Answer-based rule; null means the block always shows.</summary>
    public ShowWhenRule? ShowWhen { get; set; }
    public string? Subtitle { get; set; }

    /// <summary>The SOW clause library id this block came from.</summary>
    public string? ClauseId { get; set; }
    /// <summary>Shown to the author in the editor only; never printed.</summary>
    public bool LegalReview { get; set; }

    // CustomHtml
    public string? HtmlContent { get; set; }

    // HeadingNarrative
    public string? BodyTemplate { get; set; }

    // CoverPage
    public string? LogoAssetKey { get; set; }
    public string? BackgroundAssetKey { get; set; }
    public List<CoverMetadataPair>? MetadataPairs { get; set; }

    // KeyValueTable
    public string? PrimaryHeaderLabel { get; set; }
    public string? ValueHeaderLabel { get; set; }
    public string? SuggestedHeaderLabel { get; set; }
    public string? RagHeaderLabel { get; set; }
    public string? CommentHeaderLabel { get; set; }
    public List<KeyValueTableRow>? Rows { get; set; }

    // RepeatingTable
    public string? CollectionPath { get; set; }
    public string? EmptyMessage { get; set; }
    public List<RepeatingTableColumn>? Columns { get; set; }
    public string? NestedCollectionPath { get; set; }
    public List<RepeatingTableColumn>? NestedColumns { get; set; }
    public string? NestedTitleTemplate { get; set; }
    public string? RowFooterTemplate { get; set; }
    /// <summary>Column field to add up into a total row (for example days of effort). Non-numbers count as 0.</summary>
    public string? TotalField { get; set; }
    public string? TotalLabel { get; set; }
    /// <summary>Rows written into the template itself, each with its own rule. Used instead of CollectionPath.</summary>
    public List<TemplateTableRow>? StaticRows { get; set; }
    /// <summary>With StaticRows: the "ref" column is numbered prefix001, prefix002... over the rows that show.</summary>
    public string? RefPrefix { get; set; }

    // KpiGrid
    public List<KpiGridItem>? Items { get; set; }

    // RecommendationsList
    public List<string>? IncludeSeverities { get; set; }

    // SignOffBlock
    public bool ShowSignatureLine { get; set; } = true;
    public string? ConsultantNameTemplate { get; set; }
    public string? ConsultantDateTemplate { get; set; }
    public string? ConsultantSignatureTemplate { get; set; }
    public string? ProjectedDaysTemplate { get; set; }
    public string? ActualDatesTemplate { get; set; }
    public string? CommentsTemplate { get; set; }

    /// <summary>False when the block's rule fails, or it has template rows and none of them show.</summary>
    public bool IsShown(IReadOnlyDictionary<string, List<string>> answers)
        => ShowWhenRule.Matches(ShowWhen, answers) &&
           (StaticRows is not { Count: > 0 } ||
            StaticRows.Any(r => r is { Band: null } && ShowWhenRule.Matches(r.ShowWhen, answers)));
}

public sealed class TemplateTableRow
{
    /// <summary>Column field to text; {{...}} tokens are filled.</summary>
    public Dictionary<string, string> Cells { get; set; } = [];
    /// <summary>When set, the row is an unnumbered sub-heading across the table.</summary>
    public string? Band { get; set; }
    /// <summary>See DocumentBlock.ClauseId and LegalReview.</summary>
    public string? ClauseId { get; set; }
    public bool LegalReview { get; set; }
    public ShowWhenRule? ShowWhen { get; set; }
}

public sealed class CoverMetadataPair
{
    public string Label { get; set; } = string.Empty;
    public string ValueTemplate { get; set; } = string.Empty;
}

public sealed class KeyValueTableRow
{
    public string Label { get; set; } = string.Empty;
    public string ValueTemplate { get; set; } = string.Empty;
    public string? SuggestedValueTemplate { get; set; }
    public string? RagField { get; set; }
    public string? CommentTemplate { get; set; }
}

public sealed class RepeatingTableColumn
{
    public string Header { get; set; } = string.Empty;
    public string Field { get; set; } = string.Empty;
    public string? Width { get; set; }
    public string? RagField { get; set; }
    public string? NestedCollectionPath { get; set; }
    public List<RepeatingTableColumn>? NestedColumns { get; set; }
    public string? Format { get; set; }
    /// <summary>Answer-based rule; null means the column always shows.</summary>
    public ShowWhenRule? ShowWhen { get; set; }
    /// <summary>Add this column up in the total row (template rows only).</summary>
    public bool Total { get; set; }
}

public sealed class KpiGridItem
{
    public string Label { get; set; } = string.Empty;
    public string ValueTemplate { get; set; } = string.Empty;
    public string? SubLabelTemplate { get; set; }
    public string? RagField { get; set; }
}
