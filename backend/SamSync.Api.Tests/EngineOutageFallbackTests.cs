using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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

    private sealed class DropsAfterFirstEvent : Stream
    {
        private bool _sent;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_sent) throw new HttpIOException(HttpRequestError.ResponseEnded);
            _sent = true;
            "data: 1\n\n"u8.CopyTo(buffer.Span);
            return ValueTask.FromResult(9);
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class RestartingEngine : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DropsAfterFirstEvent()) });
    }

    [Fact]
    public async Task An_engine_restart_ends_the_stream_without_an_error()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["NOTIFY_ENGINE_URL"] = "http://notify-engine.invalid" }).Build();
        var client = new NotifyEngineClient(new RestartingEngine(), config, NullLogger<NotifyEngineClient>.Instance);
        var context = new DefaultHttpContext();
        using var sent = new MemoryStream();
        context.Response.Body = sent;

        Assert.True(await client.TryProxySseAsync(Guid.NewGuid(), context.Response, CancellationToken.None));
        Assert.Equal("data: 1\n\n", System.Text.Encoding.UTF8.GetString(sent.ToArray()));
    }
}
