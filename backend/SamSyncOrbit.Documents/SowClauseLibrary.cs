using System.Text.Json;

namespace SamSyncOrbit.Documents;

/// <summary>
/// The SOW clause library (issue #202), read from Assets/SowClauseLibrary.json: placeholder wording only, no
/// customer text and no amounts. A clause shows when its own rule passes and the SOW type is one of its types.
/// </summary>
public sealed record SowClauseLibrary(
    int Version,
    List<SowClauseLibrary.SectionInfo> Sections,
    List<SowClauseLibrary.Question> Questions,
    Dictionary<string, SowClauseLibrary.DaysRule> RequiredDays,
    List<SowClauseLibrary.Clause> Clauses)
{
    public sealed record SectionInfo(string SectionKey, string Title, string Block, string? RefPrefix, List<string>? Headers);
    public sealed record Question(string Key, string Label, string Type, List<string>? Options, string? Default, bool Required);
    public sealed record DaysRule(ShowWhenRule? ShowWhen, List<string> SowTypes);
    public sealed record Clause(
        string Id, string Category, string SectionKey, string? Body, List<string>? Cells, ShowWhenRule? ShowWhen,
        string? Variant, string Status, List<string> Sources, List<string> SowTypes, bool LegalReview);

    public const string TemplateKey = "statement-of-work-by-type";

    /// <summary>Library type key to the sow_type answer.</summary>
    public static readonly IReadOnlyDictionary<string, string> TypeNames = new Dictionary<string, string>
    {
        ["installation"] = "Installation",
        ["migration"] = "Migration",
        ["upgrade"] = "Upgrade",
        ["connectors"] = "Connectors",
        ["platform-itsm-itv"] = "Platform + ITSM/ITV"
    };

    private static readonly Lazy<SowClauseLibrary> Cached = new(() =>
    {
        using var stream = typeof(SowClauseLibrary).Assembly.GetManifestResourceStream("SamSyncOrbit.Documents.Assets.SowClauseLibrary.json")
            ?? throw new InvalidOperationException("The SOW clause library is missing from the build.");
        return JsonSerializer.Deserialize<SowClauseLibrary>(stream, DocumentSchemaJson.Default)!;
    });

    /// <summary>Shared and read only: don't change what it returns.</summary>
    public static SowClauseLibrary Load() => Cached.Value;

    private static ShowWhenRule? And(ShowWhenRule? rule, List<string> types)
    {
        if (types.Count == TypeNames.Count) return rule;
        var ofType = new ShowWhenRule { Field = "sow_type", Op = "in", Values = [.. types.Select(t => TypeNames[t])] };
        return rule is null ? ofType : new ShowWhenRule { All = [rule, ofType] };
    }

    public DocumentTemplateSchema Build()
    {
        // The cover, information table, contents, days table and signature table are the generic SOW's own.
        var generic = SowTemplate.Build();
        DocumentSectionInstance Generic(string key) => generic.Sections.Single(s => s.SectionKey == key);
        var sections = new List<DocumentSectionInstance> { Generic("sow-cover"), Generic("sow-information"), Generic("sow-toc") };

        foreach (var info in Sections)
        {
            var clauses = Clauses.Where(c => c.SectionKey == info.SectionKey).ToList();
            var blocks = new List<DocumentBlock>();
            if (info.Block == "row")
            {
                var headers = info.RefPrefix is null ? info.Headers! : ["Ref", .. info.Headers!];
                blocks.Add(new DocumentBlock
                {
                    Type = DocumentBlockType.RepeatingTable,
                    RefPrefix = info.RefPrefix,
                    Columns = headers.Select((h, i) => info.RefPrefix is null
                        ? new RepeatingTableColumn { Header = h, Field = $"c{i}" }
                        : i == 0 ? new RepeatingTableColumn { Header = h, Field = "ref", Width = "14%" }
                        : new RepeatingTableColumn { Header = h, Field = $"c{i - 1}" }).ToList(),
                    StaticRows = clauses.Select(c => new TemplateTableRow
                    {
                        ClauseId = c.Id,
                        LegalReview = c.LegalReview,
                        ShowWhen = And(c.ShowWhen, c.SowTypes),
                        Cells = c.Cells!.Select((text, i) => (text, i)).ToDictionary(x => $"c{x.i}", x => x.text)
                    }).ToList()
                });
            }
            else
            {
                blocks.AddRange(clauses.Select(c =>
                {
                    // SIG-02 describes the signature blocks, so the table itself stands in for it.
                    var block = c.Id == "SIG-02"
                        ? Generic("sow-approval").Blocks[0]
                        : new DocumentBlock { Type = DocumentBlockType.HeadingNarrative, BodyTemplate = c.Body };
                    block.ClauseId = c.Id;
                    block.LegalReview = c.LegalReview;
                    block.ShowWhen = And(c.ShowWhen, c.SowTypes);
                    return block;
                }));
            }

            // The agreement clause names the other registered details; only the VAT number needs its own line.
            if (info.SectionKey == "sow-agreement") blocks.Add(SowTemplate.VatTable(Generic("sow-agreement")));
            if (info.SectionKey == "sow-effort") blocks.Insert(1, DaysTable(Generic("sow-effort").Blocks[0]));
            sections.Add(SowTemplate.Section(info.SectionKey, info.Title, 1, null, [.. blocks]));
        }

        return new DocumentTemplateSchema
        {
            PageSettings = generic.PageSettings,
            CustomFields = Questions.Select(q =>
            {
                RequiredDays.TryGetValue(q.Key, out var days);
                return new CustomFieldDefinition
                {
                    Key = q.Key,
                    Label = q.Label,
                    FieldType = q.Type,
                    Options = q.Options,
                    DefaultValue = q.Default,
                    Required = q.Required,
                    Answer = true,
                    ShowWhen = days is null ? null : And(days.ShowWhen, days.SowTypes)
                };
            }).ToList(),
            Sections = sections
        };
    }

    // Each days row follows its question: same products, same SOW types.
    private DocumentBlock DaysTable(DocumentBlock table)
    {
        foreach (var row in table.StaticRows!)
        {
            var key = row.Cells["ih"]["{{answers.".Length..^"}}".Length];
            row.ShowWhen = And(RequiredDays[key].ShowWhen, RequiredDays[key].SowTypes);
        }
        return table;
    }
}
