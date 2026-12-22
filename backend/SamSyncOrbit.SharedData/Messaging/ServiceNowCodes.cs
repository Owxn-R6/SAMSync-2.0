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

    private static string? Find(IEnumerable<ServiceNowCodeMapping> mappings, string field, string label)
        => mappings.FirstOrDefault(m => m.Field == field && string.Equals(m.Label, label, StringComparison.OrdinalIgnoreCase))?.Code;
}
