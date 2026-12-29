using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>Helpers shared by the controllers under api/connections. Each one carries its own route and AdminOnly policy.</summary>
public abstract class ConnectionsControllerBase : ControllerBase
{
    protected static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected static readonly string[] ValidPlatformTypes =
        ["SnowAtlas", "SnowSLM", "Aternity", "ServiceNow", "MicrosoftGraph", "FlexeraOne", "CustomRest", "FlexeraDocs", "FlexeraCommunity", "FlexeraCCO", "Xensam", "Smtp", "NotificationWebhook", "AzureOpenAI", "OutgoingWebhook"];

    protected static readonly string[] ValidAuthModes =
        ["OAuthClientCredentials", "OAuthAuthorizationCode", "BasicApiKey", "BearerToken", "ManagedIdentity", "OBO", "None"];

    public sealed record SaveCredentialsPayload(
        string? ClientId = null,
        string? ClientSecret = null,
        string? ApiKey = null,
        string? Username = null,
        string? Password = null,
        string? BearerToken = null,
        string? TokenUrl = null,
        string? Scope = null,
        Dictionary<string, string>? CustomHeaders = null);

    protected Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    protected string CurrentActor()
        => User.FindFirstValue(ClaimTypes.Email)
           ?? User.FindFirstValue(ClaimTypes.Name)
           ?? "admin";

    protected IActionResult AutoEngineUnavailable()
        => StatusCode(StatusCodes.Status503ServiceUnavailable, new
        {
            error = "AUTO_ENGINE_URL is not configured. Live connector testing, polling, and outbound processing require SamSync.Automation."
        });

    protected async Task<IActionResult> ProxyToAutoEngineAsync(Func<Task<string?>> call, string?[] knownSecrets)
    {
        try
        {
            var json = await call();
            return Content(string.IsNullOrWhiteSpace(json) ? "{}" : json, "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            var scrubbed = SecretScrubber.Scrub(ex.ResponseBody, knownSecrets);
            return StatusCode(ex.StatusCode, TryParseErrorBody(scrubbed));
        }
        catch (Exception ex)
        {
            var scrubbed = SecretScrubber.Scrub(ex.Message, knownSecrets);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = scrubbed });
        }
    }

    // smtp is for email connections only, and email connections only take smtp (TryValidateOutboundService)
    protected static bool IsAllowedScheme(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == "smtp";

    // Email, webhook and Azure OpenAI: what each needs, and nothing secret or risky in the plain address
    protected static bool TryValidateOutboundService(
        string platformType, string baseUrl, string? tenant, SaveCredentialsPayload? credentials, out string? error)
    {
        var smtp = Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var address) && address.Scheme == "smtp";
        error = platformType switch
        {
            SmtpConnectorAdapter.Platform when !smtp => "The address must look like smtp://smtp.example.com:587.",
            not SmtpConnectorAdapter.Platform when smtp => "Base URL must be a valid HTTP or HTTPS URL.",
            SmtpConnectorAdapter.Platform when !System.Net.Mail.MailAddress.TryCreate(tenant?.Trim(), out _)
                => "Fill in the address emails are sent from.",
            NotificationWebhookConnectorAdapter.Platform or OutgoingWebhookConnectorAdapter.Platform
                when ServiceNowHosts.IsServiceNow(baseUrl) || ServiceNowHosts.IsServiceNow(credentials?.ApiKey)
                => "Sync never sends to ServiceNow, so a webhook can't point at a ServiceNow address.",
            // The full webhook address is a secret: only its host may be kept (and shown) as the connection's address
            NotificationWebhookConnectorAdapter.Platform or OutgoingWebhookConnectorAdapter.Platform
                when Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var u) && u.PathAndQuery != "/"
                => "Put the webhook address in its own secret box, not in the address.",
            NotificationWebhookConnectorAdapter.Platform or OutgoingWebhookConnectorAdapter.Platform when !string.IsNullOrWhiteSpace(credentials?.ApiKey)
                && !(Uri.TryCreate(credentials.ApiKey.Trim(), UriKind.Absolute, out var hook) && hook.Scheme == Uri.UriSchemeHttps)
                => "The webhook address must be an https URL.",
            AzureOpenAiConnectorAdapter.Platform when !AzureOpenAiConnectorAdapter.IsAllowedEndpoint(baseUrl)
                => "The address must be an Azure OpenAI endpoint (https://<name>.openai.azure.com).",
            AzureOpenAiConnectorAdapter.Platform when string.IsNullOrWhiteSpace(tenant)
                => "Fill in the deployment name.",
            _ => null,
        };
        return error is null;
    }

    /// <summary>
    /// A Snow Atlas connection names a region (never a free-typed address) and a tenant ID, the same rules ORBIT uses,
    /// so a customer's key can only be sent to Snow Atlas itself. See SnowAtlasRegions.
    /// </summary>
    protected static bool TryValidateSnowAtlas(string platformType, string? baseUrl, string? tenant, out string? error)
    {
        error = null;
        if (!string.Equals(platformType, "SnowAtlas", StringComparison.Ordinal)) return true;
        if (!SnowAtlasRegions.IsAllowedBaseUrl(baseUrl))
        {
            error = "Snow Atlas connections must use a Snow Atlas region address (https://<region>.snowsoftware.io for " +
                    string.Join(", ", SnowAtlasRegions.Regions) + ", or the made-up Snow Atlas).";
            return false;
        }

        if (!SnowAtlasRegions.IsValidTenantId(tenant?.Trim()))
        {
            error = "Fill in the Snow Atlas tenant ID: 2 to 100 letters, digits, dots, dashes or underscores.";
            return false;
        }

        return true;
    }

    protected static string? NormalizeAuthMode(string? raw)
    {
        var trimmed = raw?.Trim();
        if (string.Equals(trimmed, "Basic", StringComparison.OrdinalIgnoreCase))
        {
            return "BasicApiKey";
        }
        return trimmed;
    }

    protected static bool TryNormalizeJsonObject(string? raw, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = "{}";
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw.Trim());
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                normalized = "{}";
                return false;
            }
            normalized = raw.Trim();
            return true;
        }
        catch
        {
            normalized = "{}";
            return false;
        }
    }

    protected static bool TryBuildCredentials(SaveCredentialsPayload? payload, out ConnectorCredentials? credentials)
    {
        credentials = null;
        if (payload is null) return false;

        var clientId = NullIfBlank(payload.ClientId);
        var clientSecret = NullIfBlank(payload.ClientSecret);
        var apiKey = NullIfBlank(payload.ApiKey);
        var username = NullIfBlank(payload.Username);
        var password = NullIfBlank(payload.Password);
        var bearerToken = NullIfBlank(payload.BearerToken);
        var tokenUrl = NullIfBlank(payload.TokenUrl);
        var scope = NullIfBlank(payload.Scope);
        Dictionary<string, string>? customHeaders = null;

        if (payload.CustomHeaders is { Count: > 0 })
        {
            customHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in payload.CustomHeaders)
            {
                if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
                {
                    customHeaders[k.Trim()] = v.Trim();
                }
            }
            if (customHeaders.Count == 0) customHeaders = null;
        }

        if (clientId is null && clientSecret is null && apiKey is null &&
            username is null && password is null && bearerToken is null &&
            tokenUrl is null && scope is null && customHeaders is null)
        {
            return false;
        }

        credentials = new ConnectorCredentials(
            ClientId: clientId,
            ClientSecret: clientSecret,
            ApiKey: apiKey,
            Username: username,
            Password: password,
            BearerToken: bearerToken,
            TokenUrl: tokenUrl,
            Scope: scope,
            CustomHeaders: customHeaders);
        return true;
    }

    protected static string?[] CollectSecrets(ConnectorCredentials? creds)
    {
        if (creds is null) return [];
        var list = new List<string?> { creds.ClientSecret, creds.ApiKey, creds.Password, creds.BearerToken };
        if (creds.CustomHeaders is not null)
        {
            list.AddRange(creds.CustomHeaders.Values);
        }
        return [.. list];
    }

    protected static object TryParseErrorBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return new { error = "Automation engine request failed." };
        try { return JsonSerializer.Deserialize<JsonElement>(body, JsonOptions); }
        catch { return new { error = body }; }
    }

    protected static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    protected static object ToDto(SharedPlatformConnection c, string? accountName)
        => new
        {
            id = c.Id,
            accountId = c.AccountId,
            accountName,
            platformType = c.PlatformType,
            displayName = c.ConnectionName,
            baseUrl = c.BaseUrl ?? string.Empty,
            tenantOrSiteKey = c.TenantOrSiteKey ?? string.Empty,
            authMode = string.Equals(c.AuthMode, "Basic", StringComparison.OrdinalIgnoreCase) ? "BasicApiKey" : c.AuthMode,
            keyVaultSecretRef = c.KeyVaultSecretRef ?? string.Empty,
            isSpeShared = c.IsSpeShared,
            isEnabled = c.IsEnabled,
            rateLimitRpm = c.RateLimitRpm,
            consecutiveFailures = c.ConsecutiveFailures,
            circuitState = c.CircuitState,
            circuitOpenedAt = c.CircuitOpenedAt?.ToString("O"),
            lastError = c.LastError,
            hasCredentials = c.HasCredentials,
            clientIdDisplay = c.ClientIdDisplay,
            secretHint = c.SecretHint,
            metadataJson = c.MetadataJson,
            lastTestedAt = c.LastTestedAt?.ToString("O"),
            lastTestStatus = c.LastTestStatus,
            createdAt = c.CreatedAt.ToString("O"),
            updatedAt = c.UpdatedAt.ToString("O"),
        };
}
