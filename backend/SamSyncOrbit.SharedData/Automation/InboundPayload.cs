using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SamSyncOrbit.SharedData.Automation;

/// <summary>
/// Issue #292: the payload of an "API call" rule. The pasted sample (conditions_json.sample) is the expected shape
/// and names the fields "payload.a.b" that conditions and {{payload.a.b}} text can use.
/// </summary>
public static partial class InboundPayload
{
    public const string Trigger = "Api";
    public const int MaxBytes = 256 * 1024;

    public static JsonElement? Sample(string? conditionsJson)
    {
        if (string.IsNullOrWhiteSpace(conditionsJson)) return null;
        using var doc = JsonDocument.Parse(conditionsJson);
        return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("sample", out var s)
            && s.ValueKind == JsonValueKind.Object ? s.Clone() : null;
    }

    public static Dictionary<string, RuleFilter.Kind> Fields(JsonElement? sample)
        => Values(sample).Where(v => v.Value is not null).ToDictionary(v => v.Key, v => v.Value switch
        {
            bool => RuleFilter.Kind.Bool,
            double => RuleFilter.Kind.Number,
            _ => RuleFilter.Kind.Text
        }, StringComparer.Ordinal);

    /// <summary>The single values of a payload; lists are left out.</summary>
    public static Dictionary<string, object?> Values(JsonElement? payload)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (payload is { ValueKind: JsonValueKind.Object } root) Walk(root, "payload");
        return values;

        void Walk(JsonElement obj, string prefix)
        {
            foreach (var p in obj.EnumerateObject())
            {
                var key = $"{prefix}.{p.Name}";
                switch (p.Value.ValueKind)
                {
                    case JsonValueKind.Object: Walk(p.Value, key); break;
                    case JsonValueKind.String: values[key] = p.Value.GetString(); break;
                    case JsonValueKind.Number: values[key] = p.Value.GetDouble(); break;
                    case JsonValueKind.True or JsonValueKind.False: values[key] = p.Value.GetBoolean(); break;
                    case JsonValueKind.Null: values[key] = null; break;
                }
            }
        }
    }

    /// <summary>Null when the payload has everything the sample has, with the same types. Extra fields are allowed.</summary>
    public static string? ShapeError(JsonElement sample, JsonElement payload, string path = "payload")
    {
        if (sample.ValueKind == JsonValueKind.Null) return null;
        if (Name(sample) != Name(payload)) return $"'{path}' must be {Name(sample)}.";
        if (sample.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in sample.EnumerateObject())
        {
            if (!payload.TryGetProperty(p.Name, out var value)) return $"'{path}.{p.Name}' is missing.";
            if (ShapeError(p.Value, value, $"{path}.{p.Name}") is { } error) return error;
        }
        return null;

        static string Name(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Object => "an object",
            JsonValueKind.Array => "a list",
            JsonValueKind.String => "text",
            JsonValueKind.Number => "a number",
            JsonValueKind.True or JsonValueKind.False => "true or false",
            _ => "empty"
        };
    }

    /// <summary>The actions with {{payload.x}} filled into each title and message. One pass: values are never re-read.</summary>
    public static string Render(string actionsJson, JsonElement? payload) => Render(actionsJson, Values(payload));

    /// <summary>The actions with {{field}} filled into each title and message (issue #30: event rules use the record's fields).</summary>
    public static string Render(string actionsJson, IReadOnlyDictionary<string, object?> values)
    {
        var actions = JsonNode.Parse(actionsJson)!.AsArray();
        foreach (var action in actions.OfType<JsonObject>())
        {
            foreach (var (key, max) in new[] { ("title", 200), ("message", 2000) })
            {
                if (action[key]?.GetValueKind() != JsonValueKind.String) continue;
                var text = Placeholder().Replace(action[key]!.GetValue<string>(), m =>
                    Convert.ToString(values.GetValueOrDefault(m.Groups[1].Value), System.Globalization.CultureInfo.InvariantCulture) ?? "");
                action[key] = text.Length > max ? text[..max] : text;
            }
        }
        return actions.ToJsonString();
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z][^{}\s]*)\s*\}\}")]
    private static partial Regex Placeholder();
}
