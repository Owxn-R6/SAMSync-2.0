namespace SamSync.Api.Services;

public sealed class NotifyEngineClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<NotifyEngineClient> logger)
{
    public const string HttpClientName = "notify-engine";
    // The SSE connect has no retries: when the engine is down the caller falls back to local SSE straight away.
    public const string SseHttpClientName = "notify-engine-sse";

    private readonly string? _baseUrl = configuration["NOTIFY_ENGINE_URL"]?.Trim().TrimEnd('/');
    private readonly string? _internalKey = configuration["INTERNAL_SERVICE_KEY"]?.Trim();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_baseUrl);

    public void TriggerOutboxProcessFireAndForget()
    {
        if (!IsConfigured) return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var req = CreateRequest(HttpMethod.Post, "/api/outbox/process");
                var client = httpClientFactory.CreateClient(HttpClientName);
                using var res = await client.SendAsync(req, cts.Token);
                if (!res.IsSuccessStatusCode)
                {
                    logger.LogDebug("NotifyEngine outbox wake returned status {StatusCode}", (int)res.StatusCode);
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "NotifyEngine outbox wake-up call failed (worker polling will still pick up the event).");
            }
        });
    }

    public Task<string?> SendAdminNotificationJsonAsync(object payload, CancellationToken ct)
        => SendJsonRequestAsync(HttpMethod.Post, "/api/notifications/send", payload, ct);

    public async Task<bool> TryProxySseAsync(Guid? userId, HttpResponse targetResponse, CancellationToken ct)
    {
        if (!IsConfigured) return false;

        // The engine's stream without a user counts everybody's notifications, so it's only ever asked for one person's
        if (!userId.HasValue) return false;
        var path = $"/api/notifications/stream?userId={userId.Value}";

        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectCts.CancelAfter(TimeSpan.FromSeconds(10));

        HttpResponseMessage upstreamResponse;
        try
        {
            using var req = CreateRequest(HttpMethod.Get, path);
            var client = httpClientFactory.CreateClient(SseHttpClientName);
            upstreamResponse = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, connectCts.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Failed to connect to NotifyEngine SSE stream; falling back to local SSE.");
            return false;
        }

        using (upstreamResponse)
        {
            if (!upstreamResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("NotifyEngine SSE stream returned {StatusCode}; falling back to local SSE.", (int)upstreamResponse.StatusCode);
                return false;
            }

            await using var stream = await upstreamResponse.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[4096];
            while (!ct.IsCancellationRequested)
            {
                int bytesRead;
                try
                {
                    bytesRead = await stream.ReadAsync(buffer, ct);
                }
                catch (IOException ex) when (!ct.IsCancellationRequested)
                {
                    // The engine restarted, as on every deploy. End the stream: the browser opens a new one by itself.
                    logger.LogInformation("NotifyEngine SSE stream ended early: {Reason}", ex.Message);
                    break;
                }
                if (bytesRead == 0) break;

                await targetResponse.Body.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                await targetResponse.Body.FlushAsync(ct);
            }
        }

        return true;
    }

    private async Task<string?> SendJsonRequestAsync(
        HttpMethod method,
        string path,
        object? body,
        CancellationToken ct)
    {
        if (!IsConfigured) return null;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));

        using var req = CreateRequest(method, path);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var res = await client.SendAsync(req, cts.Token);
        var text = await res.Content.ReadAsStringAsync(cts.Token);
        if (!res.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"NotifyEngine {method} {path} returned HTTP {(int)res.StatusCode}: {text}");
        }

        return string.IsNullOrWhiteSpace(text) ? "{}" : text;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativePath)
    {
        var req = new HttpRequestMessage(method, $"{_baseUrl}{relativePath}");
        if (!string.IsNullOrEmpty(_internalKey))
        {
            req.Headers.Add("X-Internal-Key", _internalKey);
        }

        return req;
    }
}
