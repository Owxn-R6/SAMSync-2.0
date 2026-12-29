using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.Connectors.Adapters;

public abstract class ConnectorAdapterBase(
    OutboundUrlValidator urlValidator,
    IConnectorHttpClientFactory? httpClientFactory = null) : IConnectorAdapter
{
    private readonly IConnectorHttpClientFactory _httpClientFactory =
        httpClientFactory ?? new ValidatedSocketsHttpClientFactory(urlValidator);

    protected OutboundUrlValidator UrlValidator { get; } = urlValidator ?? throw new ArgumentNullException(nameof(urlValidator));

    public abstract string PlatformType { get; }

    public abstract Task<ConnectorTestResult> TestConnectionAsync(
        ConnectorConnectionContext ctx,
        CancellationToken ct = default);

    public abstract Task<ConnectorPollResult> PollDatasetAsync(
        ConnectorConnectionContext ctx,
        ConnectorPollRequest request,
        CancellationToken ct = default);

    public virtual Task<ConnectorOutboundResult> PushOutboundAsync(
        ConnectorConnectionContext ctx,
        ConnectorOutboundRequest request,
        CancellationToken ct = default)
        => Task.FromResult(new ConnectorOutboundResult(
            Succeeded: false,
            ExternalId: null,
            ExternalNumber: null,
            HttpStatusCode: null,
            ResponseJson: null,
            Message: $"Outbound sync is not supported for platform '{ctx.PlatformType}'."));

    protected static string NormalizeBaseUrl(string? baseUrl)
        => (baseUrl ?? string.Empty).Trim().TrimEnd('/');

    protected static string CombineUrl(string baseUrl, string relativeOrQuery)
    {
        var cleanBase = NormalizeBaseUrl(baseUrl);
        if (relativeOrQuery.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            relativeOrQuery.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return relativeOrQuery;
        }

        if (string.IsNullOrEmpty(relativeOrQuery))
        {
            return cleanBase;
        }

        return relativeOrQuery.StartsWith('/')
            ? $"{cleanBase}{relativeOrQuery}"
            : $"{cleanBase}/{relativeOrQuery}";
    }

    protected static string ResolveNextPageUrl(string baseUrl, string nextLink)
    {
        var trimmed = nextLink.Trim();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ConnectorSsrfException("Protocol-relative pagination nextLink URLs are blocked.");
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var nextUri))
        {
            if (Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var baseUri) &&
                !string.Equals(nextUri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase))
            {
                throw new ConnectorSsrfException(
                    $"Pagination nextLink host '{nextUri.Host}' does not match connection host '{baseUri.Host}'.");
            }

            return trimmed;
        }

        return CombineUrl(baseUrl, trimmed);
    }

    public const string AuthorizationCodeAuthMode = "OAuthAuthorizationCode";

    protected async Task<(string? AccessToken, ConnectorSsrfException? SsrfError, string? ErrorMessage, int? StatusCode)> ResolveAuthAsync(
        ConnectorConnectionContext ctx,
        string defaultTokenPath,
        CancellationToken ct)
    {
        var creds = ctx.Credentials;
        var authMode = (ctx.AuthMode ?? string.Empty).Trim();

        if (string.Equals(authMode, AuthorizationCodeAuthMode, StringComparison.OrdinalIgnoreCase))
        {
            if (creds is null || string.IsNullOrWhiteSpace(creds.ClientId) || string.IsNullOrWhiteSpace(creds.ClientSecret))
            {
                return (null, null, "OAuth sign-in needs the client ID and client secret saved on the connection.", null);
            }

            if (string.IsNullOrWhiteSpace(creds.RefreshToken))
            {
                return (null, null, "Not signed in yet. Use 'Sign in' on the connection to connect a user account.", null);
            }

            var refresh = await RequestTokenAsync(ctx, defaultTokenPath, new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = creds.ClientId.Trim(),
                ["client_secret"] = creds.ClientSecret.Trim(),
                ["refresh_token"] = creds.RefreshToken.Trim(),
            }, ct);

            if (refresh.ErrorMessage is not null && refresh.StatusCode is 400 or 401)
            {
                return (null, refresh.SsrfError,
                    $"{refresh.ErrorMessage} The sign-in may have expired or been revoked: sign in again on the connection.",
                    refresh.StatusCode);
            }

            if (refresh.AccessToken is not null &&
                !string.IsNullOrWhiteSpace(refresh.RefreshToken) &&
                !string.Equals(refresh.RefreshToken, creds.RefreshToken, StringComparison.Ordinal) &&
                ctx.OnRefreshTokenRotated is not null)
            {
                await ctx.OnRefreshTokenRotated(refresh.RefreshToken, ct);
            }

            return (refresh.AccessToken, refresh.SsrfError, refresh.ErrorMessage, refresh.StatusCode);
        }

        if (string.Equals(authMode, "OAuthClientCredentials", StringComparison.OrdinalIgnoreCase))
        {
            if (creds is null)
            {
                return (null, null, "OAuthClientCredentials requires credentials (clientId and clientSecret or bearerToken).", null);
            }

            if (!string.IsNullOrWhiteSpace(creds.BearerToken) &&
                string.IsNullOrWhiteSpace(creds.ClientSecret))
            {
                return (creds.BearerToken.Trim(), null, null, null);
            }

            if (string.IsNullOrWhiteSpace(creds.ClientId) || string.IsNullOrWhiteSpace(creds.ClientSecret))
            {
                // Validate the token URL first so a blocked address is still reported as SSRF.
                try
                {
                    await UrlValidator.ValidateAsync(ResolveTokenUrl(ctx, defaultTokenPath), ct);
                }
                catch (ConnectorSsrfException ex)
                {
                    return (null, ex, ScrubForContext(ex.Message, creds), null);
                }

                return (null, null, "OAuth2 client_credentials requires both clientId and clientSecret.", null);
            }

            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = creds.ClientId.Trim(),
                ["client_secret"] = creds.ClientSecret.Trim(),
            };
            if (!string.IsNullOrWhiteSpace(creds.Scope))
            {
                form["scope"] = creds.Scope.Trim();
            }

            var result = await RequestTokenAsync(ctx, defaultTokenPath, form, ct);
            return (result.AccessToken, result.SsrfError, result.ErrorMessage, result.StatusCode);
        }

        return (creds?.BearerToken?.Trim(), null, null, null);
    }

    /// <summary>
    /// Swaps the one-time code from an OAuth authorization-code sign-in for tokens. The caller stores the refresh token.
    /// The redirect URI must be the exact one sent to the authorize page.
    /// </summary>
    protected async Task<OAuthCodeExchangeResult> ExchangeAuthorizationCodeCoreAsync(
        ConnectorConnectionContext ctx,
        string defaultTokenPath,
        string code,
        string redirectUri,
        CancellationToken ct)
    {
        var creds = ctx.Credentials;
        if (creds is null || string.IsNullOrWhiteSpace(creds.ClientId) || string.IsNullOrWhiteSpace(creds.ClientSecret))
        {
            return new OAuthCodeExchangeResult(false, null, null, "Save the client ID and client secret on the connection before signing in.");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return new OAuthCodeExchangeResult(false, null, null, "The sign-in did not return a code.");
        }

        var result = await RequestTokenAsync(ctx, defaultTokenPath, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = creds.ClientId.Trim(),
            ["client_secret"] = creds.ClientSecret.Trim(),
            ["code"] = code.Trim(),
            ["redirect_uri"] = redirectUri,
        }, ct, extraSecrets: code);

        if (result.ErrorMessage is not null)
        {
            return new OAuthCodeExchangeResult(false, result.StatusCode, null, result.ErrorMessage, result.SsrfError is not null);
        }

        if (string.IsNullOrWhiteSpace(result.RefreshToken))
        {
            return new OAuthCodeExchangeResult(false, result.StatusCode, null,
                "The token endpoint did not return a refresh token, so Sync could not stay signed in. Check that the OAuth app allows refresh tokens.");
        }

        return new OAuthCodeExchangeResult(true, result.StatusCode, result.RefreshToken.Trim(), "Signed in.");
    }

    private string ResolveTokenUrl(ConnectorConnectionContext ctx, string defaultTokenPath)
        => !string.IsNullOrWhiteSpace(ctx.Credentials?.TokenUrl)
            ? ctx.Credentials!.TokenUrl!.Trim()
            : CombineUrl(ctx.BaseUrl, defaultTokenPath);

    private async Task<(string? AccessToken, string? RefreshToken, ConnectorSsrfException? SsrfError, string? ErrorMessage, int? StatusCode)> RequestTokenAsync(
        ConnectorConnectionContext ctx,
        string defaultTokenPath,
        Dictionary<string, string> form,
        CancellationToken ct,
        string? extraSecrets = null)
    {
        var creds = ctx.Credentials;
        var scrubCreds = extraSecrets is null || creds is null
            ? creds
            : creds with { BearerToken = extraSecrets };

        ValidatedUriResult validatedTokenUri;
        try
        {
            validatedTokenUri = await UrlValidator.ValidateAsync(ResolveTokenUrl(ctx, defaultTokenPath), ct);
        }
        catch (ConnectorSsrfException ex)
        {
            return (null, null, ex, ScrubForContext(ex.Message, scrubCreds), null);
        }

        using var client = _httpClientFactory.CreateClient(validatedTokenUri, TimeSpan.FromSeconds(20));
        using var tokenReq = new HttpRequestMessage(HttpMethod.Post, validatedTokenUri.Uri)
        {
            Content = new FormUrlEncodedContent(form)
        };
        tokenReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var resp = await client.SendAsync(tokenReq, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        var statusCode = (int)resp.StatusCode;

        if (!resp.IsSuccessStatusCode)
        {
            return (null, null, null, $"OAuth2 token request failed with HTTP {statusCode}: {ScrubForContext(Truncate(body, 300), scrubCreds)}", statusCode);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("access_token", out var tokenProp) &&
                tokenProp.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(tokenProp.GetString()))
            {
                string? refreshToken = null;
                if (doc.RootElement.TryGetProperty("refresh_token", out var refreshProp) &&
                    refreshProp.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(refreshProp.GetString()))
                {
                    refreshToken = refreshProp.GetString()!.Trim();
                }

                return (tokenProp.GetString()!.Trim(), refreshToken, null, null, statusCode);
            }
        }
        catch (JsonException)
        {
            // Handled below
        }

        return (null, null, null, "OAuth2 token endpoint did not return an access_token.", statusCode);
    }

    protected static void ApplyAuthHeaders(HttpRequestMessage request, ConnectorConnectionContext ctx, string? oauthToken)
    {
        var creds = ctx.Credentials;
        var authMode = (ctx.AuthMode ?? string.Empty).Trim();

        if (!string.IsNullOrWhiteSpace(oauthToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", oauthToken);
        }
        else if (creds is not null)
        {
            if (string.Equals(authMode, "BearerToken", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(authMode, "ManagedIdentity", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(authMode, "OBO", StringComparison.OrdinalIgnoreCase))
            {
                var token = FirstNonBlank(creds.BearerToken, creds.ApiKey);
                if (!string.IsNullOrWhiteSpace(token))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }
            }
            else if (string.Equals(authMode, "BasicApiKey", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(authMode, "Basic", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(creds.Username))
                {
                    var secret = FirstNonBlank(creds.Password, creds.ClientSecret, creds.ApiKey) ?? string.Empty;
                    var raw = $"{creds.Username.Trim()}:{secret}";
                    var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
                    request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encoded);
                }

                if (!string.IsNullOrWhiteSpace(creds.ApiKey))
                {
                    request.Headers.TryAddWithoutValidation("X-API-Key", creds.ApiKey.Trim());
                }

                if (string.IsNullOrWhiteSpace(creds.Username) &&
                    string.IsNullOrWhiteSpace(creds.ApiKey) &&
                    !string.IsNullOrWhiteSpace(creds.BearerToken))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", creds.BearerToken.Trim());
                }
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(creds.BearerToken))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", creds.BearerToken.Trim());
                }
                if (!string.IsNullOrWhiteSpace(creds.ApiKey))
                {
                    request.Headers.TryAddWithoutValidation("X-API-Key", creds.ApiKey.Trim());
                }
            }
        }

        if (creds?.CustomHeaders is { Count: > 0 })
        {
            foreach (var kv in creds.CustomHeaders)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                {
                    request.Headers.TryAddWithoutValidation(kv.Key.Trim(), kv.Value);
                }
            }
        }
    }

    protected async Task<(bool Succeeded, int StatusCode, string Body, HttpResponseHeaders? Headers, ConnectorSsrfException? SsrfError, string? ErrorMessage)> SendValidatedAsync(
        ConnectorConnectionContext ctx,
        HttpMethod method,
        string url,
        string? oauthToken,
        HttpContent? content,
        CancellationToken ct,
        string accept = "application/json",
        string? userAgent = null)
    {
        ValidatedUriResult validated;
        try
        {
            validated = await UrlValidator.ValidateAsync(url, ct);
        }
        catch (ConnectorSsrfException ex)
        {
            return (false, 0, string.Empty, null, ex, ScrubForContext(ex.Message, ctx.Credentials));
        }

        using var client = _httpClientFactory.CreateClient(validated, TimeSpan.FromSeconds(30));
        using var req = new HttpRequestMessage(method, validated.Uri);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        if (!string.IsNullOrWhiteSpace(userAgent))
        {
            req.Headers.TryAddWithoutValidation("User-Agent", userAgent);
        }
        if (content is not null)
        {
            req.Content = content;
        }

        ApplyAuthHeaders(req, ctx, oauthToken);

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(req, ct);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return (false, 0, string.Empty, null, null,
                $"The response from {validated.Uri.Host} was larger than {client.MaxResponseContentBufferSize / (1024 * 1024)} MB, so none of it was read.");
        }

        using var resp = response;
        var body = await resp.Content.ReadAsStringAsync(ct);
        var statusCode = (int)resp.StatusCode;

        if (!resp.IsSuccessStatusCode)
        {
            var err = $"HTTP {statusCode} from {validated.Uri.Host}: {ScrubForContext(Truncate(body, 400), ctx.Credentials)}";
            return (false, statusCode, body, resp.Headers, null, err);
        }

        return (true, statusCode, body, resp.Headers, null, null);
    }

    protected async Task<ConnectorTestResult> ExecuteTestGetAsync(
        ConnectorConnectionContext ctx,
        string testUrl,
        string defaultTokenPath,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            // Validate BaseUrl first before any token acquisition so SSRF on BaseUrl fails immediately.
            try
            {
                await UrlValidator.ValidateAsync(ctx.BaseUrl, ct);
            }
            catch (ConnectorSsrfException ex)
            {
                sw.Stop();
                return new ConnectorTestResult(false, null, (int)sw.ElapsedMilliseconds, ScrubForContext(ex.Message, ctx.Credentials), BlockedBySsrf: true);
            }

            var (token, tokenSsrf, tokenErr, tokenStatus) = await ResolveAuthAsync(ctx, defaultTokenPath, ct);
            if (tokenSsrf is not null)
            {
                sw.Stop();
                return new ConnectorTestResult(false, tokenStatus, (int)sw.ElapsedMilliseconds, ScrubForContext(tokenSsrf.Message, ctx.Credentials), BlockedBySsrf: true);
            }

            if (tokenErr is not null)
            {
                sw.Stop();
                return new ConnectorTestResult(false, tokenStatus, (int)sw.ElapsedMilliseconds, tokenErr);
            }

            var (ok, statusCode, _, _, ssrf, err) = await SendValidatedAsync(ctx, HttpMethod.Get, testUrl, token, null, ct);
            sw.Stop();

            if (ssrf is not null)
            {
                return new ConnectorTestResult(false, null, (int)sw.ElapsedMilliseconds, ScrubForContext(ssrf.Message, ctx.Credentials), BlockedBySsrf: true);
            }

            return ok
                ? new ConnectorTestResult(true, statusCode, (int)sw.ElapsedMilliseconds, $"Connected to {PlatformType} (HTTP {statusCode}).")
                : new ConnectorTestResult(false, statusCode == 0 ? null : statusCode, (int)sw.ElapsedMilliseconds, err ?? "Connection test failed.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ConnectorTestResult(false, null, (int)sw.ElapsedMilliseconds, ScrubForContext(ex.Message, ctx.Credentials));
        }
    }

    protected static string ScrubForContext(string? message, ConnectorCredentials? creds)
    {
        if (creds is null)
        {
            return SecretScrubber.Scrub(message);
        }

        var secrets = new List<string?>(4 + (creds.CustomHeaders?.Count ?? 0))
        {
            creds.ClientSecret,
            creds.ApiKey,
            creds.Password,
            creds.BearerToken,
            creds.RefreshToken
        };

        if (creds.CustomHeaders is { Count: > 0 })
        {
            foreach (var val in creds.CustomHeaders.Values)
            {
                secrets.Add(val);
            }
        }

        return SecretScrubber.Scrub(message, secrets.ToArray());
    }

    protected static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLen ? value : value[..maxLen] + "...";
    }

    protected static string? TryGetJsonPropertyString(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;

        foreach (var name in names)
        {
            foreach (var prop in obj.EnumerateObject())
            {
                if (!string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase)) continue;

                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    var s = prop.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) return s.Trim();
                }
                else if (prop.Value.ValueKind == JsonValueKind.Number)
                {
                    return prop.Value.GetRawText();
                }
                else if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    if (prop.Value.TryGetProperty("value", out var valProp) && valProp.ValueKind == JsonValueKind.String)
                    {
                        var v = valProp.GetString();
                        if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                    }
                    if (prop.Value.TryGetProperty("display_value", out var dispProp) && dispProp.ValueKind == JsonValueKind.String)
                    {
                        var d = dispProp.GetString();
                        if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
                    }
                }
            }
        }

        return null;
    }

    protected static DateTimeOffset? TryParseDateTimeOffset(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();

        if (DateTimeOffset.TryParseExact(
            trimmed,
            "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var snowDto))
        {
            return snowDto;
        }

        if (DateTimeOffset.TryParse(
            trimmed,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dto))
        {
            return dto;
        }

        return null;
    }

    protected static string ProjectJsonFields(JsonElement item, IReadOnlyList<string>? selectedFields)
    {
        if (item.ValueKind != JsonValueKind.Object || selectedFields is null || selectedFields.Count == 0)
        {
            return item.GetRawText();
        }

        var wanted = new HashSet<string>(selectedFields, StringComparer.OrdinalIgnoreCase);
        if (wanted.Contains("*"))
        {
            return item.GetRawText();
        }

        var obj = new JsonObject();
        foreach (var prop in item.EnumerateObject())
        {
            if (wanted.Contains(prop.Name))
            {
                obj[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
            }
        }

        return obj.Count > 0 ? obj.ToJsonString() : item.GetRawText();
    }

    protected static string? ExtractNextLinkFromJson(JsonElement root, string? customPropertyName = null)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;

        string[] candidates = string.IsNullOrWhiteSpace(customPropertyName)
            ? ["nextLink", "@odata.nextLink", "next", "next_page"]
            : [customPropertyName.Trim(), "nextLink", "@odata.nextLink", "next", "next_page"];

        foreach (var candidate in candidates)
        {
            var direct = TryGetJsonPropertyString(root, candidate);
            if (!string.IsNullOrWhiteSpace(direct)) return direct;

            if (candidate.Contains('.', StringComparison.Ordinal))
            {
                var nested = ResolveDotPathString(root, candidate);
                if (!string.IsNullOrWhiteSpace(nested)) return nested;
            }
        }

        if (root.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Object)
        {
            var next = TryGetJsonPropertyString(links, "next");
            if (!string.IsNullOrWhiteSpace(next)) return next;
        }

        return null;
    }

    protected static string? ResolveDotPathString(JsonElement root, string dotPath)
    {
        var current = root;
        foreach (var segment in dotPath.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (current.ValueKind != JsonValueKind.Object) return null;

            var found = false;
            foreach (var prop in current.EnumerateObject())
            {
                if (string.Equals(prop.Name, segment, StringComparison.OrdinalIgnoreCase))
                {
                    current = prop.Value;
                    found = true;
                    break;
                }
            }

            if (!found) return null;
        }

        return current.ValueKind == JsonValueKind.String ? current.GetString()?.Trim() : null;
    }

    protected static JsonElement? ResolveJsonArray(JsonElement root, params string[] candidateProperties)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var candidate in candidateProperties)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;

            if (candidate.Contains('.', StringComparison.Ordinal))
            {
                var current = root;
                var ok = true;
                foreach (var seg in candidate.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (current.ValueKind != JsonValueKind.Object) { ok = false; break; }
                    var matched = false;
                    foreach (var p in current.EnumerateObject())
                    {
                        if (string.Equals(p.Name, seg, StringComparison.OrdinalIgnoreCase))
                        {
                            current = p.Value;
                            matched = true;
                            break;
                        }
                    }
                    if (!matched) { ok = false; break; }
                }

                if (ok && current.ValueKind == JsonValueKind.Array)
                {
                    return current;
                }
            }
            else
            {
                foreach (var prop in root.EnumerateObject())
                {
                    if (string.Equals(prop.Name, candidate, StringComparison.OrdinalIgnoreCase) &&
                        prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        return prop.Value;
                    }
                }
            }
        }

        return null;
    }

    protected static JsonDocument? TryParseJsonConfig(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return null;
        try
        {
            return JsonDocument.Parse(rawJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? FirstNonBlank(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        return null;
    }
}
