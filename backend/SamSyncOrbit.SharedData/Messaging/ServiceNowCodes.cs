using System.Text.Json;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData.Messaging;

/// <summary>
/// Turns SAMSync's labels into ServiceNow's codes using the Admin console's table (issue #21). A label with no code is sent as it is
/// and reported as unmapped. Stored requests keep the labels, so codes filled in later apply to them too.
/// shortcut: applied where a request is shown; whoever enables sending must also apply it in the send path.
/// </summary>
public static class ServiceNowCodes
{
    public static readonly string[] Fields = ["category", "subcategory", "state", "priority"];

    public static (Dictionary<string, string> Payload, List<string> Unmapped) Apply(
        IReadOnlyDictionary<string, string> payload, IReadOnlyCollection<ServiceNowCodeMapping> mappings)
    {
        var result = new Dictionary<string, string>(payload);
        var unmapped = new List<string>();
        foreach (var field in Fields)
        {
            if (!result.TryGetValue(field, out var label) || string.IsNullOrEmpty(label)) continue;
            // A numeric priority is already ServiceNow's code
            if (field == "priority" && label.All(char.IsAsciiDigit)) continue;
            var code = Find(mappings, field, label)
                       // The payload builder renames this one state, the table is keyed on SAMSync's name
                       ?? (field == "state" && label == "Awaiting Info" ? Find(mappings, field, "Awaiting Customer") : null);
            if (code is null) unmapped.Add($"{field}: {label}");
            else result[field] = code;
        }
        return (result, unmapped);
    }

    /// <summary>The same for a stored payload. Anything that isn't a flat object of text is left alone.</summary>
    public static (string Json, List<string> Unmapped) Apply(string json, IReadOnlyCollection<ServiceNowCodeMapping> mappings)
    {
        try
        {
            if (JsonSerializer.Deserialize<Dictionary<string, string>>(json) is not { } payload) return (json, []);
            var (mapped, unmapped) = Apply(payload, mappings);
            return (JsonSerializer.Serialize(mapped), unmapped);
        }
        catch (JsonException)
        {
            return (json, []);
        }
    }

    /// <summary>
    /// The priority and state codes in ServiceNow case records as the connector stored them, so nobody has to type them.
    /// A label seen with two codes is left out and named in Unclear: which one is right isn't ours to guess.
    /// </summary>
    public static (List<ServiceNowCodeMapping> Mappings, List<string> Unclear) FoundIn(IEnumerable<string> caseRecords)
    {
        var seen = new HashSet<(string Field, string Label, string Code)>();
        foreach (var record in caseRecords)
        {
            try
            {
                using var doc = JsonDocument.Parse(record);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                foreach (var field in new[] { "priority", "state" })
                {
                    if (!doc.RootElement.TryGetProperty(field, out var f) || f.ValueKind != JsonValueKind.Object) continue;
                    var (code, label) = (Text(f, "value"), Text(f, "display_value"));
                    // With no name of its own the code says nothing
                    if (code == "" || label == "" || label == code) continue;
                    // The one state SAMSync names differently (see Apply)
                    seen.Add((field, field == "state" && label == "Awaiting Info" ? "Awaiting Customer" : label, code));
                }
            }
            catch (JsonException)
            {
                // Not a record the connector wrote
            }
        }

        var labels = seen.GroupBy(s => (s.Field, Label: s.Label.ToLowerInvariant())).ToList();
        return (labels.Where(g => g.Select(s => s.Code).Distinct().Count() == 1).Select(g => g.First())
                    .Select(s => new ServiceNowCodeMapping { Field = s.Field, Label = s.Label, Code = s.Code })
                    .OrderBy(m => m.Field, StringComparer.Ordinal).ThenBy(m => m.Code.Length).ThenBy(m => m.Code, StringComparer.Ordinal).ToList(),
                labels.Where(g => g.Select(s => s.Code).Distinct().Count() > 1).Select(g => $"{g.Key.Field}: {g.First().Label}")
                    .Order(StringComparer.Ordinal).ToList());

        static string Text(JsonElement obj, string name)
            => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
    }

    private static string? Find(IEnumerable<ServiceNowCodeMapping> mappings, string field, string label)
        => mappings.FirstOrDefault(m => m.Field == field && string.Equals(m.Label, label, StringComparison.OrdinalIgnoreCase))?.Code;
}
