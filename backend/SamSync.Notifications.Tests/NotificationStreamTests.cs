using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SamSync.Notifications.Tests;

/// <summary>The engine's notification stream is always one person's.</summary>
public sealed class NotificationStreamTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task A_stream_without_a_user_is_refused()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/notifications/stream", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
