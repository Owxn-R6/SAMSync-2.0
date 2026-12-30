using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/documents")]
[Authorize]
public sealed partial class DocumentGenerationController(
    IServiceProvider serviceProvider,
    InMemoryStore store,
    DocumentDataResolver dataResolver,
    DocumentHtmlRenderer htmlRenderer,
    IPdfRenderer pdfRenderer,
    IDocumentBlobStore blobStore,
    ILogger<DocumentGenerationController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public sealed class DocumentPreviewRequest
    {
        public Guid? TemplateId { get; set; }
        public string? CustomFieldsJson { get; set; }
        public Dictionary<string, string>? CustomFields { get; set; }
        public Dictionary<string, bool>? SectionFlags { get; set; }
    }

    public sealed record UnfreezeRevisionRequest(string? Reason);

    public sealed class TechnicalPrerequisitesRequest
    {
        public string? Platform { get; set; }
        public List<string>? Connectors { get; set; }
        public List<string>? LocalComponents { get; set; }
        public string? SowTitle { get; set; }
    }

    public sealed class GeneratePdfRequest
    {
        public Guid? TemplateId { get; set; }
        public string Status { get; set; } = "Draft";
        /// <summary>"minor" (default: 1.2 -> 1.3) or "major" (1.2 -> 2.0).</summary>
        public string? Change { get; set; }
        public string? CustomFieldsJson { get; set; }
        public Dictionary<string, string>? CustomFields { get; set; }
        public Dictionary<string, bool>? SectionFlags { get; set; }
    }

    public sealed record PublishedTemplateSummaryDto(
        Guid Id,
        string TemplateKey,
        string Name,
        string DocumentType,
        string TargetApp,
        string Description,
        Guid? ThemeId,
        int Version,
        bool IsDefault,
        IReadOnlyList<CustomFieldDefinition> CustomFields,
        DateTimeOffset? PublishedAt);

    public sealed record DocumentSnapshotSummaryDto(
        Guid Id,
        int VersionNumber,
        string Status,
        bool IsFrozen,
        DateTimeOffset CreatedAt,
        string? CreatedByEmail,
        long? PdfSizeBytes,
        Guid? TemplateId,
        string Title,
        string VersionLabel,
        string? ChangeReason);

    [HttpGet("sow-approval-settings")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<IActionResult> GetSowApprovalSettings(CancellationToken ct = default)
    {
        var settings = await SowApprovalPolicy.ReadAsync(serviceProvider, null, ct);
        return Ok(new
        {
            requireApprovalForFinal = settings.RequireApprovalForFinal,
            designatedApproverUserIds = settings.DesignatedApproverUserIds
        });
    }

    [HttpGet("templates")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<ActionResult<IReadOnlyList<PublishedTemplateSummaryDto>>> GetPublishedTemplates(
        [FromQuery] string? targetApp = null,
        CancellationToken ct = default)
    {
        // Issue #319: templates are shared, so demo mode lists live's.
        var db = serviceProvider.GetReferenceSamSyncDb();
        IReadOnlyList<DocumentTemplate> templates;

        if (db is not null)
        {
            var hasAny = await db.DocumentTemplates.AsNoTracking().AnyAsync(ct);
            templates = hasAny
                ? await db.DocumentTemplates.AsNoTracking()
                    .Where(t => t.Status == "Published" && t.ArchivedAt == null)
                    .OrderByDescending(t => t.IsDefault)
                    .ThenBy(t => t.Name)
                    .ToListAsync(ct)
                : DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().Templates;
        }
        else
        {
            templates = store.DocumentTemplates
                .Where(t => t.Status == "Published" && t.ArchivedAt == null)
                .OrderByDescending(t => t.IsDefault)
                .ThenBy(t => t.Name)
                .ToList();
        }

        var filtered = FilterTemplatesByTargetApp(templates, targetApp)
            .Select(t =>
            {
                var schema = DocumentSchemaJson.DeserializeTemplate(t.SchemaJson);
                return new PublishedTemplateSummaryDto(
                    t.Id,
                    t.TemplateKey,
                    t.Name,
                    t.DocumentType,
                    t.TargetApp,
                    t.Description,
                    t.ThemeId,
                    t.Version,
                    t.IsDefault,
                    schema.CustomFields,
                    t.PublishedAt);
            })
            .ToList();

        return Ok(filtered);
    }

    [HttpPost("{id}/preview")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<IActionResult> Preview(
        string id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DocumentPreviewRequest? request = null,
        CancellationToken ct = default)
    {
        var db = serviceProvider.GetService<SamSyncDbContext>();
        var customOverride = MergeCustomFields(request?.CustomFieldsJson, request?.CustomFields);

        if (db is not null)
        {
            if (!Guid.TryParse(id, out var docGuid))
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var docEntity = await db.Documents.AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == docGuid && d.ArchivedAt == null, ct);
            if (docEntity is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            // Templates, themes and assets come from live in demo mode (#319); the document itself from db.
            var studio = serviceProvider.GetReferenceSamSyncDb()!;
            var template = await ResolveTemplateFromDbAsync(studio, request?.TemplateId ?? docEntity.TemplateId, docEntity.DocumentFormat, request?.TemplateId is not null, ct);
            if (template is null)
            {
                return NotFound(new { error = "Requested document template was not found." });
            }

            var theme = await ResolveThemeFromDbAsync(studio, template.ThemeId, ct);
            var ctx = await dataResolver.ResolveAsync(db, new DocumentResolveRequest
            {
                DocumentId = docEntity.Id,
                AccountId = docEntity.AccountId,
                TemplateId = template.Id,
                SourceApp = "samsync",
                CustomFieldsOverride = customOverride,
                FlagsOverride = request?.SectionFlags
            }, ct, studio);
            ctx.Scalars["document_version"] = "Preview"; // the real number is set when the PDF is generated

            var schema = DocumentSchemaJson.DeserializeTemplate(template.SchemaJson);
            var bundle = htmlRenderer.Render(schema, theme, ctx);
            var missingFields = ComputeMissingFields(schema, ctx);

            return Ok(new
            {
                renderedHtml = bundle.CombinedPreviewHtml,
                tocEntries = bundle.TocEntries,
                missingFields,
                issueBlockers = IsSow(template, docEntity.DocumentFormat) ? SowIssueCheck.Blockers(schema, ctx, bundle.IndexHtml) : [],
                legalReview = LegalReviewNotes(schema, ctx),
                templateId = template.Id,
                templateName = template.Name
            });
        }
        else
        {
            var doc = store.Documents.FirstOrDefault(d => d.Id == id);
            if (doc is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var template = ResolveTemplateFromMemory(request?.TemplateId ?? doc.TemplateId, doc.Format, request?.TemplateId is not null);
            if (template is null)
            {
                return NotFound(new { error = "Requested document template was not found." });
            }

            var theme = ResolveThemeFromMemory(template.ThemeId);
            var ctx = ResolveContextFromInMemoryStore(doc, customOverride, request?.SectionFlags);

            var schema = DocumentSchemaJson.DeserializeTemplate(template.SchemaJson);
            var bundle = htmlRenderer.Render(schema, theme, ctx);
            var missingFields = ComputeMissingFields(schema, ctx);

            return Ok(new
            {
                renderedHtml = bundle.CombinedPreviewHtml,
                tocEntries = bundle.TocEntries,
                missingFields,
                issueBlockers = IsSow(template, doc.Format) ? SowIssueCheck.Blockers(schema, ctx, bundle.IndexHtml) : [],
                legalReview = LegalReviewNotes(schema, ctx),
                templateId = template.Id,
                templateName = template.Name
            });
        }
    }

    [HttpPost("{id}/generate-pdf")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<IActionResult> GeneratePdf(
        string id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] GeneratePdfRequest? request = null,
        CancellationToken ct = default)
    {
        var requestedStatus = string.IsNullOrWhiteSpace(request?.Status) ? "Draft" : request.Status.Trim();
        string normalizedStatus;
        if (requestedStatus.Equals("Draft", StringComparison.OrdinalIgnoreCase))
        {
            normalizedStatus = "Draft";
        }
        else if (requestedStatus.Equals("Final", StringComparison.OrdinalIgnoreCase))
        {
            normalizedStatus = "Final";
        }
        else
        {
            return BadRequest(new { error = "Status must be 'Draft' or 'Final'." });
        }

        var change = string.IsNullOrWhiteSpace(request?.Change) ? "minor" : request.Change.Trim().ToLowerInvariant();
        if (change is not ("minor" or "major"))
        {
            return BadRequest(new { error = "Change must be 'minor' or 'major'." });
        }
        var isMajor = change == "major";

        var isFinal = normalizedStatus == "Final";
        var actorEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        var customOverride = MergeCustomFields(request?.CustomFieldsJson, request?.CustomFields);
        var db = serviceProvider.GetService<SamSyncDbContext>();

        if (db is not null)
        {
            if (!Guid.TryParse(id, out var docGuid))
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var docEntity = await db.Documents
                .FirstOrDefaultAsync(d => d.Id == docGuid && d.ArchivedAt == null, ct);
            if (docEntity is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            if (docEntity.FrozenSnapshotId is not null)
            {
                return Conflict(new
                {
                    error = "Document is frozen at a Final snapshot. Create a new revision before generating a new PDF.",
                    frozenSnapshotId = docEntity.FrozenSnapshotId
                });
            }
            // Issue #137: while a reviewer has it, the submitted version must stay the latest, and Final comes only from approval
            if (docEntity.ReviewStatus == DocumentReviewController.InReview)
            {
                return Conflict(new { error = "The document is with a reviewer. Generate again once it's approved or returned." });
            }

            // Templates, themes and assets come from live in demo mode (#319); the document itself from db.
            var studio = serviceProvider.GetReferenceSamSyncDb()!;
            var template = await ResolveTemplateFromDbAsync(studio, request?.TemplateId ?? docEntity.TemplateId, docEntity.DocumentFormat, request?.TemplateId is not null, ct);
            if (template is null)
            {
                return NotFound(new { error = "Requested document template was not found." });
            }

            if (isFinal && IsSow(template, docEntity.DocumentFormat))
            {
                var approvalSettings = await SowApprovalPolicy.ReadAsync(serviceProvider, db, ct);
                if (approvalSettings.RequireApprovalForFinal)
                {
                    return Conflict(new { error = SowApprovalPolicy.FinalRequiresApprovalError });
                }
            }

            var theme = await ResolveThemeFromDbAsync(studio, template.ThemeId, ct);
            var ctx = await dataResolver.ResolveAsync(db, new DocumentResolveRequest
            {
                DocumentId = docEntity.Id,
                AccountId = docEntity.AccountId,
                TemplateId = template.Id,
                SourceApp = "samsync",
                CustomFieldsOverride = customOverride,
                FlagsOverride = request?.SectionFlags
            }, ct, studio);

            // Ensure status reflected in cover/footer matches the generated snapshot status
            ctx.Scalars["document_status"] = normalizedStatus;
            ctx.Scalars["document.status"] = normalizedStatus;
            // The version is printed on the PDF, so it's worked out before rendering.
            // shortcut: two people generating the same document at the same moment can get the same label; the running version_number still differs.
            var latestSnapshot = await db.DocumentSnapshots.AsNoTracking()
                .Where(s => s.SourceApp == "samsync" && s.DocumentId == docEntity.Id)
                .OrderByDescending(s => s.VersionNumber)
                .FirstOrDefaultAsync(ct);
            var (versionMajor, versionMinor) = DocumentVersioning.Next(latestSnapshot, isMajor);
            ctx.Scalars["document_version"] = $"{versionMajor}.{versionMinor}";
            ctx.Scalars["document.version"] = $"{versionMajor}.{versionMinor}";

            var schema = DocumentSchemaJson.DeserializeTemplate(template.SchemaJson);
            var bundle = htmlRenderer.Render(schema, theme, ctx);
            if (isFinal && IsSow(template, docEntity.DocumentFormat) && SowIssueCheck.Error(schema, ctx, bundle.IndexHtml) is { } blocked)
            {
                return Conflict(new { error = blocked });
            }
            var pdfBytes = await pdfRenderer.RenderHtmlToPdfAsync(bundle, BuildPdfOptions(schema.PageSettings), ct);

            var actor = string.IsNullOrWhiteSpace(actorEmail)
                ? null
                : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == actorEmail, ct);

            var htmlSha256 = ComputeSha256Hex(bundle.IndexHtml);
            var dataSnapshotJson = BuildDataSnapshotJson(ctx);
            var artifactType = ResolveArtifactType(template.DocumentType);
            var mergedCustomFieldsJson = BuildMergedCustomFieldsJson(docEntity.CustomFieldsJson, customOverride);

            DocumentSnapshot? savedSnapshot = null;
            string? uploadedBlobUri = null;

            for (var attempt = 0; attempt < 2; attempt++)
            {
                var now = DateTimeOffset.UtcNow;
                var snapshotId = Guid.NewGuid();
                var genFileId = Guid.NewGuid();
                var maxVersion = await db.DocumentSnapshots.AsNoTracking()
                    .Where(s => s.SourceApp == "samsync" && s.DocumentId == docEntity.Id)
                    .MaxAsync(s => (int?)s.VersionNumber, ct) ?? 0;
                var nextVersion = maxVersion + 1;

                var blobPath = $"samsync/{docEntity.Id}/v{nextVersion}-{snapshotId:N}.pdf";
                uploadedBlobUri = await blobStore.UploadPdfAsync(blobPath, pdfBytes, ct);

                var genFile = new PlatformGeneratedFile
                {
                    Id = genFileId,
                    SourceApp = "samsync",
                    AccountId = docEntity.AccountId,
                    RequestedByUserId = actor?.Id,
                    ArtifactType = artifactType,
                    Status = "Completed",
                    ProgressPct = 100,
                    BlobUri = uploadedBlobUri,
                    MetadataJson = JsonSerializer.Serialize(new
                    {
                        documentId = docEntity.Id,
                        snapshotId,
                        versionNumber = nextVersion,
                        templateId = template.Id,
                        templateKey = template.TemplateKey,
                        status = normalizedStatus
                    }, JsonOptions),
                    RequestedAt = now,
                    CompletedAt = now
                };

                var templateExistsInDb = await db.DocumentTemplates.AsNoTracking()
                    .AnyAsync(t => t.Id == template.Id, ct);

                var snapshot = new DocumentSnapshot
                {
                    Id = snapshotId,
                    SourceApp = "samsync",
                    DocumentId = docEntity.Id,
                    AccountId = docEntity.AccountId,
                    TemplateId = templateExistsInDb ? template.Id : null,
                    TemplateVersion = template.Version,
                    VersionNumber = nextVersion,
                    VersionMajor = versionMajor,
                    VersionMinor = versionMinor,
                    ChangeReason = docEntity.RevisionReason,
                    Title = docEntity.DocumentName,
                    Status = normalizedStatus,
                    IsFrozen = isFinal,
                    DataSnapshotJson = dataSnapshotJson,
                    RenderedHtml = bundle.IndexHtml,
                    RenderedHtmlSha256 = htmlSha256,
                    PdfBlobUri = uploadedBlobUri,
                    PdfSizeBytes = pdfBytes.LongLength,
                    GeneratedFileId = genFileId,
                    CreatedAt = now,
                    CreatedByUserId = actor?.Id,
                    CreatedByEmail = actorEmail
                };

                if (templateExistsInDb)
                {
                    docEntity.TemplateId = template.Id;
                }
                docEntity.CustomFieldsJson = mergedCustomFieldsJson;
                docEntity.GeneratedFileId = genFileId;
                docEntity.GeneratedPdfBlobUri = uploadedBlobUri;
                if (isFinal)
                {
                    docEntity.FrozenSnapshotId = snapshotId;
                    docEntity.Status = "Final";
                }
                docEntity.RevisionReason = null; // carried onto this version
                docEntity.UpdatedAt = now;
                docEntity.UpdatedByUserId = actor?.Id;

                var auditLog = new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = actor?.Id,
                    SourceApp = "samsync",
                    Action = "DocumentPdfGenerated",
                    EntitySchema = "shared",
                    EntityTable = "document_snapshots",
                    EntityId = snapshotId,
                    DiffJson = JsonSerializer.Serialize(new
                    {
                        actorEmail,
                        documentId = docEntity.Id,
                        versionNumber = nextVersion,
                        version = $"{versionMajor}.{versionMinor}",
                        status = normalizedStatus,
                        isFrozen = isFinal,
                        templateId = template.Id,
                        pdfSizeBytes = pdfBytes.LongLength
                    }, JsonOptions),
                    OccurredAt = now
                };

                db.GeneratedFiles.Add(genFile);
                db.DocumentSnapshots.Add(snapshot);
                db.AuditLogs.Add(auditLog);

                try
                {
                    await db.SaveChangesAsync(ct);
                    savedSnapshot = snapshot;
                    break;
                }
                catch (DbUpdateException ex) when (attempt == 0 && IsUniqueConstraint23505(ex))
                {
                    logger.LogWarning(
                        ex,
                        "Concurrent snapshot version conflict (23505) for document {DocumentId}; retrying with next version.",
                        docEntity.Id);

                    // Clean up orphaned blob from the collided attempt best-effort
                    if (!string.IsNullOrWhiteSpace(uploadedBlobUri))
                    {
                        try { await blobStore.DeletePdfAsync(uploadedBlobUri, ct); } catch { /* best-effort */ }
                    }

                    db.ChangeTracker.Clear();
                    docEntity = await db.Documents.FirstOrDefaultAsync(d => d.Id == docGuid && d.ArchivedAt == null, ct)
                        ?? throw new InvalidOperationException("Document was removed during concurrent update.");
                    if (docEntity.FrozenSnapshotId is not null)
                    {
                        return Conflict(new
                        {
                            error = "Document was frozen by a concurrent request.",
                            frozenSnapshotId = docEntity.FrozenSnapshotId
                        });
                    }
                }
            }

            if (savedSnapshot is null)
            {
                return Conflict(new { error = "Unable to allocate a unique snapshot version due to concurrent requests." });
            }

            return Ok(new
            {
                snapshotId = savedSnapshot.Id,
                documentId = id,
                versionNumber = savedSnapshot.VersionNumber,
                versionLabel = savedSnapshot.VersionLabel,
                status = savedSnapshot.Status,
                isFrozen = savedSnapshot.IsFrozen,
                templateId = savedSnapshot.TemplateId ?? template.Id,
                pdfSizeBytes = savedSnapshot.PdfSizeBytes,
                createdAt = savedSnapshot.CreatedAt,
                createdByEmail = savedSnapshot.CreatedByEmail,
                downloadUrl = $"/api/documents/{Uri.EscapeDataString(id)}/snapshots/{savedSnapshot.Id}/pdf"
            });
        }
        else
        {
            var doc = store.Documents.FirstOrDefault(d => d.Id == id);
            if (doc is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            if (doc.FrozenSnapshotId is not null)
            {
                return Conflict(new
                {
                    error = "Document is frozen at a Final snapshot. Create a new revision before generating a new PDF.",
                    frozenSnapshotId = doc.FrozenSnapshotId
                });
            }

            var template = ResolveTemplateFromMemory(request?.TemplateId ?? doc.TemplateId, doc.Format, request?.TemplateId is not null);
            if (template is null)
            {
                return NotFound(new { error = "Requested document template was not found." });
            }

            if (isFinal && IsSow(template, doc.Format))
            {
                var approvalSettings = await SowApprovalPolicy.ReadAsync(serviceProvider, null, ct);
                if (approvalSettings.RequireApprovalForFinal)
                {
                    return Conflict(new { error = SowApprovalPolicy.FinalRequiresApprovalError });
                }
            }

            var theme = ResolveThemeFromMemory(template.ThemeId);
            var ctx = ResolveContextFromInMemoryStore(doc, customOverride, request?.SectionFlags);
            ctx.Scalars["document_status"] = normalizedStatus;
            ctx.Scalars["document.status"] = normalizedStatus;
            var memDocGuid = ResolveDemoDocumentGuid(doc.Id);
            DocumentSnapshot? memLatest;
            lock (store.SyncRoot)
            {
                memLatest = store.DocumentSnapshots
                    .Where(s => s.SourceApp == "samsync" && s.DocumentId == memDocGuid)
                    .OrderByDescending(s => s.VersionNumber)
                    .FirstOrDefault();
            }
            var (versionMajor, versionMinor) = DocumentVersioning.Next(memLatest, isMajor);
            ctx.Scalars["document_version"] = $"{versionMajor}.{versionMinor}";
            ctx.Scalars["document.version"] = $"{versionMajor}.{versionMinor}";

            var schema = DocumentSchemaJson.DeserializeTemplate(template.SchemaJson);
            var bundle = htmlRenderer.Render(schema, theme, ctx);
            if (isFinal && IsSow(template, doc.Format) && SowIssueCheck.Error(schema, ctx, bundle.IndexHtml) is { } blocked)
            {
                return Conflict(new { error = blocked });
            }
            var pdfBytes = await pdfRenderer.RenderHtmlToPdfAsync(bundle, BuildPdfOptions(schema.PageSettings), ct);

            var htmlSha256 = ComputeSha256Hex(bundle.IndexHtml);
            var dataSnapshotJson = BuildDataSnapshotJson(ctx);
            var docGuid = ResolveDemoDocumentGuid(doc.Id);
            var snapshotId = Guid.NewGuid();
            int nextVersion;

            lock (store.SyncRoot)
            {
                if (doc.FrozenSnapshotId is not null)
                {
                    return Conflict(new
                    {
                        error = "Document is frozen at a Final snapshot. Create a new revision before generating a new PDF.",
                        frozenSnapshotId = doc.FrozenSnapshotId
                    });
                }

                var maxVersion = store.DocumentSnapshots
                    .Where(s => s.SourceApp == "samsync" && s.DocumentId == docGuid)
                    .Select(s => (int?)s.VersionNumber)
                    .Max() ?? 0;
                nextVersion = maxVersion + 1;
            }

            var blobPath = $"samsync/{doc.Id}/v{nextVersion}-{snapshotId:N}.pdf";
            var blobUri = await blobStore.UploadPdfAsync(blobPath, pdfBytes, ct);
            var now = DateTimeOffset.UtcNow;

            var snapshot = new DocumentSnapshot
            {
                Id = snapshotId,
                SourceApp = "samsync",
                DocumentId = docGuid,
                AccountId = Guid.TryParse(doc.AccountId, out var aid) ? aid : null,
                TemplateId = template.Id,
                TemplateVersion = template.Version,
                VersionNumber = nextVersion,
                VersionMajor = versionMajor,
                VersionMinor = versionMinor,
                Title = doc.DocumentName,
                Status = normalizedStatus,
                IsFrozen = isFinal,
                DataSnapshotJson = dataSnapshotJson,
                RenderedHtml = bundle.IndexHtml,
                RenderedHtmlSha256 = htmlSha256,
                PdfBlobUri = blobUri,
                PdfSizeBytes = pdfBytes.LongLength,
                CreatedAt = now,
                CreatedByEmail = actorEmail
            };

            lock (store.SyncRoot)
            {
                store.DocumentSnapshots.Add(snapshot);
                doc.TemplateId = template.Id;
                doc.CustomFieldsJson = BuildMergedCustomFieldsJson(doc.CustomFieldsJson, customOverride);
                if (isFinal)
                {
                    doc.FrozenSnapshotId = snapshotId;
                    doc.Status = "Final";
                }
            }

            return Ok(new
            {
                snapshotId = snapshot.Id,
                documentId = id,
                versionNumber = snapshot.VersionNumber,
                versionLabel = snapshot.VersionLabel,
                status = snapshot.Status,
                isFrozen = snapshot.IsFrozen,
                templateId = snapshot.TemplateId,
                pdfSizeBytes = snapshot.PdfSizeBytes,
                createdAt = snapshot.CreatedAt,
                createdByEmail = snapshot.CreatedByEmail,
                downloadUrl = $"/api/documents/{Uri.EscapeDataString(id)}/snapshots/{snapshot.Id}/pdf"
            });
        }
    }

    [HttpGet("{id}/snapshots")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<ActionResult<IReadOnlyList<DocumentSnapshotSummaryDto>>> GetSnapshots(
        string id,
        CancellationToken ct = default)
    {
        var db = serviceProvider.GetService<SamSyncDbContext>();

        if (db is not null)
        {
            if (!Guid.TryParse(id, out var docGuid))
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var exists = await db.Documents.AsNoTracking()
                .AnyAsync(d => d.Id == docGuid && d.ArchivedAt == null, ct);
            if (!exists)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var snapshots = await db.DocumentSnapshots.AsNoTracking()
                .Where(s => s.SourceApp == "samsync" && s.DocumentId == docGuid)
                .OrderByDescending(s => s.VersionNumber)
                .Select(s => new DocumentSnapshotSummaryDto(
                    s.Id,
                    s.VersionNumber,
                    s.Status,
                    s.IsFrozen,
                    s.CreatedAt,
                    s.CreatedByEmail,
                    s.PdfSizeBytes,
                    s.TemplateId,
                    s.Title,
                    s.VersionMajor.ToString() + "." + s.VersionMinor.ToString(),
                    s.ChangeReason))
                .ToListAsync(ct);

            return Ok(snapshots);
        }
        else
        {
            var doc = store.Documents.FirstOrDefault(d => d.Id == id);
            if (doc is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var docGuid = ResolveDemoDocumentGuid(doc.Id);
            List<DocumentSnapshotSummaryDto> snapshots;
            lock (store.SyncRoot)
            {
                snapshots = store.DocumentSnapshots
                    .Where(s => s.SourceApp == "samsync" && s.DocumentId == docGuid)
                    .OrderByDescending(s => s.VersionNumber)
                    .Select(s => new DocumentSnapshotSummaryDto(
                        s.Id,
                        s.VersionNumber,
                        s.Status,
                        s.IsFrozen,
                        s.CreatedAt,
                        s.CreatedByEmail,
                        s.PdfSizeBytes,
                        s.TemplateId,
                        s.Title,
                        s.VersionLabel,
                        s.ChangeReason))
                    .ToList();
            }

            return Ok(snapshots);
        }
    }

    [HttpGet("{id}/snapshots/{snapshotId}/pdf")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<IActionResult> DownloadSnapshotPdf(
        string id,
        string snapshotId,
        CancellationToken ct = default)
    {
        if (!Guid.TryParse(snapshotId, out var snapGuid))
        {
            return NotFound(new { error = $"Snapshot '{snapshotId}' not found." });
        }

        var db = serviceProvider.GetService<SamSyncDbContext>();
        DocumentSnapshot? snapshot;
        string docTitle;

        if (db is not null)
        {
            if (!Guid.TryParse(id, out var docGuid))
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var docEntity = await db.Documents.AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == docGuid && d.ArchivedAt == null, ct);
            if (docEntity is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            snapshot = await db.DocumentSnapshots.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == snapGuid && s.SourceApp == "samsync" && s.DocumentId == docGuid, ct);
            docTitle = docEntity.DocumentName;
        }
        else
        {
            var doc = store.Documents.FirstOrDefault(d => d.Id == id);
            if (doc is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var docGuid = ResolveDemoDocumentGuid(doc.Id);
            lock (store.SyncRoot)
            {
                snapshot = store.DocumentSnapshots
                    .FirstOrDefault(s => s.Id == snapGuid && s.SourceApp == "samsync" && s.DocumentId == docGuid);
            }
            docTitle = doc.DocumentName;
        }

        if (snapshot is null)
        {
            return NotFound(new { error = $"Snapshot '{snapshotId}' not found." });
        }

        byte[]? pdfBytes = null;
        if (!string.IsNullOrWhiteSpace(snapshot.PdfBlobUri))
        {
            pdfBytes = await blobStore.DownloadPdfAsync(snapshot.PdfBlobUri, ct);
        }

        if (pdfBytes is null || pdfBytes.Length == 0)
        {
            var fallbackBundle = new RenderedDocumentBundle(
                snapshot.RenderedHtml,
                string.Empty,
                string.Empty,
                [],
                snapshot.RenderedHtml);
            pdfBytes = await pdfRenderer.RenderHtmlToPdfAsync(fallbackBundle, new PdfRenderOptions { DisplayHeaderFooter = false }, ct);
        }

        var safeName = SanitizeFileName(string.IsNullOrWhiteSpace(snapshot.Title) ? docTitle : snapshot.Title);
        return File(pdfBytes, "application/pdf", $"{safeName}-v{snapshot.VersionLabel}.pdf");
    }

    [HttpPost("{id}/unfreeze-revision")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsWrite)]
    public async Task<IActionResult> UnfreezeRevision(
        string id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] UnfreezeRevisionRequest? request = null,
        CancellationToken ct = default)
    {
        // Issued versions are the record of what was sent out, so starting a new one needs a reason.
        var reason = request?.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            return BadRequest(new { error = "Say why a new version is needed." });
        }
        if (reason.Length > 1000) reason = reason[..1000];
        var actorEmail = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        var db = serviceProvider.GetService<SamSyncDbContext>();

        if (db is not null)
        {
            if (!Guid.TryParse(id, out var docGuid))
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var docEntity = await db.Documents
                .FirstOrDefaultAsync(d => d.Id == docGuid && d.ArchivedAt == null, ct);
            if (docEntity is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            var previousFrozenId = docEntity.FrozenSnapshotId;
            var now = DateTimeOffset.UtcNow;
            var actor = string.IsNullOrWhiteSpace(actorEmail)
                ? null
                : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == actorEmail, ct);

            docEntity.FrozenSnapshotId = null;
            docEntity.Status = "Draft";
            docEntity.ReviewStatus = null; // a new revision starts outside review; the sign-off stays in the audit log
            docEntity.RevisionReason = reason;
            docEntity.UpdatedAt = now;
            docEntity.UpdatedByUserId = actor?.Id;

            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = actor?.Id,
                SourceApp = "samsync",
                Action = "DocumentRevisionUnfrozen",
                EntitySchema = "samsync",
                EntityTable = "documents",
                EntityId = docEntity.Id,
                DiffJson = JsonSerializer.Serialize(new
                {
                    actorEmail,
                    previousFrozenSnapshotId = previousFrozenId,
                    newStatus = "Draft",
                    note = reason
                }, JsonOptions),
                OccurredAt = now
            });

            await db.SaveChangesAsync(ct);

            return Ok(new
            {
                id = docEntity.Id.ToString(),
                status = docEntity.Status,
                frozenSnapshotId = docEntity.FrozenSnapshotId,
                templateId = docEntity.TemplateId,
                customFieldsJson = docEntity.CustomFieldsJson
            });
        }
        else
        {
            var doc = store.Documents.FirstOrDefault(d => d.Id == id);
            if (doc is null)
            {
                return NotFound(new { error = $"Document '{id}' not found." });
            }

            lock (store.SyncRoot)
            {
                doc.FrozenSnapshotId = null;
                doc.Status = "Draft";
            }

            return Ok(new
            {
                id = doc.Id,
                status = doc.Status,
                frozenSnapshotId = doc.FrozenSnapshotId,
                templateId = doc.TemplateId,
                customFieldsJson = doc.CustomFieldsJson
            });
        }
    }

    [HttpGet("/api/document-generation/prerequisites/options")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public ActionResult<TechnicalPrerequisitesOptions> GetPrerequisitesOptions()
        => Ok(TechnicalPrerequisitesTemplate.GetOptions());

    [HttpPost("/api/document-generation/projects/{projectId}/prerequisites-pdf")]
    [Authorize(Policy = AuthorizationPolicies.DocumentsRead)]
    public async Task<IActionResult> GeneratePrerequisitesPdf(
        string projectId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] TechnicalPrerequisitesRequest? request = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectId) || projectId.Length > 100)
        {
            return NotFound(new { error = $"Project '{projectId}' not found." });
        }

        if (request?.SowTitle is { Length: > 200 })
        {
            return BadRequest(new { error = "SOW title must be 200 characters or fewer." });
        }

        if (!TechnicalPrerequisitesTemplate.TryResolvePlatform(request?.Platform, out var platform, out var platformError))
        {
            return BadRequest(new { error = platformError });
        }

        if (!TechnicalPrerequisitesTemplate.TryResolveConnectors(request?.Connectors, out var connectors, out var connectorError))
        {
            return BadRequest(new { error = connectorError });
        }

        if (!TechnicalPrerequisitesTemplate.TryResolveLocalComponents(request?.LocalComponents, out var localComponents, out var localError))
        {
            return BadRequest(new { error = localError });
        }

        string customerName;
        string projectName;
        string reference;
        string resolvedProjectId;
        string? sowName;
        string? consultantName;
        string? themeColor;

        var db = serviceProvider.GetService<SamSyncDbContext>();
        if (db is not null)
        {
            if (!Guid.TryParse(projectId, out var projectGuid))
            {
                return NotFound(new { error = $"Project '{projectId}' not found." });
            }

            var project = await db.ConsultancyProjects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == projectGuid && p.ArchivedAt == null, ct);
            if (project is null)
            {
                return NotFound(new { error = $"Project '{projectId}' not found." });
            }

            var account = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == project.AccountId && a.ArchivedAt == null, ct);
            consultantName = project.ConsultantUserId is Guid cu
                ? await db.Users.AsNoTracking().Where(u => u.Id == cu).Select(u => u.FullName).FirstOrDefaultAsync(ct)
                : null;
            var studio = serviceProvider.GetReferenceSamSyncDb();
            var theme = studio is not null ? await ResolveThemeFromDbAsync(studio, null, ct) : null;

            customerName = account?.Name ?? "Customer";
            projectName = project.ProjectName;
            reference = !string.IsNullOrWhiteSpace(project.OrderRef) ? project.OrderRef : project.Id.ToString();
            resolvedProjectId = project.Id.ToString();
            sowName = !string.IsNullOrWhiteSpace(request?.SowTitle) ? request.SowTitle.Trim() : project.SowName;
            themeColor = theme?.PrimaryColor;
        }
        else
        {
            var project = store.Projects.FirstOrDefault(p => p.Id == projectId);
            if (project is null)
            {
                return NotFound(new { error = $"Project '{projectId}' not found." });
            }

            var account = store.Accounts.FirstOrDefault(a =>
                a.Id == project.AccountId || a.Name.Equals(project.AccountName, StringComparison.OrdinalIgnoreCase));
            var theme = ResolveThemeFromMemory(null);

            customerName = account?.Name ?? project.AccountName;
            projectName = project.ProjectName;
            reference = !string.IsNullOrWhiteSpace(project.OrderReference) ? project.OrderReference : project.Id;
            resolvedProjectId = project.Id;
            sowName = !string.IsNullOrWhiteSpace(request?.SowTitle) ? request.SowTitle.Trim() : project.StatementOfWorkName;
            consultantName = project.Consultant;
            themeColor = theme.PrimaryColor;
        }

        var html = TechnicalPrerequisitesTemplate.RenderHtml(new TechnicalPrerequisitesInput(
            CustomerName: customerName,
            ProjectName: projectName,
            Reference: reference,
            SowName: sowName,
            Platform: platform?.Key,
            Connectors: connectors.Select(c => c.Key).ToList(),
            LocalComponents: localComponents.Select(c => c.Key).ToList(),
            ConsultantName: consultantName,
            PreparedOn: LondonClock.Today(),
            ThemePrimaryColor: themeColor));

        byte[] pdfBytes;
        try
        {
            pdfBytes = await pdfRenderer.RenderHtmlToPdfAsync(
                new RenderedDocumentBundle(html, string.Empty, string.Empty, [], html),
                new PdfRenderOptions { DisplayHeaderFooter = false, PrintBackground = true, PreferCssPageSize = true },
                ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            logger.LogWarning(ex, "PDF renderer unavailable while generating technical prerequisites for project {ProjectId}.", resolvedProjectId);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "PDF renderer is currently unavailable." });
        }

        var safeName = SanitizeFileName($"{projectName}-technical-prerequisites");
        return File(pdfBytes, "application/pdf", $"{safeName}.pdf");
    }

    private static IEnumerable<DocumentTemplate> FilterTemplatesByTargetApp(
        IEnumerable<DocumentTemplate> templates,
        string? targetApp)
    {
        if (string.IsNullOrWhiteSpace(targetApp))
        {
            return templates.Where(t =>
                t.TargetApp.Equals("samsync", StringComparison.OrdinalIgnoreCase) ||
                t.TargetApp.Equals("shared", StringComparison.OrdinalIgnoreCase));
        }

        var trimmed = targetApp.Trim();
        if (trimmed.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return templates;
        }

        return templates.Where(t =>
            t.TargetApp.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
            t.TargetApp.Equals("shared", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<DocumentTemplate?> ResolveTemplateFromDbAsync(
        SamSyncDbContext db,
        Guid? templateId,
        string? documentFormat,
        bool explicitTemplateRequested,
        CancellationToken ct)
    {
        if (templateId.HasValue)
        {
            var found = await db.DocumentTemplates.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == templateId.Value && t.ArchivedAt == null, ct);
            if (found is not null) return found;
            if (explicitTemplateRequested)
            {
                // Fallback to default seed bundle only if DB has zero templates at all
                var hasAny = await db.DocumentTemplates.AsNoTracking().AnyAsync(ct);
                if (!hasAny)
                {
                    return DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().Templates
                        .FirstOrDefault(t => t.Id == templateId.Value);
                }
                return null;
            }
        }

        var published = await db.DocumentTemplates.AsNoTracking()
            .Where(t => t.Status == "Published" && t.ArchivedAt == null)
            .OrderByDescending(t => t.IsDefault)
            .ToListAsync(ct);
        published = published.OrderByDescending(t => t.IsDefault).ThenBy(t => t.TemplateKey == SowClauseLibrary.TemplateKey).ToList();

        if (published.Count == 0 && !await db.DocumentTemplates.AsNoTracking().AnyAsync(ct))
        {
            published = DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().Templates.ToList();
        }

        if (!string.IsNullOrWhiteSpace(documentFormat))
        {
            var byFormat = published.FirstOrDefault(t =>
                t.DocumentType.Equals(documentFormat, StringComparison.OrdinalIgnoreCase) ||
                t.Name.Equals(documentFormat, StringComparison.OrdinalIgnoreCase));
            if (byFormat is not null) return byFormat;
        }

        return published.FirstOrDefault(t => t.TargetApp == "samsync" && t.IsDefault)
            ?? published.FirstOrDefault(t => t.TargetApp is "samsync" or "shared")
            ?? published.FirstOrDefault();
    }

    private DocumentTemplate? ResolveTemplateFromMemory(
        Guid? templateId,
        string? documentFormat,
        bool explicitTemplateRequested)
    {
        if (templateId.HasValue)
        {
            var found = store.DocumentTemplates.FirstOrDefault(t => t.Id == templateId.Value && t.ArchivedAt == null);
            if (found is not null) return found;
            if (explicitTemplateRequested) return null;
        }

        var published = store.DocumentTemplates
            .Where(t => t.Status == "Published" && t.ArchivedAt == null)
            .OrderByDescending(t => t.IsDefault)
            .ThenBy(t => t.TemplateKey == SowClauseLibrary.TemplateKey)
            .ToList();

        if (!string.IsNullOrWhiteSpace(documentFormat))
        {
            var byFormat = published.FirstOrDefault(t =>
                t.DocumentType.Equals(documentFormat, StringComparison.OrdinalIgnoreCase) ||
                t.Name.Equals(documentFormat, StringComparison.OrdinalIgnoreCase));
            if (byFormat is not null) return byFormat;
        }

        return published.FirstOrDefault(t => t.TargetApp == "samsync" && t.IsDefault)
            ?? published.FirstOrDefault(t => t.TargetApp is "samsync" or "shared")
            ?? published.FirstOrDefault();
    }

    private static async Task<DocumentTheme?> ResolveThemeFromDbAsync(
        SamSyncDbContext db,
        Guid? themeId,
        CancellationToken ct)
    {
        if (themeId.HasValue)
        {
            var found = await db.DocumentThemes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == themeId.Value && t.ArchivedAt == null, ct);
            if (found is not null) return found;
        }

        var def = await db.DocumentThemes.AsNoTracking()
            .Where(t => t.ArchivedAt == null && t.IsActive)
            .OrderByDescending(t => t.IsDefault)
            .FirstOrDefaultAsync(ct);

        return def ?? DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().DefaultTheme;
    }

    private DocumentTheme ResolveThemeFromMemory(Guid? themeId)
    {
        if (themeId.HasValue)
        {
            var found = store.DocumentThemes.FirstOrDefault(t => t.Id == themeId.Value && t.ArchivedAt == null);
            if (found is not null) return found;
        }

        return store.DocumentThemes.FirstOrDefault(t => t.ArchivedAt == null && t.IsDefault)
            ?? store.DocumentThemes.FirstOrDefault(t => t.ArchivedAt == null)
            ?? DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData().DefaultTheme;
    }

    private DocumentRenderContext ResolveContextFromInMemoryStore(
        SamDocument doc,
        Dictionary<string, string>? customOverride,
        Dictionary<string, bool>? flagsOverride)
    {
        var account = store.Accounts.FirstOrDefault(a => a.Id == doc.AccountId || a.Name.Equals(doc.AccountName, StringComparison.OrdinalIgnoreCase));
        var project = store.Projects.FirstOrDefault(p =>
            (!string.IsNullOrWhiteSpace(doc.ProjectId) && p.Id == doc.ProjectId) ||
            (!string.IsNullOrWhiteSpace(doc.ProjectName) && p.ProjectName.Equals(doc.ProjectName, StringComparison.OrdinalIgnoreCase)));

        var input = new DocumentModelInput
        {
            DocumentId = ResolveDemoDocumentGuid(doc.Id),
            AccountId = Guid.TryParse(doc.AccountId, out var parsedAid) ? parsedAid : null,
            DocumentTitle = doc.DocumentName,
            DocumentDate = string.IsNullOrWhiteSpace(doc.DocumentDate)
                ? LondonClock.Today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : doc.DocumentDate,
            DocumentStatus = string.IsNullOrWhiteSpace(doc.Status) ? "Draft" : doc.Status,
            DocumentFormat = string.IsNullOrWhiteSpace(doc.Format) ? "Classic Snow Healthcheck" : doc.Format,
            Sensitivity = "External",
            CustomerName = account?.Name ?? doc.AccountName,
            PlatformType = !string.IsNullOrWhiteSpace(account?.Platform) ? account.Platform : "Snow License Manager",
            AccountManager = account?.AccountManager ?? string.Empty,
            DeviceCount = account?.DeviceCount ?? 0,
            RenewalDate = account?.RenewalDate ?? string.Empty,
            ConsultantName = string.IsNullOrWhiteSpace(doc.Consultant) ? "SAM Consultant" : doc.Consultant,
            ConsultantDate = doc.DocumentDate,
            ConsultantSignature = doc.Consultant,
            ProjectOrderRef = project?.OrderReference ?? string.Empty,
            InHoursDays = doc.DaysInBusinessHours,
            OutOfHoursDays = doc.DaysOutOfHours,
            PortalUrl = doc.PortalUrl,
            PortalAuthMethod = string.IsNullOrWhiteSpace(doc.PortalAuthMethod) ? "SSO" : doc.PortalAuthMethod,
            InventoriedDevices = doc.InventoriedDevices,
            LicensedDevices = account?.DeviceCount ?? doc.InventoriedDevices,
            CompliantApplications = doc.CompliantApplications,
            SupportCases12m = store.Cases.Count(c => c.AccountName.Equals(account?.Name ?? doc.AccountName, StringComparison.OrdinalIgnoreCase))
        };

        foreach (var kv in BuildSectionFlags(doc.Sections, flagsOverride))
        {
            input.Flags[kv.Key] = kv.Value;
        }

        if (!string.IsNullOrWhiteSpace(doc.CustomFieldsJson))
        {
            foreach (var kv in ParseStringDictionary(doc.CustomFieldsJson))
            {
                input.CustomFields[kv.Key] = kv.Value;
            }
        }

        if (customOverride is not null)
        {
            foreach (var kv in customOverride)
            {
                input.CustomFields[kv.Key] = kv.Value;
            }
        }

        var accountName = account?.Name ?? doc.AccountName;
        foreach (var ap in store.AccountProducts.Where(p =>
            p.AccountId == doc.AccountId || p.AccountName.Equals(accountName, StringComparison.OrdinalIgnoreCase)))
        {
            var state = ap.PassedAggregationTest && ap.PassedPortalTest
                ? "Active / Healthy"
                : ap.PassedPortalTest || ap.PassedAggregationTest ? "Partial" : "Pending Verification";

            if (ap.ProductSet.Contains("Connector", StringComparison.OrdinalIgnoreCase))
            {
                var cRow = new DocumentRowContext();
                cRow.Fields["Document_ConnectorName"] = ap.ProductName;
                cRow.Fields["Document_Schedule"] = ap.Schedule;
                cRow.Fields["Document_LastRan"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                cRow.Fields["Document_SLMTest"] = ap.PassedPortalTest ? "Green" : "Amber";
                cRow.Fields["Document_AggregationTest"] = ap.PassedAggregationTest ? "Green" : "Red";
                cRow.Fields["Document_ConnectorComment"] = ap.OrderReference;
                input.Connectors.Add(cRow);
            }
            else
            {
                var pRow = new DocumentRowContext();
                pRow.Fields["ProductName"] = ap.ProductName;
                pRow.Fields["Product"] = ap.ProductName;
                pRow.Fields["Product_State"] = state;
                pRow.Fields["ProductState"] = state;
                pRow.Fields["OrderRef"] = ap.OrderReference;
                pRow.Fields["QuickStats"] = string.IsNullOrWhiteSpace(ap.OrderReference) ? state : $"{state} ({ap.OrderReference})";
                input.Products.Add(pRow);
            }
        }

        foreach (var t in store.Tasks.Where(t =>
            (project is not null && t.ProjectId == project.Id) ||
            (!string.IsNullOrWhiteSpace(doc.ProjectName) && t.ProjectName.Equals(doc.ProjectName, StringComparison.OrdinalIgnoreCase))))
        {
            var tRow = new DocumentRowContext();
            tRow.Fields["Document_Task"] = t.TaskName;
            tRow.Fields["Document_TaskVersion"] = t.SowKey.Length == 0 && t.EstimatedHours > 0 ? $"{t.EstimatedHours:0.##}h" : "Standard";
            tRow.Fields["status"] = t.Status;
            input.Tasks.Add(tRow);
        }

        foreach (var srv in store.Servers.Where(sv => sv.AccountName.Equals(accountName, StringComparison.OrdinalIgnoreCase)))
        {
            var sRow = new DocumentRowContext();
            var driveSummary = string.Join(", ", srv.Drives.Select(d => $"{d.DriveName} {d.TotalGb}GB"));
            sRow.Fields["Document_ServerName"] = srv.ServerName;
            sRow.Fields["Document_ServerPurpose"] = srv.Purpose;
            sRow.Fields["Document_ApplicationVersion"] = srv.ApplicationVersion;
            sRow.Fields["Document_ServerApplicationVersion"] = srv.ApplicationVersion;
            sRow.Fields["Document_OperatingSystem"] = srv.OperatingSystem;
            sRow.Fields["Document_vCPU"] = srv.CpuSpec;
            sRow.Fields["Document_RAM"] = srv.RamGb > 0 ? $"{srv.RamGb} GB" : string.Empty;
            sRow.Fields["Document_DriveStorage"] = driveSummary;
            sRow.Fields["Document_ServerSpecifications"] = $"{srv.OperatingSystem} | {srv.CpuSpec} | {srv.RamGb} GB RAM";
            sRow.Fields["Document_ServerSpecificationRAG"] = srv.HardwareSpecStatus;
            sRow.Fields["Document_ServerSpecificationsComment"] = string.Empty;
            sRow.Fields["Document_ServerVersionComment"] = string.Empty;

            var nested = new List<DocumentRowContext>();
            foreach (var svc in srv.Services)
            {
                var pv = new DocumentRowContext();
                pv.Fields["Document_ServerPurpose"] = svc.ServiceName;
                pv.Fields["Document_ServerApplicationVersion"] = srv.ApplicationVersion;
                pv.Fields["rag"] = svc.Status.Equals("Running", StringComparison.OrdinalIgnoreCase) ? "Green" : "Red";
                pv.Fields["Document_ServerVersionComment"] = svc.Status;
                nested.Add(pv);
            }
            if (nested.Count == 0)
            {
                var pv = new DocumentRowContext();
                pv.Fields["Document_ServerPurpose"] = srv.Purpose;
                pv.Fields["Document_ServerApplicationVersion"] = srv.ApplicationVersion;
                pv.Fields["rag"] = srv.ApplicationVersionStatus;
                pv.Fields["Document_ServerVersionComment"] = string.Empty;
                nested.Add(pv);
            }
            sRow.NestedCollections["purposeVersions"] = nested;
            sRow.NestedCollections["Rows_ServerPurposeVersions"] = nested;
            input.Servers.Add(sRow);
        }

        if (doc.Content is { Count: > 0 })
        {
            DocumentDataResolver.ApplyTabContent(input, JsonSerializer.Serialize(doc.Content));
        }

        foreach (var asset in store.DocumentAssets.Where(a => a.ArchivedAt == null))
        {
            input.Assets.Add(new DocumentAssetData
            {
                Id = asset.Id,
                AssetKey = asset.AssetKey,
                Name = asset.Name,
                ContentType = asset.ContentType,
                Bytes = asset.ContentBytes
            });
        }

        return dataResolver.ResolveFromModel(input);
    }

    private static Dictionary<string, bool> BuildSectionFlags(
        DocumentSections? sections,
        Dictionary<string, bool>? flagsOverride)
    {
        var s = sections ?? new DocumentSections();
        var flags = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["includeSignOff"] = s.IncludeSignOff,
            ["includeCoverLogo"] = s.IncludeCoverLogo,
            ["includeCustomerOverview"] = s.IncludeCustomerOverview,
            ["includePlatformOverview"] = s.IncludePlatformOverview,
            ["includeSnowServers"] = s.IncludeSnowServers,
            ["includeServerSpecs"] = s.IncludeServerSpecs,
            ["includeSmaccSettings"] = s.IncludeSmaccSettings,
            ["includeAtlasPlatformSettings"] = s.IncludeAtlasPlatformSettings,
            ["includeCurrencyManagement"] = s.IncludeCurrencyManagement,
            ["includeSimConnectors"] = s.IncludeSimConnectors,
            ["includeConnectors"] = s.IncludeConnectors,
            ["includeUsers"] = s.IncludeUsers,
            ["includeSnowAgents"] = s.IncludeSnowAgents,
            ["includeAgents"] = s.IncludeAgents,
            ["includeAdditionalModules"] = s.IncludeAdditionalModules,
            ["includeOracleSettings"] = s.IncludeOracleSettings,
            ["includeHealthcheckAdvice"] = s.IncludeHealthcheckAdvice,
            ["includeRecommendations"] = s.IncludeRecommendations,
            ["includePlatformUtilisation"] = s.IncludePlatformUtilisation,
            ["includeCompliance"] = s.IncludeCompliance,
            ["includeAdDiscovery"] = s.IncludeAdDiscovery,
            ["includeQuarantine"] = s.IncludeQuarantine,
            ["includeCustomFields"] = s.IncludeCustomFields,
            ["includeCloudMetering"] = s.IncludeCloudMetering
        };

        if (flagsOverride is not null)
        {
            foreach (var kv in flagsOverride)
            {
                flags[kv.Key] = kv.Value;
            }
        }

        return flags;
    }

    private static bool IsSow(DocumentTemplate template, string? documentFormat)
        => SowApprovalPolicy.IsSowFormat(template.DocumentType) || SowApprovalPolicy.IsSowFormat(documentFormat);

    // Library clauses the author should have checked. For the editor only: the renderer never prints this.
    private static List<object> LegalReviewNotes(DocumentTemplateSchema schema, DocumentRenderContext ctx)
        => schema.Sections.Where(s => ShowWhenRule.Matches(s.ShowWhen, ctx.Answers))
            .SelectMany(s => s.Blocks.Where(b => b.IsShown(ctx.Answers)).SelectMany(b =>
                (b.StaticRows ?? [])
                    .Where(r => r.LegalReview && ShowWhenRule.Matches(r.ShowWhen, ctx.Answers))
                    .Select(r => (Id: r.ClauseId, Text: string.Join(" | ", r.Cells.OrderBy(c => c.Key).Select(c => c.Value))))
                    .Concat(b.LegalReview ? [(Id: b.ClauseId, Text: b.BodyTemplate ?? "Signature blocks")] : [])
                    .Select(c => (object)new { id = c.Id, section = s.Title, text = c.Text })))
            .ToList();

    private static List<string> ComputeMissingFields(DocumentTemplateSchema schema, DocumentRenderContext ctx)
    {
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var cf in schema.CustomFields)
        {
            var key = cf.Answer ? $"answers.{cf.Key}" : $"custom.{cf.Key}";
            if (cf.Required && ShowWhenRule.Matches(cf.ShowWhen, ctx.Answers) && string.IsNullOrWhiteSpace(ctx.ResolveScalar(key)))
            {
                missing.Add(key);
            }
        }

        foreach (var section in schema.Sections)
        {
            // Hidden blocks don't print, so their tokens can't be missing.
            if (!ShowWhenRule.Matches(section.ShowWhen, ctx.Answers)) continue;
            foreach (var block in section.Blocks.Where(b => b.IsShown(ctx.Answers)))
            {
                CheckTokens(block.Title, ctx, missing);
                CheckTokens(block.Subtitle, ctx, missing);
                CheckTokens(block.BodyTemplate, ctx, missing);

                var shownFields = (block.Columns ?? []).Where(c => ShowWhenRule.Matches(c.ShowWhen, ctx.Answers)).Select(c => c.Field).ToHashSet();
                foreach (var row in (block.StaticRows ?? []).Where(r => r is not null && ShowWhenRule.Matches(r.ShowWhen, ctx.Answers)))
                {
                    foreach (var cell in (row.Cells ?? []).Where(c => shownFields.Contains(c.Key)))
                    {
                        CheckTokens(cell.Value, ctx, missing);
                    }
                }
                if (block.MetadataPairs is not null)
                {
                    foreach (var pair in block.MetadataPairs)
                    {
                        CheckTokens(pair.ValueTemplate, ctx, missing);
                    }
                }
                if (block.Rows is not null)
                {
                    foreach (var row in block.Rows)
                    {
                        CheckTokens(row.ValueTemplate, ctx, missing);
                    }
                }
                if (block.Items is not null)
                {
                    foreach (var item in block.Items)
                    {
                        CheckTokens(item.ValueTemplate, ctx, missing);
                    }
                }
            }
        }

        return missing.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void CheckTokens(string? template, DocumentRenderContext ctx, HashSet<string> missing)
    {
        if (string.IsNullOrWhiteSpace(template)) return;
        foreach (Match match in TokenPattern().Matches(template))
        {
            var key = match.Groups[1].Value.Trim();
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (string.IsNullOrWhiteSpace(ctx.ResolveScalar(key)))
            {
                missing.Add(key);
            }
        }
    }

    private static PdfRenderOptions BuildPdfOptions(PageSettings? page)
    {
        page ??= new PageSettings();
        return new PdfRenderOptions
        {
            DisplayHeaderFooter = page.ShowHeaderLogo || page.ShowFooter,
            MarginTopInches = (page.MarginTopMm / 25.4).ToString("0.00", CultureInfo.InvariantCulture),
            MarginBottomInches = (page.MarginBottomMm / 25.4).ToString("0.00", CultureInfo.InvariantCulture),
            MarginLeftInches = (page.MarginLeftMm / 25.4).ToString("0.00", CultureInfo.InvariantCulture),
            MarginRightInches = (page.MarginRightMm / 25.4).ToString("0.00", CultureInfo.InvariantCulture),
            PrintBackground = true,
            PreferCssPageSize = true
        };
    }

    private static string ResolveArtifactType(string? documentType)
    {
        if (!string.IsNullOrWhiteSpace(documentType))
        {
            if (documentType.Contains("BuildSheet", StringComparison.OrdinalIgnoreCase))
            {
                return "BuildsheetPdf";
            }
            if (documentType.Contains("Healthcheck", StringComparison.OrdinalIgnoreCase))
            {
                return "HealthcheckPdf";
            }
        }

        return "CustomDocumentPdf";
    }

    private static string BuildDataSnapshotJson(DocumentRenderContext ctx)
    {
        var payload = new
        {
            scalars = ctx.Scalars,
            flags = ctx.Flags,
            customFields = ctx.CustomFields,
            recommendationCount = ctx.Recommendations.Count,
            collectionCounts = ctx.Collections.ToDictionary(k => k.Key, v => v.Value.Count, StringComparer.OrdinalIgnoreCase)
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private static Dictionary<string, string>? MergeCustomFields(
        string? json,
        Dictionary<string, string>? dict)
    {
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(json))
        {
            foreach (var kv in ParseStringDictionary(json))
            {
                merged[kv.Key] = kv.Value;
            }
        }
        if (dict is not null)
        {
            foreach (var kv in dict)
            {
                merged[kv.Key] = kv.Value;
            }
        }
        return merged.Count > 0 ? merged : null;
    }

    private static string BuildMergedCustomFieldsJson(string? existingJson, Dictionary<string, string>? overrides)
    {
        var merged = ParseStringDictionary(existingJson);
        if (overrides is not null)
        {
            foreach (var kv in overrides)
            {
                merged[kv.Key] = kv.Value;
            }
        }
        return JsonSerializer.Serialize(merged, JsonOptions);
    }

    private static Dictionary<string, string> ParseStringDictionary(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                    JsonValueKind.Null => string.Empty,
                    _ => prop.Value.GetRawText()
                };
            }
        }
        catch (JsonException)
        {
            // Ignore invalid JSON
        }
        return result;
    }

    private static bool IsUniqueConstraint23505(DbUpdateException ex)
    {
        Exception? current = ex;
        while (current is not null)
        {
            if (current is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                return true;
            }
            current = current.InnerException;
        }
        return false;
    }

    private static Guid ResolveDemoDocumentGuid(string docId)
    {
        if (Guid.TryParse(docId, out var parsed))
        {
            return parsed;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"samsync:demo:document:{docId}"));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    private static string ComputeSha256Hex(string input)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "document" : cleaned;
    }

    [GeneratedRegex(@"\{\{([^{}]+)\}\}", RegexOptions.Compiled)]
    private static partial Regex TokenPattern();
}
