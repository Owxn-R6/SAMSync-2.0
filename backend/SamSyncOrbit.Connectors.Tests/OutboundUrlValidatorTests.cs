using System.Net;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Connectors.Security;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class OutboundUrlValidatorTests
{
    private static OutboundUrlValidator CreateValidator(
        Dictionary<string, IPAddress[]> dnsMap,
        string? allowedPrivateHosts = null)
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CONNECTOR_ALLOWED_PRIVATE_HOSTS"] = allowedPrivateHosts
            })
            .Build();
        return new OutboundUrlValidator(new StubDnsResolver(dnsMap), cfg);
    }

    [Theory]
    [InlineData("http://api.example.com/v1")]
    [InlineData("ftp://api.example.com/v1")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://user:pass@api.example.com/v1")]
    [InlineData("https://localhost/api")]
    [InlineData("https://sub.localhost/api")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://metadata.google.internal/computeMetadata/v1")]
    [InlineData("https://snow.internal/api")]
    [InlineData("https://snow.internal.corp/api")]
    [InlineData("https://snow.local/api")]
    [InlineData("https://[::ffff:127.0.0.1]/api")]
    [InlineData("https://[::ffff:169.254.169.254]/latest/meta-data")]
    [InlineData("https://[::1]/api")]
    [InlineData("https://[fe80::1]/api")]
    [InlineData("https://0.0.0.0/api")]
    public async Task ValidateAsync_BlocksUnsafeUrlsAndLiterals(string url)
    {
        var validator = CreateValidator(new()
        {
            ["api.example.com"] = [IPAddress.Parse("93.184.216.34")],
            ["snow.internal"] = [IPAddress.Parse("10.0.0.5")],
            ["snow.internal.corp"] = [IPAddress.Parse("10.0.0.6")],
            ["snow.local"] = [IPAddress.Parse("192.168.1.5")]
        });

        await Assert.ThrowsAsync<ConnectorSsrfException>(() => validator.ValidateAsync(url));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.10.20.30")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("169.254.10.20")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("fe80::1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    public async Task ValidateAsync_NeverAllowsLoopbackLinkLocalOrImdsEvenWhenAllowlisted(string resolvedIp)
    {
        var validator = CreateValidator(
            new()
            {
                ["evil.example.com"] = [IPAddress.Parse(resolvedIp)],
                ["localhost"] = [IPAddress.Parse("127.0.0.1")]
            },
            allowedPrivateHosts: $"evil.example.com,localhost,{resolvedIp},169.254.0.0/16,127.0.0.0/8,fe80::/10");

        await Assert.ThrowsAsync<ConnectorSsrfException>(() => validator.ValidateAsync("https://evil.example.com/api"));
        await Assert.ThrowsAsync<ConnectorSsrfException>(() => validator.ValidateAsync("https://localhost/api"));
        await Assert.ThrowsAsync<ConnectorSsrfException>(() => validator.ValidateAsync("https://169.254.169.254/metadata/instance"));
    }

    [Theory]
    [InlineData("10.0.1.5")]
    [InlineData("172.16.0.10")]
    [InlineData("192.168.10.20")]
    [InlineData("::ffff:10.0.1.5")]
    [InlineData("fd00::1")]
    public async Task ValidateAsync_BlocksRfc1918AndUlaByDefault(string privateIp)
    {
        var validator = CreateValidator(new()
        {
            ["private.corp.example"] = [IPAddress.Parse(privateIp)]
        });

        await Assert.ThrowsAsync<ConnectorSsrfException>(() => validator.ValidateAsync("https://private.corp.example/api"));
    }

    [Fact]
    public async Task ValidateAsync_AllowsRfc1918AndInternalHostWhenAllowlisted()
    {
        var validator = CreateValidator(
            new()
            {
                ["slm.internal.corp"] = [IPAddress.Parse("10.20.30.40")],
                ["atlas.onprem.example"] = [IPAddress.Parse("192.168.50.10")]
            },
            allowedPrivateHosts: "slm.internal.corp,192.168.50.0/24");

        var res1 = await validator.ValidateAsync("https://slm.internal.corp/api/customers");
        Assert.Equal(IPAddress.Parse("10.20.30.40"), res1.PrimaryAddress);

        var res2 = await validator.ValidateAsync("https://atlas.onprem.example/api/v1/tenants");
        Assert.Equal(IPAddress.Parse("192.168.50.10"), res2.PrimaryAddress);
    }

    [Fact]
    public async Task ValidateAsync_AllowsPublicHttpsAndDisablesAutoRedirect()
    {
        var validator = CreateValidator(new()
        {
            ["demo.service-now.com"] = [IPAddress.Parse("198.51.100.42")]
        });

        var result = await validator.ValidateAsync("https://demo.service-now.com/api/now/table/sys_user");
        Assert.Equal(IPAddress.Parse("198.51.100.42"), result.PrimaryAddress);

        using var handler = OutboundUrlValidator.CreateValidatedHandler(result);
        Assert.False(handler.AllowAutoRedirect);
        Assert.NotNull(handler.ConnectCallback);
    }

    private sealed class StubDnsResolver(Dictionary<string, IPAddress[]> map) : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(map.TryGetValue(host, out var ips) ? ips : []);
    }
}
