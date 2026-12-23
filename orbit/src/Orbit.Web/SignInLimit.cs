// How often one address may try a password. Stops a flood of sign-ins tying up the slow password check (SamSyncLogin.cs).
// In memory, on each copy of ORBIT. KEEP IN STEP with SamSyncOrbit.Auth/AuthRateLimits.cs (LoginPerMinute and CallerAddress)
using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;

public static class SignInLimit
{
    public const int PerMinute = 20;   // generous, because a whole office can share one address

    public static PartitionedRateLimiter<string> Make()
    {
        return PartitionedRateLimiter.Create<string, string>(address => RateLimitPartition.GetFixedWindowLimiter(address,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = PerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    }

    // Behind Azure every hop adds the address it saw to X-Forwarded-For, and the hops are on private addresses, so the caller
    // is the right-most public one: anything to its left came from the caller and could be made up
    public static string CallerAddress(HttpContext c)
    {
        string[] hops = c.Request.Headers["X-Forwarded-For"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = hops.Length - 1; i >= 0; i--)
        {
            IPAddress at; IPEndPoint with;
            if (!IPAddress.TryParse(hops[i], out at)) { if (!IPEndPoint.TryParse(hops[i], out with)) continue; at = with.Address; }
            if (IsPublic(at)) return at.ToString();
        }
        return c.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    static bool IsPublic(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a) || a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any)) return false;
        if (a.AddressFamily != AddressFamily.InterNetwork) return !(a.IsIPv6LinkLocal || a.IsIPv6SiteLocal || a.IsIPv6UniqueLocal);
        byte[] b = a.GetAddressBytes();
        return !(b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || (b[0] == 169 && b[1] == 254));
    }
}
