using System.Net.Http.Json;

namespace Admin.Api.Services;

public sealed class AdminAutoEngineClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration)
{
    public const string HttpClientName = "auto-engine";

    private readonly string? _baseUrl = configuration["AUTO_ENGINE_URL"]?.Trim().TrimEnd('/');
    private readonly string? _internalKey = configuration["INTERNAL_SERVICE_KEY"]?.Trim();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_baseUrl);

    public Task<string?> GetRunsJsonAsync(CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Get, "/api/jobs/runs", null, ct);

    public Task<string?> TriggerJobJsonAsync(string jobName, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/jobs/trigger/{Uri.EscapeDataString(jobName)}", null, ct);

    public Task<string?> GetRulesJsonAsync(CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Get, "/api/rules", null, ct);

    public Task<string?> CreateRuleJsonAsync(object payload, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, "/api/rules", payload, ct);

    public Task<string?> UpdateRuleJsonAsync(Guid id, object payload, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Put, $"/api/rules/{id}", payload, ct);

    public Task<string?> ToggleRuleJsonAsync(Guid id, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/rules/{id}/toggle", null, ct);

    public Task<string?> DeleteRuleJsonAsync(Guid id, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Delete, $"/api/rules/{id}", null, ct);

    public Task<string?> RunRuleJsonAsync(Guid id, CancellationToken ct, string? record = null, bool dryRun = false)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/rules/{id}/run?dryRun={(dryRun ? "true" : "false")}{RecordQuery(record)}", null, ct);

    public Task<string?> TestRunJsonAsync(Guid? ruleId, object payload, CancellationToken ct, string? record = null)
        => SendJsonRequestAsync(HttpMethod.Post, (ruleId is null ? "/api/rules/test-run?" : $"/api/rules/test-run?ruleId={ruleId}") + RecordQuery(record), payload, ct);

    private static string RecordQuery(string? record)
        => string.IsNullOrWhiteSpace(record) ? "" : $"&record={Uri.EscapeDataString(record.Trim())}";

    public Task<string?> GetRuleRunsJsonAsync(Guid id, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Get, $"/api/rules/{id}/runs", null, ct);

    public Task<string?> NewInboundSecretJsonAsync(Guid id, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/rules/{id}/inbound-secret", null, ct);

    public Task<string?> InboundCallJsonAsync(Guid id, string secret, string payload, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/rules/{id}/inbound", new { secret, payload }, ct);

    public Task<string?> TestConnectorJsonAsync(Guid id, string? triggeredBy, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/connectors/{id}/test", new { triggeredBy }, ct);

    public Task<string?> TestDraftConnectorJsonAsync(object payload, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, "/api/connectors/test-draft", payload, ct);

    public Task<string?> ExchangeOAuthCodeJsonAsync(Guid id, string code, string redirectUri, Guid? actorUserId, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/connectors/{id}/oauth/exchange", new { code, redirectUri, actorUserId }, ct);

    public Task<string?> TestAllConnectorsJsonAsync(string? triggeredBy, bool includeDisabled, string? platformType, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, "/api/connectors/test-all", new { triggeredBy, includeDisabled, platformType }, ct, TimeSpan.FromSeconds(120));

    public Task<string?> PollConnectionJsonAsync(Guid id, string? triggeredBy, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/connectors/{id}/poll", new { triggeredBy }, ct, TimeSpan.FromSeconds(120));

    public Task<string?> PollDatasetJsonAsync(Guid datasetId, string? triggeredBy, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/connectors/datasets/{datasetId}/poll", new { triggeredBy }, ct, TimeSpan.FromSeconds(120));

    public Task<string?> ProcessOutboundJobsJsonAsync(int batchSize, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, "/api/connectors/outbound/process", new { batchSize }, ct, TimeSpan.FromSeconds(120));

    private async Task<string?> SendJsonRequestAsync(
        HttpMethod method,
        string path,
        object? body,
        CancellationToken ct,
        TimeSpan? timeout = null)
    {
        if (!IsConfigured) return null;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));

        using var req = new HttpRequestMessage(method, $"{_baseUrl}{path}");
        if (!string.IsNullOrEmpty(_internalKey))
        {
            req.Headers.Add("X-Internal-Key", _internalKey);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var res = await client.SendAsync(req, cts.Token);
        var text = await res.Content.ReadAsStringAsync(cts.Token);
        if (!res.IsSuccessStatusCode)
        {
            throw new AdminAutoEngineHttpException((int)res.StatusCode, text);
        }

        return string.IsNullOrWhiteSpace(text) ? "{}" : text;
    }
}

public sealed class AdminAutoEngineHttpException(int statusCode, string responseBody)
    : HttpRequestException($"AutoEngine returned HTTP {statusCode}: {responseBody}")
{
    public new int StatusCode { get; } = statusCode;
    public string ResponseBody { get; } = responseBody;
}
