using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SamSync.Api.Auth;

/// <summary>
/// Issue #14: limits how often one address can try to sign in, get an API token, ask for a password reset or ask
/// for access. Each limit is per caller address, in memory on each replica. API client credentials sent in headers
/// are also limited on every route, per address and per client id (SAMSync only: the Admin API has no API clients).
/// KEEP IN STEP with Admin.Api/Auth/AuthRateLimits.cs.
/// </summary>
public static class AuthRateLimits
{
    public const string Login = "auth-login";
    public const string Token = "auth-token";
    public const string Requests = "auth-requests";

    /// <summary>Sign-in tries per address per minute. Generous, because a whole office can share one address.</summary>
    public const int LoginPerMinute = 20;
    public const int TokenPerMinute = 30;
    /// <summary>Forgot-password and request-access, together, per address per 10 minutes.</summary>
    public const int RequestsPer10Minutes = 5;

    /// <summary>Slow secret checks per address, and per client id, per minute. A remembered correct secret isn't counted.</summary>
    public const int ClientCredentialsPerMinute = 30;

    public static IServiceCollection AddAuthRateLimits(this IServiceCollection services)
    {
        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                }

                await context.HttpContext.Response.WriteAsJsonAsync(new
                {
                    error = "Too many attempts from here. Wait a minute and try again.",
                    code = "rate_limited",
                }, ct);
            };

            // Runs before authentication (see Program.cs), so a refused request never reaches the slow hash check
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(http => ClientCredentials(http, byClient: false)),
                PartitionedRateLimiter.Create<HttpContext, string>(http => ClientCredentials(http, byClient: true)));

            options.AddPolicy(Login, http => Window(http, Login, LoginPerMinute, TimeSpan.FromMinutes(1)));
            options.AddPolicy(Token, http => Window(http, Token, TokenPerMinute, TimeSpan.FromMinutes(1)));
            options.AddPolicy(Requests, http => Window(http, Requests, RequestsPer10Minutes, TimeSpan.FromMinutes(10)));
        });
    }

    private static RateLimitPartition<string> ClientCredentials(HttpContext http, bool byClient)
    {
        var (id, secret) = ApiClientAuthService.ExtractClientPair(http.Request);
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret) ||
            http.RequestServices.GetRequiredService<ApiClientAuthService>().RecentlyVerified(id, secret))
        {
            return RateLimitPartition.GetNoLimiter("");
        }

        var key = byClient ? $"client-id|{id[..Math.Min(id.Length, 64)]}" : $"client-ip|{CallerAddress(http)}";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = ClientCredentialsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    }

    private static RateLimitPartition<string> Window(HttpContext http, string policy, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"{policy}|{CallerAddress(http)}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = window,
                QueueLimit = 0,
                AutoReplenishment = true,
            });

    /// <summary>
    /// The caller's address. Behind Azure Container Apps (and the site's nginx) every hop adds the address it saw to
    /// X-Forwarded-For, and the hops themselves are on private addresses. So the caller is the right-most public
    /// address in that list: anything to its left came from the caller and could be made up.
    /// Without a public one (local runs, tests) it is the connection's own address.
    /// </summary>
    public static string CallerAddress(HttpContext http)
    {
        var forwarded = http.Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            var hops = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = hops.Length - 1; i >= 0; i--)
            {
                if (TryParseHop(hops[i], out var address) && IsPublic(address))
                {
                    return address.ToString();
                }
            }
        }

        return http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    private static bool TryParseHop(string hop, out IPAddress address)
    {
        // "1.2.3.4", "1.2.3.4:5678" or "[2001:db8::1]:443"
        if (IPAddress.TryParse(hop, out address!))
        {
            return true;
        }

        if (IPEndPoint.TryParse(hop, out var endPoint))
        {
            address = endPoint.Address;
            return true;
        }

        address = IPAddress.None;
        return false;
    }

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 10 ||
                     (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                     (b[0] == 192 && b[1] == 168) ||
                     (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || // carrier-grade NAT, used inside Azure
                     (b[0] == 169 && b[1] == 254));
        }

        return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal);
    }
}
