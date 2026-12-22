namespace SamSyncOrbit.SharedData.Entities;

// =============================================================================
// shared.document_* entities (Modular Document Generator)
// =============================================================================

public sealed class DocumentAsset
{
    public Guid Id { get; set; }
    public string AssetKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "image/png";
    public int SizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public int? WidthPx { get; set; }
    public int? HeightPx { get; set; }
    public byte[] ContentBytes { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class DocumentTheme
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string PrimaryColor { get; set; } = "#6b3f6b";
    public string SecondaryColor { get; set; } = "#4a254a";
    public string AccentColor { get; set; } = "#8b5a8b";
    public string TextColor { get; set; } = "#1f2937";
    public string MutedColor { get; set; } = "#555555";
    public string FontFamily { get; set; } = "\"Avenir Next LT Pro\", \"Segoe UI\", Arial, sans-serif";
    public Guid? HeaderLogoAssetId { get; set; }
    public Guid? CoverBackgroundAssetId { get; set; }
    public string CustomCss { get; set; } = string.Empty;
    public string HeaderHtml { get; set; } = string.Empty;
    public string FooterHtml { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class DocumentSectionBlock
{
    public Guid Id { get; set; }
    public string SectionKey { get; set; } = string.Empty;
    public string ModuleKey { get; set; } = string.Empty;
    public string Variant { get; set; } = "Shared";
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public string? LegacyTag { get; set; }
    public string VisibilityRuleJson { get; set; } = "{}";
    public string BlocksJson { get; set; } = "[]";
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class DocumentTemplate
{
    public Guid Id { get; set; }
    public string TemplateKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DocumentType { get; set; } = "Classic Snow Healthcheck";
    public string TargetApp { get; set; } = "samsync";
    public string Description { get; set; } = string.Empty;
    public Guid? ThemeId { get; set; }
    public int Version { get; set; } = 1;
    public string Status { get; set; } = "Draft";
    public bool IsDefault { get; set; }
    public string SchemaJson { get; set; } = "{}";
    public DateTimeOffset? PublishedAt { get; set; }
    public Guid? PublishedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class DocumentSnapshot
{
    public Guid Id { get; set; }
    public string SourceApp { get; set; } = "samsync";
    public Guid? DocumentId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? TemplateId { get; set; }
    public int TemplateVersion { get; set; } = 1;
    public int VersionNumber { get; set; } = 1;
    /// <summary>db/037: the version users see, major.minor (v1.0, v1.1, v2.0).</summary>
    public int VersionMajor { get; set; } = 1;
    public int VersionMinor { get; set; }
    /// <summary>db/037: why a new version was started after a Final.</summary>
    public string? ChangeReason { get; set; }
    public string VersionLabel => $"{VersionMajor}.{VersionMinor}";
    public string Title { get; set; } = string.Empty;
    public string Status { get; set; } = "Draft";
    public bool IsFrozen { get; set; }
    public string DataSnapshotJson { get; set; } = "{}";
    public string RenderedHtml { get; set; } = string.Empty;
    public string RenderedHtmlSha256 { get; set; } = string.Empty;
    public string? PdfBlobUri { get; set; }
    public long? PdfSizeBytes { get; set; }
    public Guid? GeneratedFileId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public string? CreatedByEmail { get; set; }
}

/// <summary>How documents are versioned: the user picks a minor or major change each time they generate.</summary>
public static class DocumentVersioning
{
    /// <summary>The next version after the latest one: 1.0 for the first, else minor 1.2 -> 1.3, major 1.2 -> 2.0.</summary>
    public static (int Major, int Minor) Next(DocumentSnapshot? latest, bool major) =>
        latest is null ? (1, 0)
        : major ? (latest.VersionMajor + 1, 0)
        : (latest.VersionMajor, latest.VersionMinor + 1);
}
