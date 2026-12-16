#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using SamSyncOrbit.Connectors.Security;

namespace SamSyncOrbit.SnowAtlasHealth;

/// <summary>
/// Sends each request only to a host that OutboundUrlValidator has already checked, connecting to the addresses it resolved
/// (so DNS can't be swapped afterwards). Any other host is refused. Redirects are not followed and revoked certificates are refused,
/// the same as ORBIT's own client in SnowAtlas.cs.
/// </summary>
public sealed class PinnedHostsHandler : HttpMessageHandler
{
    private readonly Dictionary<string, HttpMessageInvoker> _byHost = new(StringComparer.OrdinalIgnoreCase);

    public PinnedHostsHandler(params ValidatedUriResult[] hosts)
    {
        foreach (var host in hosts)
        {
            var key = host.Uri.IdnHost;
            if (_byHost.ContainsKey(key)) continue;
            var handler = OutboundUrlValidator.CreateValidatedHandler(host);
            handler.SslOptions = new SslClientAuthenticationOptions { CertificateRevocationCheckMode = X509RevocationMode.Online };
            _byHost[key] = new HttpMessageInvoker(handler, disposeHandler: true);
        }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new HttpRequestException("No address.");
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) || !_byHost.TryGetValue(uri.IdnHost, out var invoker))
        {
            // SnowAtlas.cs turns this into "Couldn't reach Snow Atlas", without the address
            throw new HttpRequestException("Refused: not a validated host.");
        }

        return invoker.SendAsync(request, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var invoker in _byHost.Values.Distinct()) invoker.Dispose();
            _byHost.Clear();
        }

        base.Dispose(disposing);
    }
}
