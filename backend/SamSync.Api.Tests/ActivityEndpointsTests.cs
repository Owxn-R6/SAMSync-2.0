using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #173: the customer activity log, its permissions, last touch and due follow-ups.</summary>
public sealed class ActivityEndpointsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static HttpClient Client(WebApplicationFactory<Program> f, string role, string user)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        client.DefaultRequestHeaders.Add("X-Dev-User", user);
        return client;
    }

    private static object Activity(string date, string? followUp = null, bool done = false, string accountId = "acc-001") => new
    {
        accountId,
        type = "Call",
        date,
        attendees = "Jo Bloggs",
        summary = "Talked about the renewal",
        outcome = "Quote to follow",
        followUpDate = followUp,
        followUpOwnerUserId = "usr-001", // issue #486: a user, not a typed name
        followUpDone = done
    };

    private static async Task<string> CreateAsync(HttpClient client, object activity)
    {
        var res = await client.PostAsJsonAsync("/api/activities", activity);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (string)(await res.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
    }

    [Fact]
    public async Task Only_the_author_or_an_admin_or_lead_can_change_or_delete()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var author = Client(isolated, "Consultant", "author@example.test");
        var other = Client(isolated, "Support", "other@example.test");
        var id = await CreateAsync(author, Activity("2026-01-10"));

        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync($"/api/activities/{id}", Activity("2026-01-11"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.DeleteAsync($"/api/activities/{id}")).StatusCode);
        var seen = await other.GetFromJsonAsync<JsonArray>("/api/activities?accountId=acc-001");
        Assert.False((bool)seen![0]!["canEdit"]!);

        Assert.Equal(HttpStatusCode.OK, (await author.PutAsJsonAsync($"/api/activities/{id}", Activity("2026-01-11"))).StatusCode);
        var lead = Client(isolated, "Lead", "lead@example.test");
        Assert.Equal(HttpStatusCode.NoContent, (await lead.DeleteAsync($"/api/activities/{id}")).StatusCode);
    }

    [Fact]
    public async Task ReadOnly_can_read_but_not_write()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var id = await CreateAsync(Client(isolated, "Admin", "admin@example.test"), Activity("2026-01-10"));
        var reader = Client(isolated, "ReadOnly", "admin@example.test");

        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync("/api/activities?accountId=acc-001")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync("/api/activities", Activity("2026-01-10"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsJsonAsync($"/api/activities/{id}", Activity("2026-01-10"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.DeleteAsync($"/api/activities/{id}")).StatusCode);
    }

    [Fact]
    public async Task Last_touch_is_the_latest_activity_date_and_follows_deletes()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Admin", "admin@example.test");
        var latest = await CreateAsync(client, Activity("2026-03-01"));
        await CreateAsync(client, Activity("2026-02-01"));

        Assert.Equal("2026-03-01", (string)(await client.GetFromJsonAsync<JsonObject>("/api/activities/last-touch"))!["acc-001"]!);
        await client.DeleteAsync($"/api/activities/{latest}");
        Assert.Equal("2026-02-01", (string)(await client.GetFromJsonAsync<JsonObject>("/api/activities/last-touch"))!["acc-001"]!);
    }

    [Fact]
    public async Task Due_follow_ups_leave_out_later_and_done_ones()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Admin", "admin@example.test");
        var overdue = await CreateAsync(client, Activity("2026-01-01", "2026-01-05"));
        await CreateAsync(client, Activity("2026-01-01", "2026-06-01"));
        await CreateAsync(client, Activity("2026-01-01", "2026-01-05", done: true));
        await CreateAsync(client, Activity("2026-01-01"));

        var due = await client.GetFromJsonAsync<JsonArray>("/api/activities?followUpDueBy=2026-02-01");
        Assert.Equal(overdue, (string)Assert.Single(due!)!["id"]!);
    }

    [Fact]
    public async Task Bad_input_is_refused()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var client = Client(isolated, "Admin", "admin@example.test");

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/activities", Activity("2099-01-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/activities", Activity("not a date"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/activities", Activity("2026-01-01", accountId: "nope"))).StatusCode);
    }
}
