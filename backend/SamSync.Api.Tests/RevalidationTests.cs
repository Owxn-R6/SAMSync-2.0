using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #181: the lists the app reloads answer 304 when nothing changed.</summary>
public sealed class RevalidationTests
{
    private static async Task<HttpResponseMessage> Get(HttpClient client, string url, string? tag, string role = "Admin")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Dev-Role", role);
        if (tag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", tag);
        return await client.SendAsync(request);
    }

    [Theory]
    [InlineData("accounts")]
    [InlineData("renewals")]
    [InlineData("contacts")]
    [InlineData("account-products")]
    [InlineData("consultancy")]
    [InlineData("tasks")]
    [InlineData("documents")]
    [InlineData("cases?closedSinceDays=90")]
    [InlineData("mappings")]
    [InlineData("users")]
    [InlineData("notes?entityType=Renewal")]
    public async Task Unchanged_list_is_not_sent_again(string list)
    {
        await using var factory = new WebApplicationFactory<Program>();
        var client = factory.CreateClient();

        var first = await Get(client, $"/api/{list}", null);
        var tag = first.Headers.ETag!.ToString();
        Assert.True(first.Headers.CacheControl!.NoStore);

        var again = await Get(client, $"/api/{list}", tag);
        Assert.Equal(HttpStatusCode.NotModified, again.StatusCode);
        Assert.Empty(await again.Content.ReadAsByteArrayAsync());

        var stale = await Get(client, $"/api/{list}", "W/\"old\"");
        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await stale.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_change_gives_a_new_tag_and_a_refused_caller_gets_no_304()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var tag = (await Get(client, "/api/tasks", null)).Headers.ETag!.ToString();

        var post = new HttpRequestMessage(HttpMethod.Post, "/api/tasks") { Content = JsonContent.Create(new { title = "New task" }) };
        post.Headers.Add("X-Dev-Role", "Admin");
        Assert.True((await client.SendAsync(post)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get(client, "/api/tasks", tag)).StatusCode);

        // A caller who fails sign-in is refused even with a tag that matches
        var mappings = (await Get(client, "/api/mappings", null)).Headers.ETag!.ToString();
        client.DefaultRequestHeaders.Add("X-Client-Id", "nobody");
        client.DefaultRequestHeaders.Add("X-Client-Secret", "wrong");
        var refused = await Get(client, "/api/mappings", mappings);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Null(refused.Headers.ETag);
    }
}
