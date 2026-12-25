using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>When the automation engine can't be reached, the page gets a fixed message; the reason stays in the log.</summary>
public sealed class EngineErrorMessageTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Internals = "Connection refused (ca-auto-engine-dev.internal:8080)";

    private sealed class Unreachable : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new HttpRequestException(Internals);
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    [Fact]
    public async Task An_unreachable_engine_answers_without_its_internals()
    {
        await using var app = factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["AUTO_ENGINE_URL"] = "https://auto-engine.test" }));
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<IHttpClientFactory>();
                s.AddSingleton<IHttpClientFactory>(new Factory(new Unreachable()));
            });
        });
        var client = app.CreateBrowserClient();

        foreach (var res in new[]
                 {
                     await client.GetAsync("/api/automation/overview"),
                     await client.PostAsync($"/api/automation/rules/{Guid.NewGuid()}/toggle", null),
                 })
        {
            Assert.Equal(HttpStatusCode.BadGateway, res.StatusCode);
            var body = await res.Content.ReadAsStringAsync();
            Assert.DoesNotContain("ca-auto-engine", body);
            Assert.Contains("couldn't be reached", body);
        }
    }
}
