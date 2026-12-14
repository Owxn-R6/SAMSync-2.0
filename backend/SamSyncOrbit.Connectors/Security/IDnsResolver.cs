using System.Net;

namespace SamSyncOrbit.Connectors.Security;

public interface IDnsResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default);
}

public sealed class SystemDnsResolver : IDnsResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
        => Dns.GetHostAddressesAsync(host, ct);
}
