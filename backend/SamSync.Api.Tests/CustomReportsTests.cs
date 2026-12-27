using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class CustomReportsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private HttpClient Client(string role, string email)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        client.DefaultRequestHeaders.Add("X-Dev-User", email);
        return client;
    }

    [Fact]
    public async Task Custom_reports_enforce_visibility_ownership_and_validation()
    {
        var alice = Client("Support", "alice.reports@softcat.com");
        var bob = Client("Support", "bob.reports@softcat.com");
        var admin = Client("Admin", "admin.reports@softcat.com");
        var reader = Client("ReadOnly", "reader.reports@softcat.com");

        // Validation: blank name and bad pagesJson rejected
        var blankName = await alice.PostAsJsonAsync("/api/custom-reports", new
        {
            name = "   ",
            description = "bad",
            visibility = "Shared",
            pagesJson = "[]",
        });
        Assert.Equal(HttpStatusCode.BadRequest, blankName.StatusCode);

        var badJson = await alice.PostAsJsonAsync("/api/custom-reports", new
        {
            name = "Bad JSON",
            description = "bad",
            visibility = "Shared",
            pagesJson = "not-json",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

        var objectNotArray = await alice.PostAsJsonAsync("/api/custom-reports", new
        {
            name = "Object JSON",
            description = "bad",
            visibility = "Shared",
            pagesJson = "{}",
        });
        Assert.Equal(HttpStatusCode.BadRequest, objectNotArray.StatusCode);

        // ReadOnly cannot create reports
        var roCreate = await reader.PostAsJsonAsync("/api/custom-reports", new
        {
            name = "RO Attempt",
            description = "",
            visibility = "Personal",
            pagesJson = "[]",
        });
        Assert.Equal(HttpStatusCode.Forbidden, roCreate.StatusCode);

        // Alice creates Shared and Personal reports
        var sharedRes = await alice.PostAsJsonAsync("/api/custom-reports", new
        {
            name = "Alice Shared Board",
            description = "Shared team report",
            visibility = "Shared",
            pagesJson = "[{\"id\":\"p1\",\"title\":\"Overview\",\"widgets\":[]}]",
        });
        Assert.Equal(HttpStatusCode.Created, sharedRes.StatusCode);
        var sharedDto = (await sharedRes.Content.ReadFromJsonAsync<JsonObject>())!;
        var sharedId = (string)sharedDto["id"]!;

        var personalRes = await alice.PostAsJsonAsync("/api/custom-reports", new
        {
            name = "Alice Private Scratchpad",
            description = "Personal only",
            visibility = "Personal",
            pagesJson = "[{\"id\":\"p1\",\"title\":\"Private\",\"widgets\":[]}]",
        });
        Assert.Equal(HttpStatusCode.Created, personalRes.StatusCode);
        var personalDto = (await personalRes.Content.ReadFromJsonAsync<JsonObject>())!;
        var personalId = (string)personalDto["id"]!;

        // Alice sees both with canEdit = true
        var aliceList = (await alice.GetFromJsonAsync<JsonArray>("/api/custom-reports"))!;
        Assert.Contains(aliceList, x => (string?)x?["id"] == sharedId && (bool?)x?["canEdit"] == true);
        Assert.Contains(aliceList, x => (string?)x?["id"] == personalId && (bool?)x?["canEdit"] == true);

        // ReadOnly can GET shared report
        var readerList = (await reader.GetFromJsonAsync<JsonArray>("/api/custom-reports"))!;
        Assert.Contains(readerList, x => (string?)x?["id"] == sharedId);
        Assert.DoesNotContain(readerList, x => (string?)x?["id"] == personalId);

        // Bob sees Shared (canEdit = false) and NOT Alice's Personal
        var bobList = (await bob.GetFromJsonAsync<JsonArray>("/api/custom-reports"))!;
        Assert.Contains(bobList, x => (string?)x?["id"] == sharedId && (bool?)x?["canEdit"] == false);
        Assert.DoesNotContain(bobList, x => (string?)x?["id"] == personalId);

        // Bob gets 403 mutating Alice's Shared or Personal report
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PutAsJsonAsync($"/api/custom-reports/{sharedId}", new
        {
            name = "Tampered",
            description = "",
            visibility = "Shared",
            pagesJson = "[]",
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.DeleteAsync($"/api/custom-reports/{sharedId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.DeleteAsync($"/api/custom-reports/{personalId}")).StatusCode);

        // Admin sees Shared (canEdit = true), can update Shared, does NOT see Personal, and gets 403 deleting Personal
        var adminList = (await admin.GetFromJsonAsync<JsonArray>("/api/custom-reports"))!;
        Assert.Contains(adminList, x => (string?)x?["id"] == sharedId && (bool?)x?["canEdit"] == true);
        Assert.DoesNotContain(adminList, x => (string?)x?["id"] == personalId);

        var adminUpdateShared = await admin.PutAsJsonAsync($"/api/custom-reports/{sharedId}", new
        {
            name = "Alice Shared Board (Updated)",
            description = "Curated by Admin",
            visibility = "Shared",
            pagesJson = "[{\"id\":\"p1\",\"title\":\"Overview\",\"widgets\":[]}]",
        });
        Assert.Equal(HttpStatusCode.OK, adminUpdateShared.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.DeleteAsync($"/api/custom-reports/{personalId}")).StatusCode);

        // Alice deletes both
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/custom-reports/{sharedId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/custom-reports/{personalId}")).StatusCode);

        var aliceAfter = (await alice.GetFromJsonAsync<JsonArray>("/api/custom-reports"))!;
        Assert.DoesNotContain(aliceAfter, x => (string?)x?["id"] == sharedId);
        Assert.DoesNotContain(aliceAfter, x => (string?)x?["id"] == personalId);
    }
}
