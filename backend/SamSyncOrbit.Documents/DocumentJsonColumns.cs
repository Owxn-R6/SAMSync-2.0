using System.Text.Json;

namespace SamSyncOrbit.Documents;

/// <summary>Reads the JSON columns and tab content saved on a document. Malformed JSON is treated as empty.</summary>
internal static class DocumentJsonColumns
{
    public static void MergeFlagsFromJson(string? json, Dictionary<string, bool> target)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.True)
                {
                    target[prop.Name] = true;
                }
                else if (prop.Value.ValueKind == JsonValueKind.False)
                {
                    target[prop.Name] = false;
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }
    }

    public static void MergeDictionaryFromJson(string? json, Dictionary<string, string> target)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                // Nested tab content (smaccSettings, projectTasks ...) is mapped onto tags by
                // DocumentTabContentProjector; copying it here would print raw JSON.
                if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    continue;
                }

                target[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.Number => prop.Value.GetRawText(),
                    JsonValueKind.True => "Enabled",
                    JsonValueKind.False => "Disabled",
                    JsonValueKind.Null => string.Empty,
                    _ => prop.Value.GetRawText()
                };
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }
    }

    public static void MergeCurrenciesFromJson(string? json, List<DocumentRowContext> target)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var row = new DocumentRowContext();
                var name = GetJsonString(el, "name") ?? GetJsonString(el, "currencyName") ?? string.Empty;
                var desc = GetJsonString(el, "description") ?? GetJsonString(el, "currencyDescription") ?? string.Empty;
                var rate = GetJsonString(el, "rate") ?? GetJsonString(el, "currencyRate") ?? string.Empty;
                var isBase = GetJsonString(el, "base") ?? GetJsonString(el, "isBase") ?? GetJsonString(el, "currencyBase") ?? string.Empty;
                var rag = GetJsonString(el, "rag") ?? GetJsonString(el, "currencyRag") ?? "Green";
                var comment = GetJsonString(el, "comment") ?? string.Empty;

                row.Fields["Document_CurrencyName"] = name;
                row.Fields["name"] = name;
                row.Fields["Document_CurrencyDescription"] = desc;
                row.Fields["description"] = desc;
                row.Fields["Document_CurrencyRate"] = rate;
                row.Fields["rate"] = rate;
                row.Fields["Document_CurrencyBase"] = isBase;
                row.Fields["base"] = isBase;
                row.Fields["Document_CurrencyRAG"] = rag;
                row.Fields["rag"] = rag;
                row.Fields["Document_Comment"] = comment;
                row.Fields["comment"] = comment;
                target.Add(row);
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }
    }

    public static void MergeAgentsFromJson(string? json, List<DocumentRowContext> rows, Dictionary<string, string> scalars)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                AddAgentRows(doc.RootElement, rows);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if ((prop.Name.Equals("rows", StringComparison.OrdinalIgnoreCase) ||
                         prop.Name.Equals("agents", StringComparison.OrdinalIgnoreCase)) &&
                        prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        AddAgentRows(prop.Value, rows);
                    }
                    else if (prop.Value.ValueKind == JsonValueKind.String || prop.Value.ValueKind == JsonValueKind.Number)
                    {
                        scalars[prop.Name] = prop.Value.ToString();
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }
    }

    public static void AddAgentRows(JsonElement arr, List<DocumentRowContext> rows)
    {
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            var row = new DocumentRowContext();
            foreach (var prop in el.EnumerateObject())
            {
                row.Fields[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? string.Empty
                    : prop.Value.GetRawText();
            }
            DocumentTabContentProjector.AddAgentAliases(row);
            rows.Add(row);
        }
    }

    public static HashSet<Guid> ParseGuidSet(string? json)
    {
        var set = new HashSet<Guid>();
        if (string.IsNullOrWhiteSpace(json)) return set;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return set;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String && Guid.TryParse(el.GetString(), out var g))
                {
                    set.Add(g);
                }
            }
        }
        catch (JsonException)
        {
            // Ignore
        }
        return set;
    }

    public static string? GetJsonString(JsonElement el, string propName)
    {
        foreach (var p in el.EnumerateObject())
        {
            if (p.Name.Equals(propName, StringComparison.OrdinalIgnoreCase))
            {
                return p.Value.ValueKind == JsonValueKind.String
                    ? p.Value.GetString()
                    : p.Value.ValueKind == JsonValueKind.Null ? null : p.Value.GetRawText();
            }
        }
        return null;
    }

    /// <summary>See <see cref="DocumentDataResolver.ApplyTabContent"/>.</summary>
    public static void ApplyTabContent(DocumentModelInput input, string? contentJson)
    {
        if (string.IsNullOrWhiteSpace(contentJson)) return;
        try
        {
            using var doc = JsonDocument.Parse(contentJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            if (root.TryGetProperty("currencies", out var currencies) && currencies.ValueKind == JsonValueKind.Array)
            {
                input.Currencies.Clear();
                MergeCurrenciesFromJson(currencies.GetRawText(), input.Currencies);
            }

            if (root.TryGetProperty("agents", out var agents) && agents.ValueKind == JsonValueKind.Array)
            {
                input.Agents.Clear();
                AddAgentRows(agents, input.Agents);
            }

            if (root.TryGetProperty("recommendations", out var recs) && recs.ValueKind == JsonValueKind.Array)
            {
                input.Recommendations.Clear();
                var order = 0;
                foreach (var r in recs.EnumerateArray())
                {
                    if (r.ValueKind != JsonValueKind.Object) continue;
                    var comment = GetJsonString(r, "comment") ?? string.Empty;
                    var title = GetJsonString(r, "title") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(comment) && string.IsNullOrWhiteSpace(title)) continue;
                    input.Recommendations.Add(new RecommendationItem
                    {
                        Severity = DocumentDataResolver.NormalizeSeverity(GetJsonString(r, "severity")),
                        Title = title,
                        Comment = comment,
                        SortOrder = order++
                    });
                }
            }

            DocumentTabContentProjector.Apply(root, input);
        }
        catch (JsonException)
        {
            // Malformed content is treated as empty.
        }
        input.LicenseCompleteness = DocumentDataResolver.ComputeLicenseCompleteness(input.InventoriedDevices, input.LicensedDevices);
    }
}
