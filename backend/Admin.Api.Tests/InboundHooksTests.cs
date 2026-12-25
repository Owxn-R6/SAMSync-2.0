using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Admin.Api.Controllers;
using Admin.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #292: the public endpoint of an "API call" rule.</summary>
public sealed class InboundHooksTests
{
    [Fact]
    public async Task Calls_are_checked_passed_on_and_audited_without_the_payload()
    {
        var forwarded = 0;
        var dbName = $"hooks-{Guid.NewGuid():N}";
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("AUTO_ENGINE_URL", "http://engine.test");
            b.ConfigureServices(s =>
            {
                s.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
                s.AddHttpClient(AdminAutoEngineClient.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => new Engine(() => forwarded++));
            });
        });
        var client = factory.CreateClient();
        var url = $"/hooks/automation/{Guid.NewGuid()}";

        async Task<HttpStatusCode> Post(string body, string type = "application/json", string? secret = "s3cret-value")
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, type) };
            if (secret is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            return (await client.SendAsync(req)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, await Post("{}", "text/plain"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Post("{}", secret: null));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await Post(new string('x', InboundPayload.MaxBytes + 1)));
        Assert.Equal(0, forwarded);
        Assert.Equal(HttpStatusCode.Accepted, await Post("""{"card":"4111"}"""));
        Assert.Equal(1, forwarded);

        using (var scope = factory.Services.CreateScope())
        {
            var audit = await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().AuditLogs.ToListAsync();
            // Three rejected calls from one address for one rule in a minute: one audit row, the rest only logged
            Assert.Single(audit, a => a.Action == "AutomationInboundRejected");
            Assert.Single(audit, a => a.Action == "AutomationInboundAccepted");
            Assert.DoesNotContain(audit, a => a.DiffJson.Contains("4111") || a.DiffJson.Contains("s3cret-value"));
        }

        for (var i = 4; i < InboundCallerLimiter.PerMinute; i++) await Post("{}");
        Assert.Equal(HttpStatusCode.TooManyRequests, await Post("{}"));
    }

    [Fact]
    public void Rejected_calls_are_audited_once_a_minute_per_rule_and_address()
    {
        var limiter = new InboundCallerLimiter();
        var rule = Guid.NewGuid();
        var t = DateTimeOffset.UtcNow;

        Assert.True(limiter.ShouldAuditRejection(rule, "203.0.113.1", t));
        Assert.False(limiter.ShouldAuditRejection(rule, "203.0.113.1", t.AddSeconds(59)));
        Assert.True(limiter.ShouldAuditRejection(rule, "203.0.113.2", t.AddSeconds(59)));
        Assert.True(limiter.ShouldAuditRejection(Guid.NewGuid(), "203.0.113.1", t.AddSeconds(59)));
        Assert.True(limiter.ShouldAuditRejection(rule, "203.0.113.1", t.AddSeconds(60)));
        Assert.False(limiter.ShouldAuditRejection(rule, "203.0.113.1", t.AddSeconds(61)));
    }

    [Fact]
    public void The_rejection_memory_stays_bounded()
    {
        var limiter = new InboundCallerLimiter();
        var rule = Guid.NewGuid();
        var t = DateTimeOffset.UtcNow;

        for (var i = 0; i < InboundCallerLimiter.MaxRejectionKeys * 2; i++)
            Assert.True(limiter.ShouldAuditRejection(rule, $"10.0.{i / 256}.{i % 256}", t));

        // Still works after the memory was reset
        Assert.True(limiter.ShouldAuditRejection(rule, "203.0.113.9", t));
        Assert.False(limiter.ShouldAuditRejection(rule, "203.0.113.9", t.AddSeconds(1)));
    }

    private sealed class Engine(Action called) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            called();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("{}") });
        }
    }
}
