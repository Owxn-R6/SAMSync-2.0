using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #547: a managed service account picks one of the Admins' SLA policies; consultancy pages read the project templates.</summary>
public sealed class ContractSettingsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly SlaPolicy Gold = new(Guid.NewGuid(), "Gold", 2, 4, 8, 8);

    [Fact]
    public async Task A_managed_account_picks_a_listed_SLA_policy_and_reads_the_project_templates()
    {
        var dbName = $"contract-{Guid.NewGuid():N}";
        await using (var seed = Db(dbName))
        {
            seed.AppSettings.AddRange(
                new SharedAppSetting { Key = SlaPolicy.Key, Value = JsonSerializer.Serialize(new[] { Gold }, Web) },
                new SharedAppSetting { Key = ProjectTemplate.Key, Value = JsonSerializer.Serialize(new[] { new ProjectTemplate(Guid.NewGuid(), "Healthcheck", [new("Kick-off", 2, 0)]) }, Web) });
            await seed.SaveChangesAsync();
        }
        // The accounts stay in memory; only the settings come from the (reference) database
        await using var isolated = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddScoped(_ => Db(dbName))));
        var client = isolated.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");

        Assert.Equal("Gold", Assert.Single((await client.GetFromJsonAsync<List<SlaPolicy>>("/api/accounts/sla-policies"))!).Name);
        Assert.Equal("Kick-off", Assert.Single((await client.GetFromJsonAsync<List<ProjectTemplate>>("/api/consultancy/templates"))!).Tasks[0].Name);

        async Task<Account> Fresh() => (await client.GetFromJsonAsync<List<Account>>("/api/accounts"))!.Single(a => a.Id == "acc-001");
        var account = await Fresh();
        Assert.Equal("", account.SlaPolicyId);

        account.SlaPolicyId = Guid.NewGuid().ToString();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
        account.SlaPolicyId = Gold.Id.ToString();
        account.IsManagedService = false;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
        account.IsManagedService = true;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
        Assert.Equal(Gold.Id.ToString(), (await Fresh()).SlaPolicyId);

        // A policy the Admins later remove doesn't block other edits; clearing is always allowed
        await using (var change = Db(dbName))
        {
            (await change.AppSettings.SingleAsync(s => s.Key == SlaPolicy.Key)).Value = "[]";
            await change.SaveChangesAsync();
        }
        account = await Fresh();
        account.Vendors = "Microsoft";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
        account.SlaPolicyId = "";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-001", account)).StatusCode);
        Assert.Equal("", (await Fresh()).SlaPolicyId);
    }

    [Fact]
    public async Task Without_a_database_there_are_no_policies_or_templates()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "ReadOnly");
        Assert.Empty((await client.GetFromJsonAsync<List<SlaPolicy>>("/api/accounts/sla-policies"))!);
        Assert.Empty((await client.GetFromJsonAsync<List<ProjectTemplate>>("/api/consultancy/templates"))!);
    }

    [Fact]
    public async Task Postgres_repository_saves_and_clears_the_SLA_policy()
    {
        await using var db = Db($"contract-repo-{Guid.NewGuid():N}");
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), new NoOpOutboundSyncDispatcher());
        var created = await repo.CreateAccountAsync(new Account { Name = "Contoso", IsManagedService = true }, "consultant@example.test");
        var saved = (await repo.GetAccountsAsync()).Single(a => a.Id == created.Id);
        saved.SlaPolicyId = Gold.Id.ToString();
        await repo.UpdateAccountAsync(saved.Id, saved, "consultant@example.test");
        db.ChangeTracker.Clear();
        Assert.Equal(Gold.Id, (await db.AccountProfiles.SingleAsync()).SlaPolicyId);
        saved.SlaPolicyId = "";
        await repo.UpdateAccountAsync(saved.Id, saved, "consultant@example.test");
        db.ChangeTracker.Clear();
        Assert.Null((await db.AccountProfiles.SingleAsync()).SlaPolicyId);
    }

    [Fact]
    public void Stored_lists_that_fail_their_rules_read_as_empty()
    {
        Assert.Empty(SlaPolicy.Parse("not json"));
        Assert.Empty(SlaPolicy.Parse("""[{"id":"00000000-0000-0000-0000-000000000000","name":"Zero","p1Hours":1,"p2Hours":1,"p3Hours":1,"p4Hours":1}]"""));
        Assert.Empty(SlaPolicy.Parse("[null]"));
        Assert.Empty(ProjectTemplate.Parse($$"""[{"id":"{{Guid.NewGuid()}}","name":"No tasks","tasks":[]}]"""));
        Assert.Equal(Gold, Assert.Single(SlaPolicy.Parse(JsonSerializer.Serialize(new[] { Gold }, Web))));
    }

    private static PlatformDbContext Db(string name) => new(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(name).Options);
}
