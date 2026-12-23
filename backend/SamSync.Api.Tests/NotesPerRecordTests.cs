using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Controllers;
using SamSync.Api.Models;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #181: the app loads notes per record, several records in one request.</summary>
public sealed class NotesPerRecordTests
{
    private static HttpClient Client(WebApplicationFactory<Program> f)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Admin");
        return client;
    }

    [Fact]
    public async Task Returns_only_the_notes_of_the_records_asked_for()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var client = Client(factory);
        foreach (var id in new[] { "r-1", "r-2", "r-3" })
            (await client.PostAsJsonAsync("/api/notes", new { entityType = "Renewal", entityId = id, body = $"on {id}" })).EnsureSuccessStatusCode();

        var notes = await client.GetFromJsonAsync<List<TimelineNote>>("/api/notes?entityType=Renewal&entityId=r-1&entityId=r-3");
        Assert.Equal(["on r-1", "on r-3"], notes!.Select(n => n.Body).Order());
    }

    [Fact]
    public async Task Refuses_too_many_records_in_one_request()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var query = string.Concat(Enumerable.Range(0, NotesController.MaxRecordsPerRequest + 1).Select(i => $"&entityId=r-{i}"));
        var res = await Client(factory).GetAsync($"/api/notes?entityType=Renewal{query}");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
