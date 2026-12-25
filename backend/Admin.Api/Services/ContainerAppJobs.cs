using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;

namespace Admin.Api.Services;

/// <summary>A Container Apps job's newest run.</summary>
public sealed record JobExecution(DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, string? Status)
{
    public bool Running => Status is "Running" or "Processing";
}

/// <summary>Issue #565: starts the scheduled Container Apps jobs (connector poller, Flexera cases and release notes) and reads their runs.</summary>
public interface IContainerAppJobs
{
    bool IsConfigured { get; }
    Task<JobExecution?> LatestAsync(string job, CancellationToken ct);
    Task StartAsync(string job, CancellationToken ct);
}

/// <summary>
/// Through Azure Resource Manager, as the admin console's own identity, which main.bicep gives a role that can only start these jobs
/// and read their runs. CONTAINER_APP_JOB_ID_FORMAT (set by main.bicep) is each job's resource ID with {0} for its short name.
/// </summary>
public sealed class ArmContainerAppJobs(IHttpClientFactory httpClientFactory, IConfiguration configuration) : IContainerAppJobs
{
    public const string Setting = "CONTAINER_APP_JOB_ID_FORMAT", HttpClientName = "azure-management";
    private const string Arm = "https://management.azure.com", ApiVersion = "api-version=2024-03-01";
    private static readonly TokenCredential Credential = new DefaultAzureCredential();
    private readonly string? _format = configuration[Setting]?.Trim();

    public bool IsConfigured => _format is { Length: > 0 } f && f.StartsWith("/subscriptions/", StringComparison.OrdinalIgnoreCase) && f.Contains("{0}");

    // shortcut: reads only the first page of runs (Azure keeps about 100); follow nextLink if a job ever runs more often than that
    public async Task<JobExecution?> LatestAsync(string job, CancellationToken ct)
    {
        using var res = await SendAsync(HttpMethod.Get, $"{Url(job)}/executions?{ApiVersion}", ct);
        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        JobExecution? latest = null;
        if (!doc.RootElement.TryGetProperty("value", out var runs) || runs.ValueKind != JsonValueKind.Array) return null;
        foreach (var run in runs.EnumerateArray())
        {
            if (!run.TryGetProperty("properties", out var p)) continue;
            var started = Time(p, "startTime");
            if (latest is not null && (started ?? DateTimeOffset.MinValue) <= (latest.StartedAt ?? DateTimeOffset.MinValue)) continue;
            latest = new JobExecution(started, Time(p, "endTime"), p.TryGetProperty("status", out var s) ? s.GetString() : null);
        }
        return latest;
    }

    public async Task StartAsync(string job, CancellationToken ct)
    {
        using var _ = await SendAsync(HttpMethod.Post, $"{Url(job)}/start?{ApiVersion}", ct);
    }

    private string Url(string job) => Arm + string.Format(CultureInfo.InvariantCulture, _format!, job);

    private static DateTimeOffset? Time(JsonElement p, string name) =>
        p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, CancellationToken ct)
    {
        var token = await Credential.GetTokenAsync(new TokenRequestContext([$"{Arm}/.default"]), ct);
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        if (method == HttpMethod.Post) req.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        var res = await httpClientFactory.CreateClient(HttpClientName).SendAsync(req, ct);
        if (res.IsSuccessStatusCode) return res;
        res.Dispose();
        // Not Azure's answer: the caller shows its own words, and Azure's log has the rest
        throw new HttpRequestException($"Azure answered {(int)res.StatusCode} for the job {method} request.", null, res.StatusCode);
    }
}
