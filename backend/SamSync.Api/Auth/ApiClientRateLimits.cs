using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SamSync.Api.Auth;

/// <summary>
/// Issue #14: API client credentials sent in headers are limited on every route, per address and per client id.
/// SAMSync only: the Admin API has no API clients. Added to the shared <see cref="AuthRateLimits"/>.
/// </summary>
public static class ApiClientRateLimits
{
    /// <summary>Slow secret checks per address, and per client id, per minute. A remembered correct secret isn't counted.</summary>
    public const int ClientCredentialsPerMinute = 30;

    public static void Add(RateLimiterOptions options)
    {
        // Runs before authentication (see Program.cs), so a refused request never reaches the slow hash check
        options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<HttpContext, string>(http => ClientCredentials(http, byClient: false)),
            PartitionedRateLimiter.Create<HttpContext, string>(http => ClientCredentials(http, byClient: true)));
    }

    private static RateLimitPartition<string> ClientCredentials(HttpContext http, bool byClient)
    {
        var (id, secret) = ApiClientAuthService.ExtractClientPair(http.Request);
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret) ||
            http.RequestServices.GetRequiredService<ApiClientAuthService>().RecentlyVerified(id, secret))
        {
            return RateLimitPartition.GetNoLimiter("");
        }

        var key = byClient ? $"client-id|{id[..Math.Min(id.Length, 64)]}" : $"client-ip|{AuthRateLimits.CallerAddress(http)}";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = ClientCredentialsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    }
}
