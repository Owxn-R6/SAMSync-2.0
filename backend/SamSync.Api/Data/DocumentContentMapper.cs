using System.Text.Json;
using System.Text.Json.Nodes;
using SamSync.Api.Models;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

/// <summary>
/// Moves the document tab content between the API model (<see cref="SamDocument.Content"/>,
/// which holds the frontend's top-level tab fields) and the JSON columns on samsync.documents
/// that the document generator already reads (signoff_json, assessment_metrics_json,
/// currencies_json, agents_json). Healthcheck advice goes to samsync.document_recommendations.
/// Only the keys listed here are stored; anything else the client sends is dropped.
/// </summary>
public static class DocumentContentMapper
{
    /// <summary>Largest tab content a single save may carry, in bytes of JSON.</summary>
    public const int MaxContentBytes = 512 * 1024;

    /// <summary>Most healthcheck advice items a document may hold.</summary>
    public const int MaxRecommendations = 200;

    public const string RecommendationsKey = "recommendations";
    public const string CurrenciesKey = "currencies";
    public const string AgentsKey = "agents";
    public const string OverviewInventoriedDevicesKey = "overviewInventoriedDevices";
    public const string SmaccSettingsKey = "smaccSettings";

    /// <summary>Sign-off tab fields, stored in signoff_json.</summary>
    public static readonly IReadOnlyList<string> SignoffKeys =
    [
        "orderReference",
        "purchaseOrderNumber",
        "scopeOfWorkName",
        "detailsOfWork",
        "generatedFileName",
        "projectTasks"
    ];

    /// <summary>Customer overview, settings and contact import fields, stored in assessment_metrics_json.</summary>
    public static readonly IReadOnlyList<string> AssessmentKeys =
    [
        "overviewLicensedDevices",
        "overviewRenewalDate",
        "overviewSupportCases12M",
        SmaccSettingsKey,
        "atlasSettings",
        "contactImports",
        DocumentTabContentProjector.TemplateFieldsKey,
        DocumentTabContentProjector.AnswersKey
    ];

    private static readonly HashSet<string> AllowedKeys = new(
        SignoffKeys.Concat(AssessmentKeys).Concat([RecommendationsKey, CurrenciesKey, AgentsKey, OverviewInventoriedDevicesKey]),
        StringComparer.Ordinal);

    /// <summary>Returns a validation error for content that is too large, or null when it is fine.</summary>
    public static string? Validate(SamDocument doc)
    {
        if (doc.Content is null || doc.Content.Count == 0) return null;

        var stored = doc.Content.Where(kv => AllowedKeys.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(stored).Length;
        if (bytes > MaxContentBytes)
        {
            return $"Document content is {bytes / 1024} KB, which is over the {MaxContentBytes / 1024} KB limit.";
        }

        if (doc.Content.TryGetValue(RecommendationsKey, out var recs) &&
            recs.ValueKind == JsonValueKind.Array &&
            recs.GetArrayLength() > MaxRecommendations)
        {
            return $"A document can hold at most {MaxRecommendations} healthcheck advice items.";
        }

        if (doc.Content.TryGetValue(DocumentTabContentProjector.TemplateFieldsKey, out var fields) &&
            fields.ValueKind != JsonValueKind.Null)
        {
            var error = DocumentTabContentProjector.ValidateTemplateFields(fields);
            if (error is not null) return error;
        }

        if (doc.Content.TryGetValue(DocumentTabContentProjector.AnswersKey, out var answers) &&
            answers.ValueKind != JsonValueKind.Null)
        {
            var error = DocumentTabContentProjector.ValidateAnswers(answers);
            if (error is not null) return error;
        }

        return null;
    }

    /// <summary>
    /// The frontend edits inventoried devices and the portal URL under different names
    /// (overviewInventoriedDevices and smaccSettings.portalUrl). Copy them onto the
    /// typed properties so the existing columns are saved.
    /// </summary>
    public static void NormalizeAliases(SamDocument doc)
    {
        if (doc.Content is null) return;

        if (doc.Content.TryGetValue(OverviewInventoriedDevicesKey, out var inv) &&
            inv.ValueKind == JsonValueKind.Number &&
            inv.TryGetInt32(out var devices))
        {
            doc.InventoriedDevices = devices;
        }

        if (doc.Content.TryGetValue(SmaccSettingsKey, out var smacc) && smacc.ValueKind == JsonValueKind.Object)
        {
            if (smacc.TryGetProperty("portalUrl", out var url) && url.ValueKind == JsonValueKind.String)
            {
                doc.PortalUrl = url.GetString() ?? string.Empty;
            }
            if (smacc.TryGetProperty("portalAuthMethod", out var auth) &&
                auth.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(auth.GetString()))
            {
                doc.PortalAuthMethod = auth.GetString()!;
            }
        }
    }

    /// <summary>
    /// Writes the tab content onto the entity. A column is only changed when the payload
    /// carries at least one of its keys, so a client that leaves the tabs out (an older
    /// frontend, or a script that only renames a document) doesn't wipe them.
    /// </summary>
    public static void ApplyToEntity(SamDocument doc, SamDocumentEntity entity)
    {
        var content = doc.Content;
        if (content is null || content.Count == 0) return;

        entity.SignoffJson = MergeObject(entity.SignoffJson, content, SignoffKeys);
        entity.AssessmentMetricsJson = MergeObject(entity.AssessmentMetricsJson, content, AssessmentKeys);

        if (content.TryGetValue(CurrenciesKey, out var currencies) && currencies.ValueKind == JsonValueKind.Array)
        {
            entity.CurrenciesJson = WithCurrencyAliases(currencies).ToJsonString();
        }

        if (content.TryGetValue(AgentsKey, out var agents) && agents.ValueKind == JsonValueKind.Array)
        {
            entity.AgentsJson = agents.GetRawText();
        }
    }

    /// <summary>
    /// The healthcheck advice items in the payload, or null when the payload has none
    /// (meaning: leave the stored items alone).
    /// </summary>
    public static List<RecommendationInput>? ReadRecommendations(SamDocument doc)
    {
        if (doc.Content is null ||
            !doc.Content.TryGetValue(RecommendationsKey, out var recs) ||
            recs.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<RecommendationInput>();
        foreach (var el in recs.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            var severity = GetString(el, "severity");
            var comment = GetString(el, "comment");
            var title = GetString(el, "title");
            if (string.IsNullOrWhiteSpace(comment) && string.IsNullOrWhiteSpace(title)) continue;

            list.Add(new RecommendationInput(
                string.IsNullOrWhiteSpace(severity) ? "ENHANCED UTILISATION OPPORTUNITIES" : severity.Trim(),
                string.IsNullOrWhiteSpace(title) ? DeriveTitle(comment) : title.Trim(),
                comment.Trim()));
        }
        return list;
    }

    /// <summary>Builds the content the frontend expects from the stored columns.</summary>
    public static Dictionary<string, JsonElement> ToContent(
        SamDocumentEntity entity,
        IEnumerable<SamDocumentRecommendation> recommendations)
    {
        var content = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        CopyKeys(entity.SignoffJson, SignoffKeys, content);
        CopyKeys(entity.AssessmentMetricsJson, AssessmentKeys, content);

        content[OverviewInventoriedDevicesKey] = JsonSerializer.SerializeToElement(entity.InventoriedDevices);

        var currencies = ParseArray(entity.CurrenciesJson);
        if (currencies is not null) content[CurrenciesKey] = currencies.Value;

        var agents = ParseArray(entity.AgentsJson);
        if (agents is not null) content[AgentsKey] = agents.Value;

        var recs = recommendations
            .OrderBy(r => r.SortOrder)
            .Select(r => new { id = r.Id.ToString(), severity = r.Severity, title = r.Title, comment = r.Comment })
            .ToList();
        content[RecommendationsKey] = JsonSerializer.SerializeToElement(recs);

        // Keep the portal URL the details form shows in step with the column.
        if (content.TryGetValue(SmaccSettingsKey, out var smacc) && smacc.ValueKind == JsonValueKind.Object)
        {
            var node = JsonNode.Parse(smacc.GetRawText())!.AsObject();
            node["portalUrl"] = entity.PortalUrl ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(entity.PortalAuthMethod)) node["portalAuthMethod"] = entity.PortalAuthMethod;
            content[SmaccSettingsKey] = JsonSerializer.SerializeToElement(node);
        }

        return content;
    }

    /// <summary>Keeps only the keys this mapper stores (for the in-memory repository).</summary>
    public static Dictionary<string, JsonElement>? FilterAllowed(Dictionary<string, JsonElement>? content)
        => content?.Where(kv => AllowedKeys.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    private static string MergeObject(string? existingJson, Dictionary<string, JsonElement> content, IReadOnlyList<string> keys)
    {
        var present = keys.Where(content.ContainsKey).ToList();
        if (present.Count == 0) return string.IsNullOrWhiteSpace(existingJson) ? "{}" : existingJson;

        JsonObject obj;
        try
        {
            obj = JsonNode.Parse(string.IsNullOrWhiteSpace(existingJson) ? "{}" : existingJson) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            obj = new JsonObject();
        }

        foreach (var key in present)
        {
            obj[key] = JsonNode.Parse(content[key].GetRawText());
        }
        return obj.ToJsonString();
    }

    /// <summary>
    /// The generator reads currency rows as name/description/rate/base/rag. Add those
    /// alongside the frontend's names so the PDF shows the same values as the tab.
    /// </summary>
    private static JsonArray WithCurrencyAliases(JsonElement currencies)
    {
        var arr = new JsonArray();
        foreach (var el in currencies.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            var obj = JsonNode.Parse(el.GetRawText())!.AsObject();
            if (el.TryGetProperty("isBaseCurrency", out var isBase) &&
                (isBase.ValueKind == JsonValueKind.True || isBase.ValueKind == JsonValueKind.False))
            {
                obj["base"] = isBase.GetBoolean() ? "Yes" : "No";
            }
            if (el.TryGetProperty("healthcheckState", out var rag) && rag.ValueKind == JsonValueKind.String)
            {
                obj["rag"] = rag.GetString();
            }
            arr.Add(obj);
        }
        return arr;
    }

    private static void CopyKeys(string? json, IReadOnlyList<string> keys, Dictionary<string, JsonElement> target)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var key in keys)
            {
                if (doc.RootElement.TryGetProperty(key, out var value))
                {
                    target[key] = value.Clone();
                }
            }
        }
        catch (JsonException)
        {
            // A malformed column is treated as empty.
        }
    }

    private static JsonElement? ParseArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string GetString(JsonElement el, string name)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static string DeriveTitle(string comment)
    {
        var text = comment.Trim();
        var cut = text.IndexOfAny(['.', ':', '\n']);
        if (cut > 0) text = text[..cut];
        return text.Length <= 80 ? text : text[..77].TrimEnd() + "...";
    }
}

public sealed record RecommendationInput(string Severity, string Title, string Comment);
