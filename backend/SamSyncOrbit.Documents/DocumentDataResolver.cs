using System.Globalization;
using SamSyncOrbit.SharedData;

namespace SamSyncOrbit.Documents;

/// <summary>
/// Resolves the data a document template prints: loads it (<see cref="DocumentModelLoader"/>),
/// builds the render context (<see cref="DocumentContextBuilder"/>), then applies request overrides.
/// </summary>
public sealed class DocumentDataResolver
{
    public static IReadOnlyList<string> AllLegacyFieldTags => DocumentVariableCatalog.AllLegacyFieldTags;
    public static IReadOnlyList<string> AllLegacySectionTags => DocumentVariableCatalog.AllLegacySectionTags;

    public async Task<DocumentRenderContext> ResolveAsync(
        PlatformDbContext db,
        DocumentResolveRequest request,
        CancellationToken ct = default,
        PlatformDbContext? referenceDb = null)
    {
        var input = await DocumentModelLoader.LoadAsync(db, request, ct, referenceDb);
        var ctx = ResolveFromModel(input);
        ApplyOverrides(ctx, request);
        return ctx;
    }

    public DocumentRenderContext ResolveFromModel(DocumentModelInput input) => DocumentContextBuilder.Build(input);

    public static VariableCatalog GetVariableCatalog() => DocumentVariableCatalog.Build();

    public static DocumentModelInput CreateSampleModelInput(string sourceApp = "samsync") => DocumentSampleData.Create(sourceApp);

    /// <summary>
    /// Applies document tab content held as one JSON object with the frontend's top-level
    /// keys (the in-memory store keeps it this way). The database path reads the same keys
    /// from the separate columns in <see cref="ResolveAsync"/>.
    /// </summary>
    public static void ApplyTabContent(DocumentModelInput input, string? contentJson)
        => DocumentJsonColumns.ApplyTabContent(input, contentJson);

    private static void ApplyOverrides(DocumentRenderContext ctx, DocumentResolveRequest request)
    {
        if (request.CustomFieldsOverride is not null)
        {
            foreach (var kv in request.CustomFieldsOverride)
            {
                ctx.CustomFields[kv.Key] = kv.Value;
                ctx.Scalars[$"custom.{kv.Key}"] = kv.Value;
                ctx.Scalars[kv.Key] = kv.Value;
            }
        }

        if (request.FlagsOverride is not null)
        {
            foreach (var kv in request.FlagsOverride)
            {
                ctx.Flags[kv.Key] = kv.Value;
            }
        }
    }

    /// <summary>Licensed devices as a share of inventoried devices, or empty when either is unknown.</summary>
    public static string ComputeLicenseCompleteness(int inventoriedDevices, int licensedDevices)
    {
        if (inventoriedDevices <= 0 || licensedDevices <= 0) return string.Empty;
        var percent = Math.Min(100m, Math.Round(licensedDevices * 100m / inventoriedDevices, MidpointRounding.AwayFromZero));
        return percent.ToString("0", CultureInfo.InvariantCulture) + "%";
    }

    public static string NormalizeSeverity(string? severity)
    {
        if (string.IsNullOrWhiteSpace(severity)) return "Medium";
        if (severity.Contains("high", StringComparison.OrdinalIgnoreCase) ||
            severity.Contains("priority", StringComparison.OrdinalIgnoreCase) ||
            severity.Equals("Red", StringComparison.OrdinalIgnoreCase))
        {
            return "High";
        }
        if (severity.Contains("low", StringComparison.OrdinalIgnoreCase) ||
            severity.Contains("best", StringComparison.OrdinalIgnoreCase) ||
            severity.Equals("Green", StringComparison.OrdinalIgnoreCase))
        {
            return "Low";
        }
        return "Medium";
    }

    internal static string MapStatusToRag(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "Green";
        if (status.Contains("fail", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("critical", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("red", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("error", StringComparison.OrdinalIgnoreCase))
        {
            return "Red";
        }
        if (status.Contains("warn", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("amber", StringComparison.OrdinalIgnoreCase) ||
            status.Contains("degraded", StringComparison.OrdinalIgnoreCase))
        {
            return "Amber";
        }
        return "Green";
    }
}
