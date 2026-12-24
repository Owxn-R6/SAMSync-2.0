using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #488: admins edit the dropdown lists in live, a rename follows onto records in live and demo, and demo gets the values.</summary>
public sealed class OptionListsApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string _role = "Admin";
    private readonly string _liveName = $"ol-live-{Guid.NewGuid():N}";
    private readonly string _demoName = $"ol-demo-{Guid.NewGuid():N}";

    private PlatformDbContext Db(string name) => new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(name).Options);

    private HttpClient Client(bool withDemo, string role = "Admin")
    {
        _role = role;
        var liveName = _liveName;
        var demoName = _demoName;
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
            builder.ConfigureTestServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) || d.ServiceType == typeof(PlatformDbContext)
                             || d.ServiceType == typeof(DemoDatabase)
                             || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(PlatformDbContext)))).ToList())
                    services.Remove(d);
                services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(liveName));
                if (withDemo) services.AddSingleton(new DemoDatabase(() => Db(demoName)));
                services.AddTransient<RoleAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(RoleAuthHandler);
                });
            });
        }).CreateBrowserClient();
    }

    [Theory]
    [InlineData("Lead")]
    [InlineData("Consultant")]
    [InlineData("CJT")]
    [InlineData("ReadOnly")]
    public async Task Only_admins_can_read_or_change_the_lists(string role)
    {
        var client = Client(withDemo: true, role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/option-lists")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/option-lists/ActivityType", new { name = "Lunch" })).StatusCode);
    }

    [Fact]
    public async Task Admins_add_rename_retire_and_order_values_and_records_follow_a_rename()
    {
        Guid call, meeting;
        var account = Guid.NewGuid();
        await using (var live = Db(_liveName))
        {
            live.LookupCatalog.AddRange(
                new SamLookupItem { Id = call = Guid.NewGuid(), Category = OptionLists.ActivityType, Code = "call", DisplayName = "Call", SortOrder = 10 },
                new SamLookupItem { Id = meeting = Guid.NewGuid(), Category = OptionLists.ActivityType, Code = "meeting", DisplayName = "Meeting", SortOrder = 20 });
            live.AccountActivities.Add(new SamAccountActivity { Id = Guid.NewGuid(), AccountId = account, ActivityType = "Call" });
            await live.SaveChangesAsync();
        }
        await using (var demo = Db(_demoName))
        {
            demo.AccountActivities.Add(new SamAccountActivity { Id = Guid.NewGuid(), AccountId = account, ActivityType = "Call" });
            await demo.SaveChangesAsync();
        }
        var client = Client(withDemo: true);

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/option-lists/ActivityType", new { name = "  CALL " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/option-lists/ActivityType", new { name = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/option-lists/Platform", new { name = "X" })).StatusCode);
        var added = await client.PostAsJsonAsync("/api/option-lists/ActivityType", new { name = "Site  visit" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var visit = Guid.Parse((string)(await added.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);

        var renamed = await client.PutAsJsonAsync($"/api/option-lists/ActivityType/{call}", new { name = "Phone call" });
        Assert.Equal(1, (int)(await renamed.Content.ReadFromJsonAsync<JsonObject>())!["records"]!);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/option-lists/ActivityType/{meeting}", new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/option-lists/ActivityType/order", new { ids = new[] { visit } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync("/api/option-lists/ActivityType/order", new { ids = new[] { visit, meeting, call } })).StatusCode);

        var lists = (await client.GetFromJsonAsync<JsonArray>("/api/option-lists"))!;
        var types = lists.First(l => (string?)l!["category"] == OptionLists.ActivityType)!["values"]!.AsArray();
        Assert.Equal("Site visit:true Meeting:false Phone call:true", string.Join(" ", types.Select(v => $"{v!["name"]}:{v["isActive"]}")));

        await using (var live = Db(_liveName))
        {
            Assert.Equal(["Site visit", "Phone call"], (await OptionLists.OfferedAsync(live))[OptionLists.ActivityType]);
            Assert.Equal("Phone call", (await live.AccountActivities.SingleAsync()).ActivityType);
            Assert.Contains(live.AuditLogs, a => a.Action == "OptionListValueRenamed");
        }
        await using (var demo = Db(_demoName))
        {
            Assert.Equal("Phone call", (await demo.AccountActivities.SingleAsync()).ActivityType);   // records follow in demo too
            Assert.Contains(demo.LookupCatalog, l => l.Id == visit);                                     // the list is copied
        }
    }

    [Fact]
    public async Task The_last_value_cant_be_retired_and_a_retired_value_isnt_added_twice()
    {
        var only = Guid.NewGuid();
        await using (var live = Db(_liveName))
        {
            live.LookupCatalog.AddRange(
                new SamLookupItem { Id = only, Category = OptionLists.BillingSchedule, Code = "1", DisplayName = "1 Year" },
                new SamLookupItem { Id = Guid.NewGuid(), Category = OptionLists.BillingSchedule, Code = "3", DisplayName = "3 Years", IsActive = false });
            await live.SaveChangesAsync();
        }
        var client = Client(withDemo: false);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/api/option-lists/BillingSchedule/{only}", new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/option-lists/BillingSchedule", new { name = "3 years" })).StatusCode);
    }

    [Fact]
    public async Task Ensure_value_finds_the_lists_spelling_or_adds_it_at_the_end()
    {
        await using var db = Db(_liveName);
        db.LookupCatalog.AddRange(
            new SamLookupItem { Id = Guid.NewGuid(), Category = OptionLists.ManagedServiceType, Code = "q", DisplayName = "QBR", SortOrder = 10 },
            new SamLookupItem { Id = Guid.NewGuid(), Category = OptionLists.ManagedServiceType, Code = "o", DisplayName = "Old Tier", SortOrder = 20, IsActive = false });
        await db.SaveChangesAsync();

        Assert.Equal(("QBR", false), await OptionLists.EnsureValueAsync(db, OptionLists.ManagedServiceType, " qbr "));
        Assert.Equal(("Old Tier", false), await OptionLists.EnsureValueAsync(db, OptionLists.ManagedServiceType, "old  tier"));   // retired: matched, not revived
        Assert.Equal(("Tier 9", true), await OptionLists.EnsureValueAsync(db, OptionLists.ManagedServiceType, " Tier  9"));
        Assert.Null(await OptionLists.EnsureValueAsync(db, OptionLists.ManagedServiceType, "  "));
        Assert.Throws<ArgumentException>(() => OptionLists.EnsureValueAsync(db, "Platform", "X").GetAwaiter().GetResult());
        Assert.Equal(["QBR", "Tier 9"], (await OptionLists.OfferedAsync(db))[OptionLists.ManagedServiceType]);
        Assert.Equal(30, db.LookupCatalog.Single(l => l.DisplayName == "Tier 9").SortOrder);
    }

    private sealed class RoleAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()),
                new Claim(ClaimTypes.Name, "Test Admin"),
                new Claim(ClaimTypes.Role, _role),
            ], AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }
}
