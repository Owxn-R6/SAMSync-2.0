using System.Globalization;
using SamSyncOrbit.SharedData;

namespace SamSyncOrbit.Documents;

public sealed class DocumentResolveRequest
{
    public Guid? DocumentId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? TemplateId { get; set; }
    public string SourceApp { get; set; } = "samsync";
    public Dictionary<string, string>? CustomFieldsOverride { get; set; }
    public Dictionary<string, bool>? FlagsOverride { get; set; }
    public bool UseSampleDataIfMissing { get; set; }
}

public sealed class DocumentAssetData
{
    public Guid Id { get; set; }
    public string AssetKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ContentType { get; set; } = "image/png";
    public byte[] Bytes { get; set; } = [];

    public string DataUri => Bytes.Length == 0
        ? string.Empty
        : $"data:{ContentType};base64,{Convert.ToBase64String(Bytes)}";
}

public sealed class DocumentRowContext
{
    public Dictionary<string, string> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, IReadOnlyList<DocumentRowContext>> NestedCollections { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string Get(string key, string fallback = "")
        => Fields.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val) ? val : fallback;
}

public sealed class RecommendationItem
{
    public string Severity { get; set; } = "Medium";
    public string Title { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

public sealed class DocumentRenderContext
{
    public Dictionary<string, string> Scalars { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> Flags { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, IReadOnlyList<DocumentRowContext>> Collections { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DocumentAssetData> Assets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomFields { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Guided-question answers that drive ShowWhen rules and {{answers.key}} placeholders.</summary>
    public Dictionary<string, List<string>> Answers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RecommendationItem> Recommendations { get; } = [];

    public string ResolveScalar(string key, string fallback = "")
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return fallback;
        }

        if (Scalars.TryGetValue(key, out var val))
        {
            return val;
        }

        if (key.StartsWith("custom.", StringComparison.OrdinalIgnoreCase))
        {
            var customKey = key[7..];
            if (CustomFields.TryGetValue(customKey, out var customVal))
            {
                return customVal;
            }
        }

        return CustomFields.TryGetValue(key, out var directCustom) ? directCustom : fallback;
    }

    public bool GetFlag(string? key, bool defaultValue = false)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return defaultValue;
        }

        return Flags.TryGetValue(key, out var val) ? val : defaultValue;
    }

    public IReadOnlyList<DocumentRowContext> GetCollection(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return [];
        }

        return Collections.TryGetValue(key, out var rows) ? rows : [];
    }

    public DocumentAssetData? ResolveAsset(string? keyOrId)
    {
        if (string.IsNullOrWhiteSpace(keyOrId))
        {
            return null;
        }

        return Assets.TryGetValue(keyOrId, out var asset) ? asset : null;
    }
}

public sealed class DocumentModelInput
{
    public Guid? DocumentId { get; set; }
    /// <summary>The only source of the health and engagement scores.</summary>
    public OrbitIndicators? Orbit { get; set; }
    public Guid? AccountId { get; set; }
    public string DocumentTitle { get; set; } = "SAMSync Technical Document";
    public string DocumentDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string DocumentStatus { get; set; } = "Draft";
    /// <summary>major.minor; a new draft is 1.0. Generation overrides it with the snapshot's next version.</summary>
    public string DocumentVersion { get; set; } = "1.0";
    public string DocumentFormat { get; set; } = "Classic Snow Healthcheck";
    public string Sensitivity { get; set; } = "External";
    public string IntroductionText { get; set; } = "This document summarises the current configuration, technical findings, and recommended next steps.";

    public string CustomerName { get; set; } = "Sample Customer Ltd";
    public string PlatformType { get; set; } = "Snow License Manager";
    public string AccountManager { get; set; } = string.Empty;
    public int DeviceCount { get; set; }
    public string RenewalDate { get; set; } = string.Empty;

    public string ConsultantName { get; set; } = "SAM Consultant";
    public string ConsultantDate { get; set; } = string.Empty;
    public string ConsultantSignature { get; set; } = string.Empty;
    public string ProjectOrderRef { get; set; } = string.Empty;
    public decimal InHoursDays { get; set; }
    public decimal OutOfHoursDays { get; set; }
    public string ActualDates { get; set; } = string.Empty;
    public string ProjectComments { get; set; } = string.Empty;

    public string PortalUrl { get; set; } = string.Empty;
    public string PortalAuthMethod { get; set; } = "SSO";
    public int InventoriedDevices { get; set; }
    public int LicensedDevices { get; set; }
    public string LicenseCompleteness { get; set; } = "100%";
    public int CompliantApplications { get; set; }
    public int OverlicensedApplications { get; set; }
    public int UnderlicensedApplications { get; set; }
    public int SupportCases12m { get; set; }

    public Dictionary<string, bool> Flags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ExtraScalars { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> Answers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<DocumentRowContext> Products { get; set; } = [];
    public List<DocumentRowContext> Tasks { get; set; } = [];
    public List<RecommendationItem> Recommendations { get; set; } = [];
    public List<DocumentRowContext> Servers { get; set; } = [];
    public List<DocumentRowContext> Currencies { get; set; } = [];
    public List<DocumentRowContext> Users { get; set; } = [];
    public List<DocumentRowContext> Agents { get; set; } = [];
    public List<DocumentRowContext> Connectors { get; set; } = [];
    public List<DocumentRowContext> OrbitPlatformChecks { get; set; } = [];
    public List<DocumentRowContext> OrbitSignals { get; set; } = [];
    public List<DocumentRowContext> OrbitMetrics { get; set; } = [];
    public List<DocumentAssetData> Assets { get; set; } = [];
}
