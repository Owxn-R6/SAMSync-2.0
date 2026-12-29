using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;

namespace SamSyncOrbit.Connectors.Security;

public sealed record ValidatedUriResult(
    Uri Uri,
    IReadOnlyList<IPAddress> ResolvedAddresses,
    IPAddress PrimaryAddress);

public sealed class ConnectorSsrfException : InvalidOperationException
{
    public ConnectorSsrfException(string message) : base(message) { }
    public ConnectorSsrfException(string message, Exception innerException) : base(message, innerException) { }
}

public sealed class OutboundUrlValidator(
    IDnsResolver dnsResolver,
    IConfiguration configuration)
{
    public async Task<ValidatedUriResult> ValidateAsync(string rawUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            throw new ConnectorSsrfException("Outbound URL must not be empty.");
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            throw new ConnectorSsrfException("Outbound URL is not a valid absolute URI.");
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ConnectorSsrfException($"Outbound URL scheme '{uri.Scheme}' is blocked; only HTTPS is permitted.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ConnectorSsrfException("Outbound URL must not contain embedded UserInfo credentials.");
        }

        var host = NormalizeHost(uri.IdnHost);
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ConnectorSsrfException("Outbound URL host is empty.");
        }

        if (IsAlwaysBlockedHostname(host))
        {
            throw new ConnectorSsrfException($"Outbound host '{host}' is unconditionally blocked.");
        }

        var allowlist = ParseAllowlist(configuration["CONNECTOR_ALLOWED_PRIVATE_HOSTS"]);
        var hostAllowlisted = IsHostAllowlisted(host, allowlist);

        if (IsPrivateSuffixHostname(host) && !hostAllowlisted)
        {
            throw new ConnectorSsrfException(
                $"Outbound host '{host}' matches a blocked internal/local hostname pattern and is not in CONNECTOR_ALLOWED_PRIVATE_HOSTS.");
        }

        IPAddress[] rawAddresses;
        if (IPAddress.TryParse(host, out var literalIp))
        {
            rawAddresses = [literalIp];
        }
        else
        {
            try
            {
                rawAddresses = await dnsResolver.ResolveAsync(host, ct);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                if (ex is OperationCanceledException) throw;
                throw new ConnectorSsrfException($"DNS resolution failed for outbound host '{host}': {ex.Message}", ex);
            }
        }

        if (rawAddresses is null || rawAddresses.Length == 0)
        {
            throw new ConnectorSsrfException($"DNS resolution returned no addresses for outbound host '{host}'.");
        }

        var normalizedAddresses = new List<IPAddress>(rawAddresses.Length);
        foreach (var rawIp in rawAddresses)
        {
            var ip = rawIp.IsIPv4MappedToIPv6 ? rawIp.MapToIPv4() : rawIp;

            if (IsAlwaysBlockedIp(ip))
            {
                throw new ConnectorSsrfException(
                    $"Outbound host '{host}' resolved to blocked non-routable/IMDS/loopback address '{ip}'.");
            }

            if (IsPrivateOrUlaIp(ip))
            {
                if (!hostAllowlisted && !IsIpAllowlisted(ip, allowlist))
                {
                    throw new ConnectorSsrfException(
                        $"Outbound host '{host}' resolved to private address '{ip}' which is not allowlisted via CONNECTOR_ALLOWED_PRIVATE_HOSTS.");
                }
            }

            normalizedAddresses.Add(ip);
        }

        return new ValidatedUriResult(uri, normalizedAddresses, normalizedAddresses[0]);
    }

    public static SocketsHttpHandler CreateValidatedHandler(ValidatedUriResult validated)
    {
        ArgumentNullException.ThrowIfNull(validated);

        var expectedHost = NormalizeHost(validated.Uri.IdnHost);
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectCallback = async (context, token) =>
            {
                var connectHost = NormalizeHost(context.DnsEndPoint.Host);
                if (!string.Equals(connectHost, expectedHost, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ConnectorSsrfException(
                        $"Connection host '{connectHost}' did not match validated host '{expectedHost}'.");
                }

                SocketException? lastError = null;
                foreach (var address in validated.ResolvedAddresses)
                {
                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                    {
                        NoDelay = true
                    };
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), token);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (SocketException ex)
                    {
                        socket.Dispose();
                        lastError = ex;
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                }

                throw (Exception?)lastError ?? new ConnectorSsrfException($"Failed to connect to validated host '{expectedHost}'.");
            }
        };
    }

    public const int MaxResponseBytes = 32 * 1024 * 1024;

    public HttpClient CreateValidatedHttpClient(ValidatedUriResult validated, TimeSpan? timeout = null)
    {
        var handler = CreateValidatedHandler(validated);
        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = MaxResponseBytes
        };
    }

    private static string NormalizeHost(string? host)
        => (host ?? string.Empty).Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();

    private static bool IsAlwaysBlockedHostname(string host)
        => host is "localhost" or "ip6-localhost" or "ip6-loopback" or "169.254.169.254" or "metadata.google.internal"
           || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

    private static bool IsPrivateSuffixHostname(string host)
        => host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
           || host.Contains(".internal.", StringComparison.OrdinalIgnoreCase)
           || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);

    public static bool IsAlwaysBlockedIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> b = stackalloc byte[4];
            if (!ip.TryWriteBytes(b, out _)) return true;

            // 0.0.0.0/8 (unspecified / "this" network)
            if (b[0] == 0) return true;

            // 127.0.0.0/8 (loopback)
            if (b[0] == 127) return true;

            // 169.254.0.0/16 (link-local & Azure/AWS IMDS 169.254.169.254)
            if (b[0] == 169 && b[1] == 254) return true;

            // 224.0.0.0/4 (multicast) & 240.0.0.0/4 (reserved/broadcast)
            if (b[0] >= 224) return true;

            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IPv6Any.Equals(ip) || IPAddress.IPv6Loopback.Equals(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast)
            {
                return true;
            }

            Span<byte> b = stackalloc byte[16];
            if (!ip.TryWriteBytes(b, out _)) return true;

            // fe80::/10 link-local
            if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80) return true;

            // ff00::/8 multicast
            if (b[0] == 0xFF) return true;

            // :: (all-zero)
            var allZero = true;
            foreach (var octet in b)
            {
                if (octet != 0)
                {
                    allZero = false;
                    break;
                }
            }
            if (allZero) return true;

            return false;
        }

        return true;
    }

    public static bool IsPrivateOrUlaIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> b = stackalloc byte[4];
            if (!ip.TryWriteBytes(b, out _)) return true;

            // 10.0.0.0/8
            if (b[0] == 10) return true;

            // 172.16.0.0/12
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;

            // 192.168.0.0/16
            if (b[0] == 192 && b[1] == 168) return true;

            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            Span<byte> b = stackalloc byte[16];
            if (!ip.TryWriteBytes(b, out _)) return true;

            // fc00::/7 (Unique Local Addresses)
            return (b[0] & 0xFE) == 0xFC;
        }

        return true;
    }

    private sealed record AllowlistEntry(string Raw, IPAddress? Address, int? PrefixLength);

    private static List<AllowlistEntry> ParseAllowlist(string? raw)
    {
        var entries = new List<AllowlistEntry>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return entries;
        }

        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = NormalizeHost(part);
            if (string.IsNullOrWhiteSpace(token)) continue;

            var slashIdx = token.IndexOf('/');
            if (slashIdx > 0 &&
                IPAddress.TryParse(token[..slashIdx], out var cidrIp) &&
                int.TryParse(token[(slashIdx + 1)..], out var prefix))
            {
                var normalizedCidr = cidrIp.IsIPv4MappedToIPv6 ? cidrIp.MapToIPv4() : cidrIp;
                var maxBits = normalizedCidr.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
                if (prefix >= 0 && prefix <= maxBits)
                {
                    entries.Add(new AllowlistEntry(token, normalizedCidr, prefix));
                    continue;
                }
            }

            if (IPAddress.TryParse(token, out var singleIp))
            {
                var normalizedSingle = singleIp.IsIPv4MappedToIPv6 ? singleIp.MapToIPv4() : singleIp;
                entries.Add(new AllowlistEntry(token, normalizedSingle, null));
                continue;
            }

            entries.Add(new AllowlistEntry(token, null, null));
        }

        return entries;
    }

    private static bool IsHostAllowlisted(string host, List<AllowlistEntry> allowlist)
    {
        foreach (var entry in allowlist)
        {
            if (entry.Address is not null) continue;

            if (entry.Raw.StartsWith("*.", StringComparison.Ordinal))
            {
                var suffix = entry.Raw[1..]; // ".domain"
                if (host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && host.Length > suffix.Length)
                {
                    return true;
                }
            }
            else if (string.Equals(host, entry.Raw, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsIpAllowlisted(IPAddress ip, List<AllowlistEntry> allowlist)
    {
        foreach (var entry in allowlist)
        {
            if (entry.Address is null) continue;

            if (entry.PrefixLength is null)
            {
                if (ip.Equals(entry.Address)) return true;
            }
            else if (MatchesCidr(ip, entry.Address, entry.PrefixLength.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesCidr(IPAddress ip, IPAddress network, int prefixLength)
    {
        if (ip.AddressFamily != network.AddressFamily)
        {
            return false;
        }

        var ipBytes = ip.GetAddressBytes();
        var netBytes = network.GetAddressBytes();
        var fullBytes = prefixLength / 8;
        var remainingBits = prefixLength % 8;

        for (var i = 0; i < fullBytes; i++)
        {
            if (ipBytes[i] != netBytes[i]) return false;
        }

        if (remainingBits > 0)
        {
            var mask = (byte)(0xFF << (8 - remainingBits));
            if ((ipBytes[fullBytes] & mask) != (netBytes[fullBytes] & mask)) return false;
        }

        return true;
    }
}
