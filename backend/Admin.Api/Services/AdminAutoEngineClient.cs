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

    public Task<string?> RunRuleJsonAsync(Guid id, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, $"/api/rules/{id}/run", null, ct);

    private async Task<string?> SendJsonRequestAsync(
        HttpMethod method,
        string path,
        object? body,
        CancellationToken ct)
    {
        if (!IsConfigured) return null;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));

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
