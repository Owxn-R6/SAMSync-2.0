using System.Text.RegularExpressions;

namespace SamSyncOrbit.Connectors.Secrets;

public static partial class SecretScrubber
{
    private const string Redacted = "[REDACTED]";

    public static string Scrub(string? input, params string?[] knownSecrets)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var result = input;

        if (knownSecrets is { Length: > 0 })
        {
            foreach (var secret in knownSecrets)
            {
                if (!string.IsNullOrWhiteSpace(secret) && secret.Length >= 3)
                {
                    result = result.Replace(secret, Redacted, StringComparison.Ordinal);
                }
            }
        }

        result = UrlUserInfoRegex().Replace(result, $"$1{Redacted}:{Redacted}@");
        result = BearerTokenRegex().Replace(result, $"$1{Redacted}");
        result = BasicAuthRegex().Replace(result, $"$1{Redacted}");
        result = QuerySecretRegex().Replace(result, $"$1{Redacted}");
        result = KeyValueSecretRegex().Replace(result, $"$1$2{Redacted}");

        return result;
    }

    [GeneratedRegex(@"(https?://)([^:@/\s]+):([^@/\s]+)@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlUserInfoRegex();

    [GeneratedRegex(@"\b(Bearer\s+)[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\b(Basic\s+)[A-Za-z0-9+/=]{4,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BasicAuthRegex();

    [GeneratedRegex(@"([?&](?:api_key|apikey|key|token|access_token|refresh_token|client_secret|secret|password|passwd|pwd|sig|sas|code)=)([^&#\s]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuerySecretRegex();

    [GeneratedRegex(@"([""']?\b(?:x-api-key|x-internal-key|api[_-]?key|client[_-]?secret|password|access[_-]?token|refresh[_-]?token|bearer[_-]?token|authorization)\b[""']?)(\s*[:=]\s*)(?:""[^""]*""|'[^']*'|[^\s,&;}]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();
}
