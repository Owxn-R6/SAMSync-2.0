using System.Net;
using System.Text;
using Xunit;

namespace SamSync.FlexeraCases.Tests;

public sealed class EngineSignInTests
{
    private sealed class Engine(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Seen;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen = $"{request.RequestUri!.PathAndQuery} {request.Headers.GetValues("X-Job-Key").Single()} {request.Headers.Contains("X-Internal-Key")}";
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"connectionId":"11111111-1111-1111-1111-111111111111","username":"u@example.com","password":"p"}""", "u@example.com", null)]
    [InlineData(HttpStatusCode.NoContent, "", null, null)]
    [InlineData(HttpStatusCode.Conflict, """{"error":"Switched off."}""", null, "Switched off.")]
    [InlineData(HttpStatusCode.Unauthorized, "secret-looking body", null, "The automation engine wouldn't give the Flexera sign-in: HTTP 401.")]
    public async Task ReadsTheEnginesAnswer(HttpStatusCode status, string body, string? username, string? error)
    {
        var engine = new Engine(status, body);
        using var http = new HttpClient(engine);

        var result = await EngineClient.GetSignInAsync(http, new Uri("https://engine.example"), "k", null, default);

        Assert.Equal((username, error), (result.SignIn?.Username, result.Error));
        Assert.Equal("/api/flexera-job/sign-in k False", engine.Seen);
    }
}
