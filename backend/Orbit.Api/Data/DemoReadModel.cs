using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Orbit.Api.Data;

/// <summary>
/// The read side of ORBIT while its connectors (Snow Atlas, Snow License Manager, Aternity, ServiceNow, Graph) are stubbed.
/// Serves the responses captured from the PowerShell build's demo mode (DemoData/*.json: fictional customers only),
/// so every screen has realistic data. When a connector is ported, its routes move to a real read model.
/// </summary>
public interface IOrbitReadModel
{
    string SourceName => "sample-data";

    /// <summary>A fresh copy of the response for GET /api/{route}?{query}, or null when there isn't one.</summary>
    JsonNode? Get(string route, IQueryCollection query);

    Task<JsonNode?> GetAsync(string route, IQueryCollection query, CancellationToken ct = default)
        => Task.FromResult(Get(route, query));

    DateTimeOffset CapturedAt { get; }
}

public sealed partial class DemoReadModel : IOrbitReadModel
{
    private const string NoQuery = "_";
    private readonly Dictionary<string, Dictionary<string, string>> _routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _clock;

    public DateTimeOffset CapturedAt { get; }

    public DemoReadModel(IWebHostEnvironment env, TimeProvider clock, ILogger<DemoReadModel> logger)
        : this(Path.Combine(env.ContentRootPath, "DemoData"), clock, logger) { }

    internal DemoReadModel(string folder, TimeProvider clock, ILogger logger)
    {
        _clock = clock;
        CapturedAt = clock.GetUtcNow();
        if (!Directory.Exists(folder))
        {
            logger.LogWarning("ORBIT demo data folder {Folder} is missing; read routes will return 404.", folder);
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (name == "_meta")
            {
                if (doc.RootElement.TryGetProperty("capturedAt", out var at) && at.TryGetDateTimeOffset(out var when)) CapturedAt = when;
                continue;
            }

            var byQuery = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in doc.RootElement.EnumerateObject()) byQuery[NormaliseQuery(p.Name)] = p.Value.GetRawText();
            _routes[name.Replace('.', '/')] = byQuery;
        }

        logger.LogInformation("ORBIT demo data: {Routes} routes, captured {CapturedAt:o}.", _routes.Count, CapturedAt);
    }

    public JsonNode? Get(string route, IQueryCollection query)
    {
        if (!_routes.TryGetValue(route.Trim('/'), out var byQuery)) return null;

        var key = NormaliseQuery(string.Join('&', query
            .Where(q => q.Key != "k" && q.Key != "_")   // the PowerShell build's access key and cache-busters are not part of the data
            .Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value.ToString())}")));

        if (!byQuery.TryGetValue(key, out var raw) && !byQuery.TryGetValue(NoQuery, out raw)) return null;

        var node = JsonNode.Parse(raw);
        ShiftDates(node, _clock.GetUtcNow() - CapturedAt);
        return node;
    }

    /// <summary>"b=2&amp;a=1" and "a=1&amp;b=2" are the same request; escaping is made consistent.</summary>
    internal static string NormaliseQuery(string query)
    {
        if (string.IsNullOrEmpty(query) || query == NoQuery) return NoQuery;
        var parts = query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p =>
            {
                var i = p.IndexOf('=');
                var k = Uri.UnescapeDataString(i < 0 ? p : p[..i]);
                var v = i < 0 ? string.Empty : Uri.UnescapeDataString(p[(i + 1)..].Replace('+', ' '));
                return (k, v);
            })
            .OrderBy(x => x.k, StringComparer.Ordinal)
            .Select(x => $"{Uri.EscapeDataString(x.k)}={Uri.EscapeDataString(x.v)}");
        var joined = string.Join('&', parts);
        return joined.Length == 0 ? NoQuery : joined;
    }

    /// <summary>Moves every date in the sample data forward by the time since it was captured, so "38 minutes ago" stays true.</summary>
    internal static void ShiftDates(JsonNode? node, TimeSpan by)
    {
        if (node is null || by <= TimeSpan.Zero) return;
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).ToList())
                {
                    var child = o[key];
                    if (child is JsonValue v && v.TryGetValue<string>(out var s)) { var shifted = Shift(s, by); if (shifted is not null) o[key] = shifted; }
                    else ShiftDates(child, by);
                }
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    if (a[i] is JsonValue v && v.TryGetValue<string>(out var s)) { var shifted = Shift(s, by); if (shifted is not null) a[i] = shifted; }
                    else ShiftDates(a[i], by);
                }
                break;
        }
    }

    private static string? Shift(string s, TimeSpan by)
    {
        if (s.Length < 10 || s.Length > 40 || !char.IsDigit(s[0])) return null;
        if (DateOnlyPattern().IsMatch(s))
        {
            return DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.AddDays((int)Math.Round(by.TotalDays)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null;
        }
        if (!IsoPattern().IsMatch(s)) return null;
        if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)) return null;
        var moved = t.Add(by);
        return s.EndsWith('Z') ? moved.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture) : moved.ToString("o", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DateOnlyPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})?$")]
    private static partial Regex IsoPattern();
}
