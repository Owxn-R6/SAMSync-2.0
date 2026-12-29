using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSync.Api.Models;
using SamSyncOrbit.Auth;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #664: bulk actions on tasks. The single edit's permission and rules, all or nothing.</summary>
public sealed class TaskBulkTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> app, string role)
    {
        var c = app.CreateClient();
        c.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        c.DefaultRequestHeaders.Add("X-Dev-Role", role);
        return c;
    }

    [Fact]
    public async Task Task_writers_change_many_tasks_and_one_bad_value_saves_nothing()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var cjt = Client(app, Roles.Cjt);
        Task<List<ConsultancyTask>?> Tasks() => cjt.GetFromJsonAsync<List<ConsultancyTask>>("/api/tasks");
        Assert.Equal(HttpStatusCode.Created, (await cjt.PostAsJsonAsync("/api/tasks", new ConsultancyTask { TaskName = "Second" })).StatusCode);
        var before = (await Tasks())!.Take(2).ToList();
        var ids = before.Select(t => t.Id).ToArray();
        Assert.Equal(2, ids.Length);

        foreach (var role in new[] { Roles.Support, Roles.ReadOnly })
            Assert.Equal(HttpStatusCode.Forbidden, (await Client(app, role).PostAsJsonAsync("/api/tasks/bulk", new { ids, status = "Completed" })).StatusCode);

        foreach (var bad in new object[]
        {
            new { ids, status = "Nonsense" },
            new { ids, bookedDate = "1999-01-01" },
            new { ids, assignedUserId = "no-such-user" },
            new { ids = ids.Append("no-such-task"), status = "Completed" },
            new { ids },
            new { ids = Array.Empty<string>(), status = "Completed" },
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await cjt.PostAsJsonAsync("/api/tasks/bulk", bad)).StatusCode);
        Assert.Equal(before.Select(t => (t.Status, t.BookedDate)), (await Tasks())!.Where(t => ids.Contains(t.Id)).Select(t => (t.Status, t.BookedDate)));

        var res = await cjt.PostAsJsonAsync("/api/tasks/bulk", new { ids, status = "Completed", bookedDate = "2027-03-04" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(2, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength());
        Assert.All((await Tasks())!.Where(t => ids.Contains(t.Id)), t => Assert.Equal(("Completed", "2027-03-04"), (t.Status, t.BookedDate)));
    }
}
