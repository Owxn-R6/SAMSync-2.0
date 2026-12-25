using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #556: an account's parent and a contact's "reports to" (db/136).</summary>
[Collection("Real PostgreSQL")]   // the script test creates a database on the shared test server
public sealed class AccountHierarchyTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Actor = "lead@example.test";

    [Fact]
    public void Parent_rules_refuse_self_missing_loops_and_more_than_five_levels()
    {
        // a > b > c > d, and e on its own with child f
        var parentOf = new Dictionary<string, string> { ["a"] = "", ["b"] = "a", ["c"] = "b", ["d"] = "c", ["e"] = "", ["f"] = "e" };
        Assert.Null(AccountHierarchy.AccountParentError("e", "", parentOf));
        Assert.Contains("5 levels", AccountHierarchy.AccountParentError("e", "d", parentOf));                 // 4 above + e, f below = 6
        Assert.Null(AccountHierarchy.AccountParentError("e", "c", parentOf));                                 // 3 + 2 = 5
        Assert.Null(AccountHierarchy.AccountParentError("", "d", parentOf));                                  // a new account: 4 + 1
        Assert.Contains("own parent", AccountHierarchy.AccountParentError("b", "b", parentOf));
        Assert.Contains("loop", AccountHierarchy.AccountParentError("a", "d", parentOf));
        Assert.Contains("deleted", AccountHierarchy.AccountParentError("a", "gone", parentOf));

        // A loop already stored doesn't hang the check
        var looped = new Dictionary<string, string> { ["x"] = "y", ["y"] = "x", ["z"] = "" };
        Assert.NotNull(AccountHierarchy.AccountParentError("z", "x", looped));
    }

    [Fact]
    public void Reports_to_rules_refuse_self_other_accounts_and_loops_but_have_no_depth_limit()
    {
        var chain = Enumerable.Range(0, 10).ToDictionary(i => $"c{i}", i => i == 0 ? "" : $"c{i - 1}");
        chain["new"] = "";
        Assert.Null(AccountHierarchy.ReportsToError("new", "c9", chain));
        Assert.Contains("themselves", AccountHierarchy.ReportsToError("c1", "c1", chain));
        Assert.Contains("same account", AccountHierarchy.ReportsToError("c1", "elsewhere", chain));
        Assert.Contains("loop", AccountHierarchy.ReportsToError("c0", "c9", chain));
    }

    [Fact]
    public async Task The_api_sets_and_checks_the_parent_and_reports_to_and_read_only_cannot()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Lead");
        async Task<Account> Account(string id) => (await client.GetFromJsonAsync<List<Account>>("/api/accounts"))!.Single(a => a.Id == id);

        var child = await Account("acc-002");
        child.ParentAccountId = "acc-001";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-002", child)).StatusCode);
        Assert.Equal("acc-001", (await Account("acc-002")).ParentAccountId);

        var parent = await Account("acc-001");
        parent.ParentAccountId = "acc-002";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", parent)).StatusCode);
        parent.ParentAccountId = "acc-nope";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/accounts/acc-001", parent)).StatusCode);
        // Other edits still save while the parent stays as it is
        child = await Account("acc-002");
        child.Vendors = "Microsoft";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/accounts/acc-002", child)).StatusCode);

        // Contacts: a new one reports to the lead; the lead can't then report to them, nor anyone on another account
        var created = await client.PostAsJsonAsync("/api/contacts", new AccountContact { AccountId = "acc-001", FullName = "Pat Report", ReportsToContactId = "cnt-001" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var report = (await created.Content.ReadFromJsonAsync<AccountContact>())!;
        Assert.Equal("cnt-001", report.ReportsToContactId);
        var lead = (await client.GetFromJsonAsync<List<AccountContact>>("/api/contacts"))!.Single(c => c.Id == "cnt-001");
        lead.ReportsToContactId = report.Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/contacts/cnt-001", lead)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/contacts", new AccountContact { AccountId = "acc-002", FullName = "Elsewhere", ReportsToContactId = "cnt-001" })).StatusCode);

        // Removing the manager leaves the report with nobody above them
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/contacts/cnt-001/archive", new { reason = "" })).StatusCode);
        Assert.Equal("", (await client.GetFromJsonAsync<List<AccountContact>>("/api/contacts"))!.Single(c => c.Id == report.Id).ReportsToContactId);

        var readOnly = factory.CreateClient();
        readOnly.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        readOnly.DefaultRequestHeaders.Add("X-Dev-Role", "ReadOnly");
        child.ParentAccountId = "";
        Assert.Equal(HttpStatusCode.Forbidden, (await readOnly.PutAsJsonAsync("/api/accounts/acc-002", child)).StatusCode);
    }

    [Fact]
    public async Task Postgres_repository_saves_audits_and_hides_a_deleted_parent_or_removed_manager()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"hierarchy-{Guid.NewGuid():N}").Options);
        await Scenario(db);
    }

    [Fact]
    public async Task Works_on_real_postgres_script_136_runs_twice_and_refuses_a_self_link()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            // The script's own columns, not the ones EnsureCreated made from the model
            await Execute(connection, "ALTER TABLE shared.accounts DROP COLUMN parent_account_id; ALTER TABLE shared.contacts DROP COLUMN reports_to_contact_id");
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "136_account_hierarchy.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            var (accountId, contactId) = await Scenario(db);

            foreach (var sql in new[]
            {
                $"UPDATE shared.accounts SET parent_account_id = id WHERE id = '{accountId}'",
                $"UPDATE shared.contacts SET reports_to_contact_id = id WHERE id = '{contactId}'",
            })
                Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, sql))).SqlState);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task<(Guid Account, Guid Contact)> Scenario(PlatformDbContext db)
    {
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), new NoOpOutboundSyncDispatcher());
        var group = await repo.CreateAccountAsync(new Account { Name = "Group Co" }, Actor);
        var child = await repo.CreateAccountAsync(new Account { Name = "Child Co", ParentAccountId = group.Id }, Actor);
        Assert.Equal(group.Id, (await repo.GetAccountsAsync()).Single(a => a.Id == child.Id).ParentAccountId);

        var saved = (await repo.GetAccountsAsync()).Single(a => a.Id == child.Id);
        saved.ParentAccountId = "";
        Assert.Equal("", (await repo.UpdateAccountAsync(saved.Id, saved, Actor))!.ParentAccountId);
        saved.ParentAccountId = group.Id;
        await repo.UpdateAccountAsync(saved.Id, saved, Actor);
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "AccountParentChanged"));

        // Contacts
        var boss = (await repo.CreateContactAsync(new AccountContact { AccountId = group.Id, FullName = "Boss" }, Actor)).Contact!;
        var report = (await repo.CreateContactAsync(new AccountContact { AccountId = group.Id, FullName = "Report", ReportsToContactId = boss.Id }, Actor)).Contact!;
        Assert.Equal(boss.Id, (await repo.GetContactsAsync()).Single(c => c.Id == report.Id).ReportsToContactId);
        Assert.True(await repo.RemoveContactAsync(boss.Id, null, Actor));
        Assert.Equal("", (await repo.GetContactsAsync()).Single(c => c.Id == report.Id).ReportsToContactId);

        // A deleted parent reads as none
        Assert.True(await repo.DeleteAccountAsync(group.Id, Actor));
        Assert.Equal("", (await repo.GetAccountsAsync()).Single(a => a.Id == child.Id).ParentAccountId);
        return (Guid.Parse(child.Id), Guid.Parse(report.Id));
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
