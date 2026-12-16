using System.Net.Http.Json;
using System.Text.Json;
using SamSyncOrbit.Connectors.Adapters;

namespace SamSync.FlexeraCases;

/// <summary>Sends a run's result to the automation engine (POST /api/connectors/ingest), which saves the cases.</summary>
public sealed class EngineClient(HttpClient http, JobSettings settings)
{
    public const string DatasetKey = "cases";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static object BuildRequest(JobSettings settings, bool succeeded, string message, IReadOnlyList<FlexeraCase> cases)
        => new
        {
            platformType = FlexeraCommunityConnectorAdapter.Platform,
            datasetKey = DatasetKey,
            connectionId = settings.ConnectionId,
            succeeded,
            message = settings.Scrub(message),
            triggeredBy = "FlexeraCaseJob",
            records = succeeded
                ? cases.Select(c => new
                {
                    externalId = c.CaseNumber,
                    payloadJson = JsonSerializer.Serialize(c, Json),
                    sourceUpdatedAt = c.LastModifiedDate,
                }).ToList()
                : [],
        };

    public async Task<(bool Ok, string Detail)> SendAsync(bool succeeded, string message, IReadOnlyList<FlexeraCase> cases, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.EngineUrl, "/api/connectors/ingest"))
        {
            Content = JsonContent.Create(BuildRequest(settings, succeeded, message, cases), options: Json),
        };
        if (settings.InternalKey is not null)
        {
            req.Headers.Add("X-Internal-Key", settings.InternalKey);
        }

        using var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return (resp.IsSuccessStatusCode, $"HTTP {(int)resp.StatusCode}: {(body.Length > 500 ? body[..500] : body)}");
    }
}
