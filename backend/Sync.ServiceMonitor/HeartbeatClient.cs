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

public sealed class HeartbeatClient : IHeartbeatClient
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
