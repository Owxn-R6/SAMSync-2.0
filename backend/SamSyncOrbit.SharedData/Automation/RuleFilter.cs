using System.Text.Json;

namespace SamSyncOrbit.SharedData.Automation;

/// <summary>
/// Issue #292: the "If" of a rule, stored as conditions_json.filter:
/// {"op":"and"|"or","items":[{"field":"workType","operator":"eq","value":"Upgrade"}, {nested group}]}.
/// Anything it cannot evaluate throws, so a broken filter stops the run instead of acting on every record.
/// </summary>
public static class RuleFilter
{
    public enum Kind { Text, Number, Bool }

    public static readonly IReadOnlyDictionary<string, Kind> Renewal = Fields(
        ("customer", Kind.Text), ("billingSchedule", Kind.Text), ("licenseCount", Kind.Number),
        ("daysOverdue", Kind.Number), ("isNoticeServed", Kind.Bool));

    public static readonly IReadOnlyDictionary<string, Kind> Project = Fields(
        ("customer", Kind.Text), ("workType", Kind.Text), ("status", Kind.Text),
        ("isChargeable", Kind.Bool), ("isInvoiced", Kind.Bool));

    public static readonly IReadOnlyDictionary<string, Kind> Escalation = Fields(
        ("customer", Kind.Text), ("kind", Kind.Text), ("priority", Kind.Text), ("source", Kind.Text),
        ("owner", Kind.Text), ("daysIdle", Kind.Number));

    private static Dictionary<string, Kind> Fields(params (string, Kind)[] fields)
        => fields.ToDictionary(f => f.Item1, f => f.Item2, StringComparer.Ordinal);

    /// <summary>The filter inside a conditions object, or null when the rule has none.</summary>
    public static JsonElement? Read(string? conditionsJson)
    {
        if (string.IsNullOrWhiteSpace(conditionsJson)) return null;
        using var doc = JsonDocument.Parse(conditionsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (string.Equals(prop.Name, "filter", StringComparison.OrdinalIgnoreCase)) return prop.Value.Clone();
        }
        return null;
    }

    /// <summary>Null when valid for records with these fields, else what is wrong.</summary>
    public static string? Validate(JsonElement node, IReadOnlyDictionary<string, Kind> fields)
    {
        var count = 0;
        return Check(node, fields, 1, ref count);
    }

    private static string? Check(JsonElement node, IReadOnlyDictionary<string, Kind> fields, int depth, ref int count)
    {
        if (node.ValueKind != JsonValueKind.Object) return "Each condition must be an object.";
        if (node.TryGetProperty("items", out var items))
        {
            var op = Text(node, "op");
            if (op is not ("and" or "or")) return "A condition group must use 'and' or 'or'.";
            if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0) return "A condition group needs at least one condition.";
            if (depth > 3) return "Condition groups can only be nested three deep.";
            foreach (var item in items.EnumerateArray())
            {
                if (Check(item, fields, depth + 1, ref count) is { } error) return error;
            }
            return null;
        }

        if (++count > 20) return "A rule can have at most 20 conditions.";
        var field = Text(node, "field");
        if (field is null || !fields.TryGetValue(field, out var kind)) return $"'{field}' is not a field this action can filter on.";
        var operation = Text(node, "operator");
        var allowed = kind switch
        {
            Kind.Number => operation is "eq" or "ne" or "gt" or "gte" or "lt" or "lte",
            Kind.Text => operation is "eq" or "ne" or "contains",
            _ => operation is "eq"
        };
        if (!allowed) return $"'{operation}' cannot be used with '{field}'.";
        if (!node.TryGetProperty("value", out var value)) return $"'{field}' needs a value.";
        var typed = kind switch
        {
            Kind.Number => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out _),
            Kind.Text => value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 200 },
            _ => value.ValueKind is JsonValueKind.True or JsonValueKind.False
        };
        return typed ? null : $"'{field}' has a value of the wrong type.";
    }

    /// <summary>True when there is no filter, or the record matches it.</summary>
    public static bool Matches(JsonElement? filter, IReadOnlyDictionary<string, Kind> fields, IReadOnlyDictionary<string, object?> record)
    {
        if (filter is not { } node) return true;
        if (Validate(node, fields) is { } error) throw new InvalidOperationException($"The rule's conditions cannot be evaluated. {error}");
        return Evaluate(node, record);
    }

    private static bool Evaluate(JsonElement node, IReadOnlyDictionary<string, object?> record)
    {
        if (node.TryGetProperty("items", out var items))
        {
            return Text(node, "op") == "and"
                ? items.EnumerateArray().All(i => Evaluate(i, record))
                : items.EnumerateArray().Any(i => Evaluate(i, record));
        }

        var operation = Text(node, "operator");
        var value = node.GetProperty("value");
        switch (record.GetValueOrDefault(Text(node, "field")!))
        {
            case bool b:
                return b == value.GetBoolean();
            case int or double:
                var n = Convert.ToDouble(record[Text(node, "field")!]);
                var target = value.GetDouble();
                return operation switch
                {
                    "eq" => n == target,
                    "ne" => n != target,
                    "gt" => n > target,
                    "gte" => n >= target,
                    "lt" => n < target,
                    _ => n <= target
                };
            case var other:
                var text = other as string ?? string.Empty;
                var wanted = value.GetString()!.Trim();
                return operation switch
                {
                    "eq" => text.Equals(wanted, StringComparison.OrdinalIgnoreCase),
                    "ne" => !text.Equals(wanted, StringComparison.OrdinalIgnoreCase),
                    _ => text.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                };
        }
    }

    private static string? Text(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
