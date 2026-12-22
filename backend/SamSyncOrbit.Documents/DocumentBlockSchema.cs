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
}

public sealed class DocumentBlock
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DocumentBlockType Type { get; set; }
    public string? Title { get; set; }
    /// <summary>Answer-based rule; null means the block always shows.</summary>
    public ShowWhenRule? ShowWhen { get; set; }
    public string? Subtitle { get; set; }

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
}

public sealed class KpiGridItem
{
    public string Label { get; set; } = string.Empty;
    public string ValueTemplate { get; set; } = string.Empty;
    public string? SubLabelTemplate { get; set; }
    public string? RagField { get; set; }
}
