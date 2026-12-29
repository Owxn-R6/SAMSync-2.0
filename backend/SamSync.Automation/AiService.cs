using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Azure.Core;
using Azure.Identity;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>The one connection to Azure OpenAI: where it is, the managed identity sign-in, retries and the strict reply format.</summary>
public sealed class AzureOpenAiClient(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IServiceScopeFactory? scopes = null,
    ILogger? logger = null)
{
    private const string ApiVersion = "2024-10-21";
    private static readonly TokenCredential Credential = new DefaultAzureCredential();
    private bool _warned;

    /// <summary>The Admin console connection; the AzureOpenAI__* settings only while none has been added there.</summary>
    public async Task<(string Endpoint, string Deployment)?> TargetAsync(CancellationToken ct = default)
    {
        if (scopes is not null)
        {
            using var scope = scopes.CreateScope();
            var admin = await AdminConnections.FindAsync(scope.ServiceProvider, AzureOpenAiConnectorAdapter.Platform, ct: ct);
            if (admin is not null)
            {
                var c = admin.Connection;
                // The managed identity's token is sent here, so only Azure's own hosts
                return c.IsEnabled && AzureOpenAiConnectorAdapter.IsAllowedEndpoint(c.BaseUrl) && !string.IsNullOrWhiteSpace(c.TenantOrSiteKey)
                    ? (c.BaseUrl!.Trim().TrimEnd('/'), c.TenantOrSiteKey.Trim())
                    : null;
            }
        }

        var endpoint = configuration["AzureOpenAI:Endpoint"]?.Trim().TrimEnd('/');
        var deployment = configuration["AzureOpenAI:Deployment"]?.Trim();
        if (string.IsNullOrEmpty(endpoint) || string.IsNullOrEmpty(deployment)) return null;
        if (!_warned)
        {
            _warned = true;
            logger?.LogWarning("The AzureOpenAI__* settings are deprecated: add Azure OpenAI in the Admin console (Connections).");
        }
        return (endpoint, deployment);
    }

    /// <summary>The response_format for Structured Outputs: the reply must match the schema.</summary>
    public static JsonObject StrictFormat(string name, JsonObject schema) => new()
    {
        ["type"] = "json_schema",
        ["json_schema"] = new JsonObject { ["name"] = name, ["strict"] = true, ["schema"] = schema },
    };

    /// <summary>Posts to a deployment, trying up to 3 times when the service is busy or failing. The caller checks the status.</summary>
    public async Task<HttpResponseMessage> PostAsync(string endpoint, string deployment, string operation, string body, CancellationToken ct)
    {
        var url = $"{endpoint}/openai/deployments/{Uri.EscapeDataString(deployment)}/{operation}?api-version={ApiVersion}";
        var client = httpClientFactory.CreateClient("azure-openai");
        for (var attempt = 1; ; attempt++)
        {
            var token = await Credential.GetTokenAsync(new TokenRequestContext(["https://cognitiveservices.azure.com/.default"]), ct);
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            var res = await client.SendAsync(req, ct);
            var status = (int)res.StatusCode;
            if ((status == 429 || status >= 500) && attempt < 3)
            {
                var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5 * attempt);
                res.Dispose();
                await Task.Delay(wait, ct);
                continue;
            }
            return res;
        }
    }
}

public sealed record EmbeddingResult(IReadOnlyList<float[]> Vectors, string Model, int Tokens);

/// <summary>The embedding call itself, so tests can stand in a made-up model. Only <see cref="AiService"/> uses it.</summary>
public interface IEmbeddingModel
{
    /// <summary>The deployment used, or null when Azure OpenAI isn't configured.</summary>
    Task<string?> DeploymentAsync(CancellationToken ct);
    Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct);
}

public sealed class AzureOpenAiEmbeddingModel(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IServiceScopeFactory scopes,
    ILogger<AzureOpenAiEmbeddingModel> logger) : IEmbeddingModel
{
    private readonly AzureOpenAiClient _client = new(httpClientFactory, configuration, scopes, logger);

    private string Deployment => configuration["AzureOpenAI:EmbeddingDeployment"]?.Trim() is { Length: > 0 } d ? d : "text-embedding-3-small";

    public async Task<string?> DeploymentAsync(CancellationToken ct) => await _client.TargetAsync(ct) is null ? null : Deployment;

    public async Task<EmbeddingResult> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var (endpoint, _) = await _client.TargetAsync(ct) ?? throw new InvalidOperationException("Azure OpenAI isn't configured.");
        var body = new JsonObject { ["input"] = new JsonArray(texts.Select(t => (JsonNode)t).ToArray()) }.ToJsonString();
        using var res = await _client.PostAsync(endpoint, Deployment, "embeddings", body, ct);
        // Never put the response body in the message: it may echo case text.
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"The AI service returned HTTP {(int)res.StatusCode}.");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var vectors = doc.RootElement.GetProperty("data").EnumerateArray()
            .OrderBy(d => d.GetProperty("index").GetInt32())
            .Select(d => d.GetProperty("embedding").EnumerateArray().Select(x => x.GetSingle()).ToArray())
            .ToList();
        return new EmbeddingResult(
            vectors,
            doc.RootElement.TryGetProperty("model", out var m) ? m.GetString() ?? Deployment : Deployment,
            doc.RootElement.GetProperty("usage").GetProperty("prompt_tokens").GetInt32());
    }
}

/// <summary>Takes names, email addresses and phone numbers out of text before it goes to a model.</summary>
public static partial class AiRedaction
{
    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+")]
    private static partial Regex Email();

    // Starts with +, ( or 0, so dates, versions and error codes are left alone
    [GeneratedRegex(@"(?<![\w.])(\+\d|\(\+?\d|0)[\d ().-]{7,}\d(?!\w)")]
    private static partial Regex Phone();

    [GeneratedRegex(@"\p{L}[\p{L}'’-]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\s+(ltd|limited|plc|llp|inc|group)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex CompanySuffix();

    /// <summary>
    /// People's names are replaced whole and word by word; customer names whole, with and without "Ltd" and the like.
    /// shortcut: only names the database knows are found; add name recognition if free text proves to carry others.
    /// </summary>
    public static Func<string, string> For(IEnumerable<string?> people, IEnumerable<string?> customers)
    {
        static string[] Clean(IEnumerable<string?> names) => names.Select(n => n?.Trim() ?? "").Where(n => n.Length >= 3).ToArray();
        var persons = Clean(people);
        var phrases = persons.Where(n => n.Contains(' ')).Select(n => (Name: n, With: "[name]"))
            .Concat(Clean(customers).SelectMany(n => new[] { n, CompanySuffix().Replace(n, "") }).Where(n => n.Length >= 3).Select(n => (Name: n, With: "[customer]")))
            .OrderByDescending(x => x.Name.Length)
            .Select(x => (Pattern: new Regex($@"(?<!\w){Regex.Escape(x.Name)}(?!\w)", RegexOptions.IgnoreCase), x.With))
            .ToList();
        var words = persons.SelectMany(n => n.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(w => w.Length >= 3)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return text =>
        {
            var s = Phone().Replace(Email().Replace(text, "[email]"), "[phone]");
            foreach (var (pattern, with) in phrases) s = pattern.Replace(s, with);
            return Word().Replace(s, m => words.Contains(m.Value) ? "[name]" : m.Value);
        };
    }
}

public sealed class AiRefusedException(string message) : Exception(message);

/// <summary>
/// Issue #682: the one gate every new AI feature calls a model through. It refuses demo data and switched-off features,
/// stops at the daily AI spend limit, takes names, email addresses and phone numbers out of the text, and writes one
/// audit row (with the cost) per call. Never logs or keeps the text. Today's case summaries keep their own path.
/// </summary>
public sealed class AiService(IEmbeddingModel model, IConfiguration? configuration = null, TimeProvider? timeProvider = null)
{
    public const int MaxTextChars = 6_000;
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public Task<string?> EmbeddingDeploymentAsync(CancellationToken ct) => model.DeploymentAsync(ct);

    /// <summary>The embeddings of the texts, cleaned first. Null when today's spend limit has been reached.</summary>
    public async Task<IReadOnlyList<float[]>?> EmbedAsync(SamSyncDbContext db, IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (db.Database.IsRelational() && db.Database.GetDbConnection().Database.Contains("demo", StringComparison.OrdinalIgnoreCase))
            throw new AiRefusedException("AI features never run on demo data.");
        if (!await AiMatching.IsOnAsync(db, ct)) throw new AiRefusedException("AI problem matching is switched off.");
        var now = _time.GetUtcNow();
        if (await AiSpend.IsPausedAsync(db, now, ct)) return null;

        var redact = AiRedaction.For(
            (await db.Contacts.AsNoTracking().Select(c => c.FullName).ToListAsync(ct))
                .Concat(await db.Users.AsNoTracking().Select(u => u.FullName).ToListAsync(ct)),
            await db.Accounts.AsNoTracking().Select(a => a.Name).ToListAsync(ct));
        var cleaned = texts.Select(redact).Select(t => t.Length > MaxTextChars ? t[..MaxTextChars] : t).ToList();

        object audit = new { outcome = "Failed", count = texts.Count, costGbp = 0m };
        try
        {
            var result = await model.EmbedAsync(cleaned, ct);
            audit = new
            {
                outcome = "Ready", count = texts.Count, model = result.Model, promptTokens = result.Tokens,
                costGbp = AiPricing.CostGbp(configuration, result.Model, result.Tokens, 0),
            };
            return result.Vectors.Count == texts.Count ? result.Vectors : throw new InvalidOperationException("The AI service returned too few results.");
        }
        finally
        {
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                SourceApp = "automation",
                Action = AiMatching.AuditAction,
                EntitySchema = "samsync",
                EntityTable = "case_vectors",
                DiffJson = JsonSerializer.Serialize(audit),
                OccurredAt = now,
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }
}
