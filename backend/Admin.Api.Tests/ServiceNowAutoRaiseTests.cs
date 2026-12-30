using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #21, db/069: automatic raising is off until an admin switches it on, keeps to its limits, and only covers problems found since.</summary>
public sealed class ServiceNowAutoRaiseTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string DemoServiceNow = "50000000-0000-0000-0000-000000000002";
    private const string DemoAtlas = "50000000-0000-0000-0000-000000000001";
    private static readonly Guid Connection = Guid.NewGuid(), Alpha = Guid.NewGuid(), Beta = Guid.NewGuid(), Left = Guid.NewGuid();

    // The real saving path, on the in-memory database
    private WebApplicationFactory<Program> WithDatabase()
    {
        var name = $"auto-raise-{Guid.NewGuid():N}";
        var app = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(name))));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        db.Users.Add(new SharedUser { Id = Admin.Api.Auth.AdminDemoAuthHandler.DemoAdminId, FullName = "Sam Taylor", Email = "sam.taylor@example.com", AppRole = "Admin" });
        db.PlatformConnections.Add(new SharedPlatformConnection { Id = Connection, PlatformType = "ServiceNow", ConnectionName = "ServiceNow", AuthMode = "None" });
        db.Accounts.AddRange(new SharedAccount { Id = Alpha, Name = "Alpha Ltd" }, new SharedAccount { Id = Beta, Name = "Beta Ltd" }, new SharedAccount { Id = Left, Name = "Left Ltd", IsActive = false });
        db.SaveChanges();
        return app.Unlocked();
    }

    private static object Choices(bool all = true, Guid[]? accounts = null, bool amber = false, string[]? kinds = null, int readings = 2, int each = 2, int day = 10) => new
    {
        allCustomers = all, accountIds = accounts ?? [], includeAmber = amber, kinds = kinds ?? ["connector", "extender"],
        readingsBeforeRaising = readings, maxPerCustomerPerDay = each, maxPerDay = day,
    };

    private static string Url(string id, string tail = "") => $"/api/connections/{id}/auto-raise{tail}";
    private static async Task<JsonObject> Json(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    [Fact]
    public async Task Off_with_careful_limits_until_someone_switches_it_on()
    {
        await using var app = WithDatabase();
        var now = await Json(await app.CreateBrowserClient().GetAsync(Url($"{Connection}")));
        Assert.False((bool)now["isOn"]!);
        Assert.Null(now["switchedOnAt"]);
        Assert.False((bool)now["includeAmber"]!);
        Assert.Equal((2, 2, 10), ((int)now["readingsBeforeRaising"]!, (int)now["maxPerCustomerPerDay"]!, (int)now["maxPerDay"]!));
        Assert.Equal(ServiceNowAutoRaise.AllKinds, now["kinds"]!.AsArray().Select(k => (string)k!));

        // Looking saves nothing
        using var scope = app.Services.CreateScope();
        Assert.Empty(scope.ServiceProvider.GetRequiredService<SamSyncDbContext>().ServiceNowAutoRaise);
    }

    [Fact]
    public async Task Switching_on_records_who_and_when_and_off_and_on_again_starts_from_now()
    {
        await using var app = WithDatabase();
        var client = app.CreateBrowserClient();
        await Json(await client.PutAsJsonAsync(Url($"{Connection}"), Choices(all: false, accounts: [Alpha])));

        var on = await Json(await client.PostAsync(Url($"{Connection}", "/on"), null));
        Assert.True((bool)on["isOn"]!);
        Assert.Equal("Sam Taylor", (string?)on["switchedOnBy"]);
        Assert.Equal(Alpha.ToString(), (string?)Assert.Single(on["accountIds"]!.AsArray()));
        var first = (string?)on["switchedOnAt"];
        Assert.NotNull(first);

        // Pressing it twice doesn't lose the date
        Assert.Equal(first, (string?)(await Json(await client.PostAsync(Url($"{Connection}", "/on"), null)))["switchedOnAt"]);

        var off = await Json(await client.PostAsync(Url($"{Connection}", "/off"), null));
        Assert.False((bool)off["isOn"]!);
        Assert.Equal(Alpha.ToString(), (string?)Assert.Single(off["accountIds"]!.AsArray()));   // the choices are kept

        Assert.NotEqual(first, (string?)(await Json(await client.PostAsync(Url($"{Connection}", "/on"), null)))["switchedOnAt"]);

        using var scope = app.Services.CreateScope();
        var logs = await scope.ServiceProvider.GetRequiredService<SamSyncDbContext>().AuditLogs.OrderBy(a => a.OccurredAt).ToListAsync();
        Assert.Equal(["ServiceNowAutoRaiseChanged", "ServiceNowAutoRaiseSwitchedOn", "ServiceNowAutoRaiseSwitchedOff", "ServiceNowAutoRaiseSwitchedOn"], logs.Select(l => l.Action));
        Assert.All(logs, l => Assert.Equal((Connection, "servicenow_auto_raise", (Guid?)Admin.Api.Auth.AdminDemoAuthHandler.DemoAdminId), (l.EntityId!.Value, l.EntityTable, l.ActorUserId)));
        Assert.Contains("\"from\"", logs[0].DiffJson);
    }

    [Fact]
    public async Task Covering_more_while_on_starts_again_from_now_and_covering_less_or_new_limits_do_not()
    {
        await using var app = WithDatabase();
        var client = app.CreateBrowserClient();
        async Task<string?> Save(object choices) => (string?)(await Json(await client.PutAsJsonAsync(Url($"{Connection}"), choices)))["switchedOnAt"];

        Assert.Null(await Save(Choices(all: false, accounts: [Alpha, Beta])));
        var date = (string?)(await Json(await client.PostAsync(Url($"{Connection}", "/on"), null)))["switchedOnAt"];
        Assert.Equal(date, await Save(Choices(all: false, accounts: [Alpha], kinds: ["connector"])));
        Assert.Equal(date, await Save(Choices(all: false, accounts: [Alpha], kinds: ["connector"], readings: 3, each: 5, day: 20)));

        foreach (var more in new[]
        {
            Choices(all: false, accounts: [Alpha], kinds: ["connector", "agents"]),
            Choices(all: false, accounts: [Alpha], kinds: ["connector", "agents"], amber: true),
            Choices(all: false, accounts: [Alpha, Beta], kinds: ["connector", "agents"], amber: true),
            Choices(kinds: ["connector", "agents"], amber: true),
        })
        {
            var next = await Save(more);
            Assert.NotEqual(date, next);
            date = next;
        }
        Assert.Equal(date, await Save(Choices(all: false, accounts: [Beta], kinds: ["connector", "agents"], amber: true)));
    }

    [Fact]
    public async Task Choices_outside_the_limits_are_refused_and_change_nothing()
    {
        await using var app = WithDatabase();
        var client = app.CreateBrowserClient();
        foreach (var bad in new[]
        {
            Choices(kinds: []), Choices(kinds: ["housekeeping"]), Choices(all: false), Choices(all: false, accounts: [Guid.NewGuid()]), Choices(all: false, accounts: [Alpha, Left]),
            Choices(readings: 0), Choices(readings: 11), Choices(each: 0), Choices(each: 11), Choices(day: 0), Choices(day: 51),
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Url($"{Connection}"), bad)).StatusCode);

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        Assert.Empty(db.ServiceNowAutoRaise);
        Assert.Empty(db.AuditLogs);
    }

    [Fact]
    public async Task A_switched_off_connection_cannot_start_it_but_it_can_always_be_stopped()
    {
        await using var app = WithDatabase();
        var client = app.CreateBrowserClient();
        await Json(await client.PostAsync(Url($"{Connection}", "/on"), null));
        await client.PostAsync($"/api/connections/{Connection}/toggle", null);
        Assert.False((bool)(await Json(await client.PostAsync(Url($"{Connection}", "/off"), null)))["isOn"]!);
        var refused = await client.PostAsync(Url($"{Connection}", "/on"), null);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("switched off", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Only_admins_and_only_a_ServiceNow_connection()
    {
        var lead = factory.CreateBrowserClient();
        lead.DefaultRequestHeaders.Add("X-Demo-Role", "Lead");
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.GetAsync(Url(DemoServiceNow))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PutAsJsonAsync(Url(DemoServiceNow), Choices())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsync(Url(DemoServiceNow, "/on"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.PostAsync(Url(DemoServiceNow, "/off"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateBrowserClient().PostAsync(Url(DemoAtlas, "/on"), null)).StatusCode);
    }

    [Fact]
    public async Task Demo_store_keeps_it_and_audits_it_too()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });
        var client = app.CreateBrowserClient();
        await Json(await client.PutAsJsonAsync(Url(DemoServiceNow), Choices(day: 7)));
        await Json(await client.PostAsync(Url(DemoServiceNow, "/on"), null));
        var now = await Json(await client.GetAsync(Url(DemoServiceNow)));
        Assert.Equal((true, 7, "Sam Taylor"), ((bool)now["isOn"]!, (int)now["maxPerDay"]!, (string?)now["switchedOnBy"]));
        var audit = await client.GetFromJsonAsync<JsonObject>("/api/audit?sourceApp=admin&action=ServiceNowAutoRaiseSwitchedOn&limit=50");
        Assert.Single(audit!["items"]!.AsArray());
    }

    [Fact]
    public void Codes_are_read_from_stored_cases_and_never_guessed()
    {
        var (found, unclear) = ServiceNowCodes.FoundIn(
        [
            """{"priority":{"value":"2","display_value":"2 - High"},"state":{"value":"10","display_value":"Open"}}""",
            """{"priority":{"value":"2","display_value":"2 - high"},"state":{"value":"18","display_value":"Awaiting Info"}}""",
            """{"state":{"value":"3","display_value":"Closed"}}""",
            """{"state":{"value":"7","display_value":"closed"}}""",
            """{"priority":{"value":"9","display_value":"9"},"state":{"value":"","display_value":""}}""",
            """{"priority":"4","state":null}""", "[]", "not json",
        ]);
        Assert.Equal(["priority|2 - High|2", "state|Open|10", "state|Awaiting Customer|18"], found.Select(m => $"{m.Field}|{m.Label}|{m.Code}"));
        Assert.Equal(["state: Closed"], unclear);
        // The one SAMSync renames is found again when a request is shown
        Assert.Contains("\"18\"", ServiceNowCodes.Apply("""{"state":"Awaiting Info"}""", found).Json);
    }

    [Fact]
    public async Task Finding_codes_reads_only_live_ServiceNow_cases_and_saves_nothing()
    {
        await using var app = WithDatabase();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        SharedConnectorRecord Record(string key, string code, DateTimeOffset? archived = null) => new()
        {
            Id = Guid.NewGuid(), ConnectionId = Connection, PlatformType = "ServiceNow", DatasetKey = key, ExternalId = $"{Guid.NewGuid()}", ArchivedAt = archived,
            PayloadJson = $$$"""{"state":{"value":"{{{code}}}","display_value":"State {{{code}}}"}}""",
        };
        db.ConnectorRecords.AddRange(Record("cases", "1"), Record("contacts", "2"), Record("cases", "3", DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();

        var found = await Json(await app.CreateBrowserClient().GetAsync("/api/servicenow-codes/found"));
        Assert.Equal("State 1", (string?)Assert.Single(found["mappings"]!.AsArray())!["label"]);
        Assert.Equal(1, (int)found["cases"]!);
        Assert.Empty(db.ServiceNowCodeMappings);

        var lead = app.CreateBrowserClient();
        lead.DefaultRequestHeaders.Add("X-Demo-Role", "Lead");
        Assert.Equal(HttpStatusCode.Forbidden, (await lead.GetAsync("/api/servicenow-codes/found")).StatusCode);
    }
}
