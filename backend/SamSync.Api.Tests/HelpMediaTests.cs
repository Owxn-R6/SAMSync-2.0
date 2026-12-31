using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Controllers;
using SamSyncOrbit.Documents;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class HelpMediaTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class Store : IHelpMediaStore
    {
        public List<string> Asked { get; } = [];
        public Task<Stream?> OpenAsync(string name, CancellationToken ct = default)
        {
            Asked.Add(name);
            return Task.FromResult<Stream?>(new MemoryStream([1, 2, 3, 4]));
        }
    }

    [Fact]
    public async Task Only_the_listed_files_are_served_and_a_browser_can_ask_for_part_of_one()
    {
        var store = new Store();
        var controller = new HelpMediaController(store) { ControllerContext = new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() } };
        Assert.IsType<NotFoundResult>(await controller.Get("../generated-files/secret.pdf", default));
        Assert.Empty(store.Asked);
        var file = Assert.IsType<FileStreamResult>(await controller.Get("sync-quick-start.mp4", default));
        Assert.Equal(("video/mp4", true), (file.ContentType, file.EnableRangeProcessing));
        Assert.IsType<NoContentResult>(await new HelpMediaController(new NoHelpMediaStore()).Get("sync-quick-start.mp4", default));
    }

    [Fact]
    public async Task A_signed_out_caller_gets_nothing()
    {
        var client = factory.CreateClient(); // development signs in anyone without a token, so send a bad one
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/help/media/sync-quick-start.mp4")).StatusCode);
    }
}
