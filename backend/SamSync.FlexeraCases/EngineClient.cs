using System.Net.Http.Json;
using System.Text.Json;
using SamSyncOrbit.Connectors.Adapters;

namespace SamSync.FlexeraCases;

/// <summary>One record for the engine: the source's own id, the record as JSON, and when the source last changed it.</summary>
public sealed record PushedRecord(string ExternalId, string PayloadJson, DateTimeOffset? SourceUpdatedAt);

/// <summary>Sends a run's result to the automation engine (POST /api/connectors/ingest), which saves the records.</summary>
public sealed class EngineClient(HttpClient http, Uri engineUrl, string? internalKey)
{
    public const string DatasetKey = "cases";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public EngineClient(HttpClient http, JobSettings settings)
        : this(http, settings.EngineUrl, settings.InternalKey)
    {
    }

    internal static object BuildRequest(JobSettings settings, bool succeeded, string message, IReadOnlyList<FlexeraCase> cases)
        => BuildRequest(
            FlexeraCommunityConnectorAdapter.Platform,
            DatasetKey,
            settings.ConnectionId,
            succeeded,
            settings.Scrub(message),
            "FlexeraCaseJob",
            cases.Select(c => new PushedRecord(c.CaseNumber, JsonSerializer.Serialize(c, Json), c.LastModifiedDate)).ToList());

    internal static object BuildRequest(
        string platformType, string datasetKey, Guid? connectionId, bool succeeded, string message, string triggeredBy,
        IReadOnlyList<PushedRecord> records)
        => new
        {
            platformType,
            datasetKey,
            connectionId,
            succeeded,
            message,
            triggeredBy,
            records = succeeded
                ? records.Select(r => new
                {
                    externalId = r.ExternalId,
                    payloadJson = r.PayloadJson,
                    sourceUpdatedAt = r.SourceUpdatedAt,
                }).ToList()
                : [],
        };

    public Task<(bool Ok, string Detail)> SendAsync(JobSettings settings, bool succeeded, string message, IReadOnlyList<FlexeraCase> cases, CancellationToken ct)
        => PostAsync(BuildRequest(settings, succeeded, message, cases), ct);

    public async Task<(bool Ok, string Detail)> PostAsync(object request, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(engineUrl, "/api/connectors/ingest"))
        {
            Content = JsonContent.Create(request, options: Json),
        };
        if (internalKey is not null)
        {
            req.Headers.Add("X-Internal-Key", internalKey);
        }

        using var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return (resp.IsSuccessStatusCode, $"HTTP {(int)resp.StatusCode}: {(body.Length > 500 ? body[..500] : body)}");
    }
}
