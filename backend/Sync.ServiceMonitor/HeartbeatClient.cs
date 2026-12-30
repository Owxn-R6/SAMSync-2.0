using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Sync.ServiceMonitor;

public interface IHeartbeatClient
{
    Task SendHeartbeatAsync(HeartbeatPayload payload, CancellationToken ct);
}

public sealed record MonitorUpdateResponse(UpdateOffer? Update, PushedSettings? Settings);

public interface IUpdateClient
{
    /// <summary>Null when this Sync (or this sign-in) does not do updates.</summary>
    Task<MonitorUpdateResponse?> CheckForUpdateAsync(string version, int settingsRevision, CancellationToken ct);

    /// <summary>Writes the installer to <paramref name="destination"/>, never more than <paramref name="size"/> bytes.</summary>
    Task DownloadMsiAsync(string version, Stream destination, long size, CancellationToken ct);
}

public sealed class HeartbeatClient : IHeartbeatClient, IUpdateClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly MonitorOptions _options;
    private readonly TimeProvider _clock;
    private readonly Uri _baseUri;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private string? _cachedToken;
    private DateTimeOffset _tokenExpiresAt;

    public HeartbeatClient(HttpClient http, IOptions<MonitorOptions> options, TimeProvider? clock = null)
    {
        _http = http;
        _options = options.Value;
        _clock = clock ?? TimeProvider.System;
        _options.Validate();
        _baseUri = _options.ValidateBaseUrl();
    }

    public async Task SendHeartbeatAsync(HeartbeatPayload payload, CancellationToken ct)
    {
        var token = await GetAccessTokenAsync(forceRefresh: false, ct);
        using var response = await PostHeartbeatAsync(token, payload, ct);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            token = await GetAccessTokenAsync(forceRefresh: true, ct);
            using var retry = await PostHeartbeatAsync(token, payload, ct);
            retry.EnsureSuccessStatusCode();
            return;
        }

        response.EnsureSuccessStatusCode();
    }

    public async Task<MonitorUpdateResponse?> CheckForUpdateAsync(string version, int settingsRevision, CancellationToken ct)
    {
        using var response = await GetAsync(
            $"api/servers/monitor-update?version={Uri.EscapeDataString(version)}&settingsRevision={settingsRevision}",
            HttpCompletionOption.ResponseContentRead, ct);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<MonitorUpdateResponse>(JsonOptions, ct);
    }

    public async Task DownloadMsiAsync(string version, Stream destination, long size, CancellationToken ct)
    {
        // Headers only, so the client's 30s timeout does not cut off a large file; ct bounds the rest
        using var response = await GetAsync(
            $"api/servers/monitor-update/{Uri.EscapeDataString(version)}/msi", HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while (true)
        {
            try
            {
                read = await source.ReadAsync(buffer, ct);
            }
            catch (IOException ex)
            {
                throw new HttpRequestException("The download was interrupted.", ex); // network, not the release
            }

            if (read == 0) return;
            total += read;
            if (total > size) throw new InvalidDataException("The download is larger than the signed release.");
            await destination.WriteAsync(buffer.AsMemory(0, read), ct);
        }
    }

    private async Task<HttpResponseMessage> GetAsync(string path, HttpCompletionOption completion, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await GetAccessTokenAsync(forceRefresh: attempt > 0, ct);
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(_baseUri, path));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("X-Requested-With", "SamSync");
            var response = await _http.SendAsync(req, completion, ct);
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 0) return response;
            response.Dispose();
        }
    }

    private async Task<HttpResponseMessage> PostHeartbeatAsync(string token, HeartbeatPayload payload, CancellationToken ct)
    {
        var endpoint = new Uri(_baseUri, "api/servers/heartbeat");
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Requested-With", "SamSync");
        return await _http.SendAsync(req, ct);
    }

    private async Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (!forceRefresh && _cachedToken is not null && now < _tokenExpiresAt)
        {
            return _cachedToken;
        }

        await _tokenLock.WaitAsync(ct);
        try
        {
            now = _clock.GetUtcNow();
            if (!forceRefresh && _cachedToken is not null && now < _tokenExpiresAt)
            {
                return _cachedToken;
            }

            var endpoint = new Uri(_baseUri, "api/auth/token");
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = _options.ClientId.Trim(),
                    ["client_secret"] = _options.ClientSecret.Trim()
                })
            };
            req.Headers.Add("X-Requested-With", "SamSync");

            using var resp = await _http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();

            var body = await resp.Content.ReadFromJsonAsync<TokenResponse>(JsonOptions, ct)
                ?? throw new InvalidOperationException("Sync auth token response was empty.");

            if (string.IsNullOrWhiteSpace(body.AccessToken))
            {
                throw new InvalidOperationException("Sync auth token response did not contain an access_token.");
            }

            var lifetime = Math.Max(10, body.ExpiresIn);
            var buffer = lifetime > 120 ? 60 : lifetime / 2;
            _cachedToken = body.AccessToken;
            _tokenExpiresAt = _clock.GetUtcNow().AddSeconds(lifetime - buffer);
            return _cachedToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private sealed record TokenResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("access_token")] string AccessToken,
        [property: System.Text.Json.Serialization.JsonPropertyName("expires_in")] int ExpiresIn);
}
