using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSync.Api.Services;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using SamSyncOrbit.SharedData.ReleaseNotes;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #319: in demo mode, reference data (release notes, templates, catalog, lookups, calendar rules) is read from and
/// saved to live, and customer data never is.
/// </summary>
public sealed class DemoSharedReferenceTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Analysts = AccountFieldOptions.IntelligenceAnalystCategory;
    private const string Actor = "lead@example.test";

    private static PlatformDbContext InMemory(string name)
        => new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(name).Options);

    private static ActiveDataMode Mode(string mode)
    {
        var m = new ActiveDataMode();
        m.Set(mode);
        return m;
    }

    // A request scope as Program wires it: PlatformDbContext follows the mode, the keyed one is always live.
    private static void Register(IServiceCollection services, string live, string demo, string mode)
    {
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(mode == DataModes.Demo ? demo : live));
        services.AddKeyedScoped(DataModes.LiveDbKey, (_, _) => InMemory(live));
        services.AddScoped(_ => Mode(mode));
    }

    private static ServiceProvider Wired(string live, string demo, string mode = DataModes.Demo)
    {
        var services = new ServiceCollection();
        Register(services, live, demo, mode);
        services.AddScoped<IMessageBus, StubMessageBus>();
        services.AddScoped<PostgresSamSyncRepository>();
        services.AddScoped<PostgresVendorReleaseStore>();
        services.AddScoped<PostgresCalendarService>();
        return services.BuildServiceProvider();
    }

    private sealed record Seeded(Guid DemoAccount, Guid LiveProduct, Guid LiveLookup);

    private static async Task<Seeded> SeedAsync(string liveName, string demoName)
    {
        await using var live = InMemory(liveName);
        await using var demo = InMemory(demoName);
        var product = new SharedProduct { Id = Guid.NewGuid(), ProductName = "Live product" };
        var lookup = new SamLookupItem { Id = Guid.NewGuid(), Category = Analysts, Code = "a", DisplayName = "Live analyst", IsActive = true };
        live.Products.Add(product);
        live.LookupCatalog.Add(lookup);
        live.VendorReleaseNotes.Add(new SharedVendorReleaseNote { Id = Guid.NewGuid(), Url = "https://docs.example/rn", Title = "Live notes" });
        live.CalendarScheduleRules.Add(new SamCalendarScheduleRule { Id = Guid.NewGuid(), Name = "Live QBR" });
        live.Accounts.Add(new SharedAccount { Id = Guid.NewGuid(), Name = "Real Customer", IsActive = true });
        await live.SaveChangesAsync();

        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Demo Co", IsActive = true };
        demo.Accounts.Add(account);
        demo.AccountProfiles.Add(new SamAccountProfile { AccountId = account.Id, IntelAnalystLookupId = lookup.Id, NextRenewalDate = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(6) });
        // What the mirror left in demo, now out of date, plus a seeded list item live doesn't have.
        demo.Products.Add(new SharedProduct { Id = product.Id, ProductName = "Stale name" });
        demo.LookupCatalog.Add(new SamLookupItem { Id = lookup.Id, Category = Analysts, Code = "a", DisplayName = "Stale analyst", IsActive = true });
        demo.LookupCatalog.Add(new SamLookupItem { Id = Guid.NewGuid(), Category = Analysts, Code = "d", DisplayName = "Demo analyst", IsActive = true });
        demo.AccountProducts.Add(new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = account.Id, ProductId = product.Id });
        demo.VendorReleaseNotes.Add(new SharedVendorReleaseNote { Id = Guid.NewGuid(), Url = "https://docs.example/demo", Title = "Demo notes" });
        await demo.SaveChangesAsync();
        return new(account.Id, product.Id, lookup.Id);
    }

    [Fact]
    public async Task Demo_mode_reads_reference_data_from_live_and_customer_data_from_demo()
    {
        var (liveName, demoName) = ($"live-{Guid.NewGuid():N}", $"demo-{Guid.NewGuid():N}");
        await SeedAsync(liveName, demoName);
        foreach (var (name, value) in new[] { (liveName, "Live type"), (demoName, "Demo type") })
        {
            await using var seed = InMemory(name);
            seed.LookupCatalog.Add(new SamLookupItem { Id = Guid.NewGuid(), Category = OptionLists.ActivityType, Code = value, DisplayName = value });
            await seed.SaveChangesAsync();
        }
        await using var sp = Wired(liveName, demoName);
        using var scope = sp.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<PostgresSamSyncRepository>();

        var account = Assert.Single(await repo.GetAccountsAsync());
        Assert.Equal(("Demo Co", "Live analyst"), (account.Name, account.IntelligenceAnalyst));
        Assert.Equal(["Live analyst"], (await repo.GetFieldListAsync(Analysts)).Select(i => i.Name));
        Assert.Equal(["Live type"], (await repo.GetOptionListsAsync())[OptionLists.ActivityType]);   // issue #488
        var held = Assert.Single(await repo.GetAccountProductsAsync());
        Assert.Equal(("Demo Co", "Live product"), (held.AccountName, held.ProductName));

        var notes = await scope.ServiceProvider.GetRequiredService<PostgresVendorReleaseStore>().ListAsync();
        Assert.Equal(["Live notes"], notes!.Select(n => n.Title));

        var rule = Assert.Single(await scope.ServiceProvider.GetRequiredService<PostgresCalendarService>().GetRulesAsync());
        Assert.Equal("Live QBR", rule.Rule.Name);
        Assert.Equal(["Demo Co"], rule.Accounts.Select(a => a.AccountName));
    }

    [Fact]
    public async Task Demo_mode_saves_reference_data_to_live_and_mirrors_what_demo_rows_then_point_at()
    {
        var (liveName, demoName) = ($"live-{Guid.NewGuid():N}", $"demo-{Guid.NewGuid():N}");
        var seeded = await SeedAsync(liveName, demoName);
        await using var sp = Wired(liveName, demoName);
        using (var scope = sp.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<PostgresSamSyncRepository>();
            var created = await repo.CreateAccountProductAsync(new AccountProduct { AccountId = seeded.DemoAccount.ToString(), ProductName = "New product" }, Actor);
            Assert.Equal(AccountItemMutationStatus.Success, created.Status);
            await repo.AddFieldListItemAsync(Analysts, "New analyst", Actor);

            var calendar = scope.ServiceProvider.GetRequiredService<PostgresCalendarService>();
            var rule = await calendar.CreateRuleAsync(new UpsertCalendarRuleRequest { Name = "New rule" }, Actor);
            Assert.True(rule.Accounts.Single().PlannedCount > 0);
        }

        await using var live = InMemory(liveName);
        await using var demo = InMemory(demoName);
        var newProduct = await live.Products.SingleAsync(p => p.ProductName == "New product");
        Assert.Contains(demo.AccountProducts, p => p.ProductId == newProduct.Id);
        Assert.Contains(demo.Products, p => p.Id == newProduct.Id);              // mirrored straight away
        Assert.Empty(live.AccountProducts);                                     // customer data stayed in demo

        var item = await live.LookupCatalog.SingleAsync(l => l.DisplayName == "New analyst");
        Assert.Contains(demo.LookupCatalog, l => l.Id == item.Id);
        Assert.Contains(live.AuditLogs, a => a.Action == "AccountFieldListItemAdded");
        Assert.DoesNotContain(demo.AuditLogs, a => a.Action == "AccountFieldListItemAdded");

        var newRule = await live.CalendarScheduleRules.SingleAsync(r => r.Name == "New rule");
        Assert.Contains(demo.CalendarScheduleRules, r => r.Id == newRule.Id);
        Assert.Contains(demo.CalendarEvents, e => e.RuleId == newRule.Id && e.AccountId == seeded.DemoAccount);
        Assert.Empty(live.CalendarEvents);

        using (var scope = sp.CreateScope())
            Assert.True(await scope.ServiceProvider.GetRequiredService<PostgresCalendarService>().DeleteRuleAsync(newRule.Id, Actor));
        Assert.DoesNotContain(live.CalendarScheduleRules.AsNoTracking(), r => r.Id == newRule.Id);
        Assert.DoesNotContain(demo.CalendarScheduleRules.AsNoTracking(), r => r.Id == newRule.Id);   // live's cascade can't reach demo
    }

    [Fact]
    public async Task Live_mode_and_an_unresolved_mode_use_the_request_context_unchanged()
    {
        await using var db = InMemory($"db-{Guid.NewGuid():N}");
        await using var live = InMemory($"live-{Guid.NewGuid():N}");
        Assert.Same(db, db.ReferenceDb(live, Mode(DataModes.Live)));
        Assert.Same(db, db.ReferenceDb(live, new ActiveDataMode()));
        Assert.Same(db, db.ReferenceDb(null, Mode(DataModes.Demo)));
        Assert.Same(live, db.ReferenceDb(live, Mode(DataModes.Demo)));
        await db.MirrorReferenceIfDemoAsync(db);   // nothing to copy to itself

        // Without the demo wiring (in-memory runs, most tests) the optional keyed context resolves to null.
        var services = new ServiceCollection();
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase($"plain-{Guid.NewGuid():N}"));
        services.AddScoped<PostgresCalendarService>();
        await using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<PostgresCalendarService>().GetRulesAsync());
        Assert.Same(scope.ServiceProvider.GetRequiredService<PlatformDbContext>(), scope.ServiceProvider.GetReferencePlatformDb());
    }

    [Fact]
    public async Task Demo_documents_take_lookups_and_products_from_live()
    {
        var (liveName, demoName) = ($"live-{Guid.NewGuid():N}", $"demo-{Guid.NewGuid():N}");
        var seeded = await SeedAsync(liveName, demoName);
        await using var live = InMemory(liveName);
        await using var demo = InMemory(demoName);
        var platform = new SamLookupItem { Id = Guid.NewGuid(), Category = "Platform", Code = "p", DisplayName = "Live platform" };
        live.LookupCatalog.Add(platform);
        await live.SaveChangesAsync();
        (await demo.AccountProfiles.SingleAsync()).PlatformLookupId = platform.Id;
        await demo.SaveChangesAsync();

        var ctx = await new DocumentDataResolver().ResolveAsync(demo, new DocumentResolveRequest { AccountId = seeded.DemoAccount }, default, live);

        Assert.Equal("Live platform", ctx.Scalars["Platform_Type"]);
        Assert.Contains("Live product", System.Text.Json.JsonSerializer.Serialize(ctx.Collections));
    }

    [Fact]
    public async Task Demo_mode_lists_live_templates()
    {
        var (liveName, demoName) = ($"live-{Guid.NewGuid():N}", $"demo-{Guid.NewGuid():N}");
        await using (var live = InMemory(liveName))
        await using (var demo = InMemory(demoName))
        {
            live.DocumentTemplates.Add(new DocumentTemplate { Id = Guid.NewGuid(), TemplateKey = "l", Name = "Live template", Status = "Published" });
            demo.DocumentTemplates.Add(new DocumentTemplate { Id = Guid.NewGuid(), TemplateKey = "d", Name = "Demo template", Status = "Published" });
            await live.SaveChangesAsync();
            await demo.SaveChangesAsync();
        }
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PlatformDbContext>>();
            services.RemoveAll<PlatformDbContext>();
            Register(services, liveName, demoName, DataModes.Demo);
        }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");

        var res = await client.GetAsync("/api/documents/templates");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(["Live template"], (await res.Content.ReadFromJsonAsync<JsonArray>())!.Select(t => (string?)t!["name"]));
    }

    [Fact]
    public async Task Demo_mode_reads_escalation_thresholds_from_live()
    {
        var (liveName, demoName) = ($"live-{Guid.NewGuid():N}", $"demo-{Guid.NewGuid():N}");
        await using (var live = InMemory(liveName))
        {
            live.AutomationRules.Add(new PlatformAutomationRule { Id = Guid.NewGuid(), JobKey = Escalations.JobKey, ConditionsJson = """{"p1Hours":30}""" });
            await live.SaveChangesAsync();
        }
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PlatformDbContext>>();
            services.RemoveAll<PlatformDbContext>();
            Register(services, liveName, demoName, DataModes.Demo);
        }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Lead");

        var res = await client.GetAsync("/api/reports/escalations");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(30, (double)(await res.Content.ReadFromJsonAsync<JsonObject>())!["thresholds"]!["p1Hours"]!);
    }

    [Fact]
    public async Task Real_postgres_demo_mode_shares_reference_data_with_live_but_not_customer_data()
    {
        var server = TestEnvironment.Postgres;
        var (liveName, demoName) = ($"samsync_live_{Guid.NewGuid():N}", $"samsync_demo_{Guid.NewGuid():N}");
        string Connection(string name) => new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {liveName}");
        await Execute(server, $"CREATE DATABASE {demoName}");
        try
        {
            foreach (var name in new[] { liveName, demoName })
            {
                await Execute(Connection(name), "CREATE EXTENSION citext");
                await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(Connection(name)).Options);
                // The model maps the foreign key a new product must satisfy in demo (#435), so EnsureCreated makes it
                await db.Database.EnsureCreatedAsync();
            }
            var accountId = Guid.NewGuid();
            await using (var demo = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(Connection(demoName)).Options))
            {
                demo.Accounts.Add(new SharedAccount { Id = accountId, Name = "Demo Co", IsActive = true });
                await demo.SaveChangesAsync();
            }

            var services = new ServiceCollection();
            services.AddSharedPostgresWithDemoMode(Connection(liveName), Connection(demoName));
            services.AddScoped<IMessageBus, StubMessageBus>();
            services.AddScoped<PostgresSamSyncRepository>();
            services.AddScoped<PostgresVendorReleaseStore>();
            await using var sp = services.BuildServiceProvider();
            using (var scope = sp.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<ActiveDataMode>().Set(DataModes.Demo);
                var repo = scope.ServiceProvider.GetRequiredService<PostgresSamSyncRepository>();
                var created = await repo.CreateAccountProductAsync(new AccountProduct { AccountId = accountId.ToString(), ProductName = "New product" }, Actor);
                Assert.Equal(AccountItemMutationStatus.Success, created.Status);
                await scope.ServiceProvider.GetRequiredService<PostgresVendorReleaseStore>()
                    .SaveAsync(new FlexeraReleaseNotePage("https://docs.example/rn", "p", "P", "rn", "Notes", "text", "<p>text</p>", "hash"), DateTimeOffset.UtcNow);
            }

            await using var live = sp.GetRequiredKeyedService<PlatformDbContext>(DataModes.LiveDbKey);
            Assert.Equal(["New product"], await live.Products.Select(p => p.ProductName).ToListAsync());
            Assert.Equal(1, await live.VendorReleaseNotes.CountAsync());
            Assert.Empty(await live.AccountProducts.ToListAsync());
            Assert.Empty(await live.Accounts.ToListAsync());
            await using var check = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(Connection(demoName)).Options);
            Assert.Equal(1, await check.AccountProducts.CountAsync());
            Assert.Equal(0, await check.VendorReleaseNotes.CountAsync());
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {liveName} WITH (FORCE)");
            await Execute(server, $"DROP DATABASE IF EXISTS {demoName} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
