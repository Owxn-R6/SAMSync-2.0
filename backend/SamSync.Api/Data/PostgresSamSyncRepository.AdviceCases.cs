using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Issue #434: ServiceNow case requests from a health check's advice, kept for review the way ORBIT's are (never sent).
public sealed partial class PostgresSamSyncRepository
{
    // KEEP IN STEP: the app and table names in platform.record_servicenow_case_request, db/070 and db/080
    private const string AdviceApp = "samsync", AdviceTable = "samsync.document_recommendations";

    public async Task<AdviceCases?> GetAdviceCasesAsync(string documentId, CancellationToken ct = default)
    {
        if (await FindAdviceDocumentAsync(documentId, ct) is not { } found) return null;
        var (doc, account) = found;
        var recs = await db.DocumentRecommendations.AsNoTracking()
            .Where(r => r.DocumentId == doc.Id && r.ArchivedAt == null)
            .Select(r => new { r.Id, r.Title })
            .ToListAsync(ct);
        var entities = recs.ToDictionary(r => r.Id, r => AdviceEntity(account.Name, AdviceIssue(doc.Id, r.Title)));
        var ids = entities.Values.Distinct().ToList();
        var latest = (await db.OutboundSyncJobs.AsNoTracking()
                .Where(j => j.SourceApp == AdviceApp && j.EntityTable == AdviceTable && j.Operation == "Create" && ids.Contains(j.EntityId))
                .ToListAsync(ct))
            .GroupBy(j => j.EntityId)
            .ToDictionary(g => g.Key, g => g.MaxBy(j => j.CreatedAt)!);

        var items = recs
            .Where(r => latest.ContainsKey(entities[r.Id]))
            .Select(r => ToAdviceStatus(r.Id, latest[entities[r.Id]]))
            .ToList();
        return new AdviceCases(account.Name, account.ServicenowAccountId ?? string.Empty, items);
    }

    public async Task<AdviceCaseResult> RaiseAdviceCaseAsync(string documentId, string recommendationId, AdviceCaseRequest request, string actorEmail, CancellationToken ct = default)
    {
        if (await FindAdviceDocumentAsync(documentId, ct) is not { } found || !Guid.TryParse(recommendationId, out var recId)) return new(404);
        var (doc, account) = found;
        var rec = await db.DocumentRecommendations.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == recId && r.DocumentId == doc.Id && r.ArchivedAt == null, ct);
        if (rec is null) return new(404);
        if (!db.Database.IsRelational()) return new(409, "ServiceNow case requests need the database.");

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var issue = AdviceIssue(doc.Id, rec.Title);
        // The same field names as ORBIT's requests (NotSentList.cs). raised_by and raised_at are for whoever checks the list; ServiceNow has no such fields
        var fields = new Dictionary<string, string>
        {
            ["short_description"] = request.ShortDescription!.Trim(),
            ["comments"] = request.Details!.Trim(),
            ["category"] = request.Category?.Trim() ?? "",
            ["subcategory"] = request.Subcategory?.Trim() ?? "",
            ["priority"] = CaseRaising.PriorityCode(request.Priority!),
            ["work_notes"] = $"From the health check \"{doc.DocumentName}\" of {doc.DocumentDate:yyyy-MM-dd}, advice: {rec.Severity}.",
            ["correlation_id"] = "SAMSYNC|" + issue,
            ["raised_by"] = actor?.FullName ?? actorEmail,
            ["raised_at"] = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        };

        Guid jobId;
        try
        {
            // The one shared function decides everything else, exactly as for ORBIT: one request per item, the connection, the ids, and always 'NotSent'
            jobId = (await db.Database
                .SqlQuery<Guid>($"SELECT platform.record_servicenow_case_request({AdviceApp}, {account.Name}, {issue}, {JsonSerializer.Serialize(fields, JsonOptions)}::jsonb) AS \"Value\"")
                .ToListAsync(ct)).Single();
        }
        // P0001 is the function's own message, written to be read
        catch (Exception e) when ((e as PostgresException ?? e.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.RaiseException } pg)
        {
            return new(409, pg.MessageText);
        }

        AddAuditLog(actor?.Id, actorEmail, "AdviceCaseRequested", "samsync", "document_recommendations", rec.Id,
            new { documentId = doc.Id, jobId, rec.Title, status = "NotSent" }, now);
        await db.SaveChangesAsync(ct);

        var job = await db.OutboundSyncJobs.AsNoTracking().FirstAsync(j => j.Id == jobId, ct);
        return new(200, Item: ToAdviceStatus(rec.Id, job));
    }

    private async Task<(SamDocumentEntity Doc, SharedAccount Account)?> FindAdviceDocumentAsync(string documentId, CancellationToken ct)
    {
        if (!Guid.TryParse(documentId, out var docId)) return null;
        var doc = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == docId && d.ArchivedAt == null, ct);
        var account = doc is null ? null : await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == doc.AccountId, ct);
        return doc is null || account is null ? null : (doc, account);
    }

    // Advice items get new ids each time the document is saved, so an item is known by its document and title
    private static string AdviceIssue(Guid documentId, string title) => $"healthcheck|{documentId:N}|{title.Trim()}";

    /// <summary>The entity id db/070 gives a request: md5(customer, newline, issue) read as a uuid.</summary>
    private static Guid AdviceEntity(string customer, string issue)
        => Guid.ParseExact(Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(customer + "\n" + issue))), "N");

    private static AdviceCaseStatus ToAdviceStatus(Guid recommendationId, PlatformOutboundSyncJob job)
    {
        using var payload = JsonDocument.Parse(job.PayloadJson);
        var by = payload.RootElement.TryGetProperty("raised_by", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString()! : "";
        return new(recommendationId.ToString(), job.Status, by,
            job.CreatedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
    }
}
