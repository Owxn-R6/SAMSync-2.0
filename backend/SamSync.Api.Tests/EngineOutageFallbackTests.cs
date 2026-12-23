using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Services;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #29: when the notification engine is down, read endpoints fall back to what's stored instead of 502.</summary>
public sealed class EngineOutageFallbackTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class DownHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new HttpRequestException("Connection refused (ca-notify-engine)");
    }

    private HttpClient AdminClientWithEngineDown()
    {
        var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("NOTIFY_ENGINE_URL", "http://notify-engine.invalid");
            b.ConfigureTestServices(s =>
            {
                s.AddHttpClient(NotifyEngineClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new DownHandler());
                s.AddHttpClient(NotifyEngineClient.SseHttpClientName).ConfigurePrimaryHttpMessageHandler(() => new DownHandler());
            });
        });
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        return client;
    }

    [Fact]
    public async Task The_notification_stream_still_works_from_stored_data()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var client = AdminClientWithEngineDown();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/notifications/stream");
        using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(cts.Token));
        var first = await reader.ReadLineAsync(cts.Token);
        Assert.Equal("event: notification-sync", first);
    }
}
