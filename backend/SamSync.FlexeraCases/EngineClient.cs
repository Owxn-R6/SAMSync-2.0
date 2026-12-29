using System.Net.Http.Json;
using System.Text.Json;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Adapters;

namespace SamSync.FlexeraCases;

/// <summary>One record for the engine: the source's own id, the record as JSON, and when the source last changed it.</summary>
public sealed record PushedRecord(string ExternalId, string PayloadJson, DateTimeOffset? SourceUpdatedAt);

/// <summary>Sends a run's result to the automation engine (POST /api/connectors/ingest), which saves the records.</summary>
public sealed class EngineClient(HttpClient http, Uri engineUrl, string? internalKey, string? jobKey = null)
{
    public const string DatasetKey = "cases";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public EngineClient(HttpClient http, JobSettings settings)
        : this(http, settings.EngineUrl, settings.InternalKey, settings.JobKey)
    {
    }

    /// <summary>Asks the engine for the sign-in (issue #666). Both null: the connection has none yet.</summary>
    public static async Task<(FlexeraCommunitySignIn? SignIn, string? Error)> GetSignInAsync(
        HttpClient http, Uri engineUrl, string jobKey, Guid? connectionId, CancellationToken ct)
    {
        try
        {
            // Issue #735: the engine answers 400 to an empty connectionId=, so it is left off when there's none
            var query = connectionId is null ? "" : $"?connectionId={connectionId}";
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(engineUrl, "/api/flexera-job/sign-in" + query));
            req.Headers.Add("X-Job-Key", jobKey);
            using var resp = await http.SendAsync(req, ct);
            // The engine's own error only; a good answer holds the sign-in, so its body is never logged
            var engineError = resp.IsSuccessStatusCode ? null : await ReadErrorAsync(resp, ct);
            Console.WriteLine(JsonSerializer.Serialize(new { level = engineError is null && resp.IsSuccessStatusCode ? "info" : "error", job = "flexera-cases", step = "sign-in", status = (int)resp.StatusCode, error = engineError }, Json));
            if (resp.StatusCode == System.Net.HttpStatusCode.NoContent) return (null, null);
            if (resp.IsSuccessStatusCode) return (await resp.Content.ReadFromJsonAsync<FlexeraCommunitySignIn>(Json, ct), null);
            // 409 is the engine's own explanation (such as "switched off"); anything else is its status and what it said
            var error = resp.StatusCode == System.Net.HttpStatusCode.Conflict && engineError is not null
                ? engineError
                : $"The automation engine wouldn't give the Flexera sign-in: HTTP {(int)resp.StatusCode}.{(engineError is null ? "" : " " + engineError)}";
            return (null, error);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            // The type only: a JSON error's text can quote the response
            return (null, $"Couldn't get the Flexera sign-in from the automation engine: {ex.GetType().Name}.");
        }
    }

    /// <summary>The "error" (or problem "title") of an engine refusal; null when its body has neither.</summary>
    private static async Task<string?> ReadErrorAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            var body = await resp.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            if (body.ValueKind != JsonValueKind.Object) return null;
            return (body.TryGetProperty("error", out var e) || body.TryGetProperty("title", out e)) && e.ValueKind == JsonValueKind.String
                ? e.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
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
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(engineUrl, jobKey is null ? "/api/connectors/ingest" : "/api/flexera-job/cases"))
        {
            Content = JsonContent.Create(request, options: Json),
        };
        if (jobKey is not null)
        {
            req.Headers.Add("X-Job-Key", jobKey);
        }
        else if (internalKey is not null)
        {
            req.Headers.Add("X-Internal-Key", internalKey);
        }

        using var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        return (resp.IsSuccessStatusCode, $"HTTP {(int)resp.StatusCode}: {(body.Length > 500 ? body[..500] : body)}");
    }
}
