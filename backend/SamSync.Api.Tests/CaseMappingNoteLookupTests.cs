using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #34: the case, mapping and note lists look up only the names they show, not whole tables. The same checks run
/// on the in-memory provider and, where SAMSYNC_TEST_PG is set, on real PostgreSQL (where the id lists become = ANY).
/// </summary>
public sealed class CaseMappingNoteLookupTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Lists_show_the_right_names_in_memory()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"lookups-{Guid.NewGuid():N}").Options);
        await CheckLists(db, new NoOpOutboundSyncDispatcher());
    }

    [Fact]
    public async Task Lists_show_the_right_names_and_ServiceNow_requests_stay_unsent_on_postgres()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var (repo, snCase, internalCase) = await CheckLists(db, new PostgresOutboundSyncDispatcher(db));

            db.PlatformConnections.Add(new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuth" });
            await db.SaveChangesAsync();
            await repo.CreateNoteAsync(new TimelineNote { EntityType = "Case", EntityId = snCase.ToString(), Body = "Called them" }, "lead@example.test");
            var raised = await repo.RaiseCaseInServiceNowAsync(internalCase.ToString());

            Assert.Equal(200, raised.StatusCode);
            var jobs = await db.OutboundSyncJobs.AsNoTracking().ToListAsync();
            Assert.Equal(2, jobs.Count);
            Assert.All(jobs, j => Assert.Equal("NotSent", j.Status));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task<(PostgresSamSyncRepository Repo, Guid SnCase, Guid InternalCase)> CheckLists(PlatformDbContext db, IOutboundSyncDispatcher dispatcher)
    {
        var (account, other, lead, author) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var contact = Guid.NewGuid();
        var (snCase, internalCase, orphanCase) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        db.Accounts.AddRange(
            new SharedAccount { Id = account, Name = "Contoso", IsActive = true },
            new SharedAccount { Id = other, Name = "Fabrikam", IsActive = true });
        db.Users.AddRange(
            new SharedUser { Id = lead, FullName = "Lee Lead", Email = "lead@example.test", AppRole = "Lead" },
            new SharedUser { Id = author, FullName = "Ana Author", Email = "author@example.test", AppRole = "Consultant" });
        db.Contacts.Add(new SharedContact { Id = contact, AccountId = account, FullName = "Cam Contact" });
        db.Cases.AddRange(
            new SharedCase
            {
                Id = snCase, CaseNumber = "CS1", CaseSource = "ServiceNow", ServicenowCaseId = "sn-1", IsActive = true, State = "Open",
                AccountId = account, ContactId = contact, AssignedUserId = lead, OpenedAt = DateTimeOffset.UtcNow.AddDays(-2),
            },
            new SharedCase
            {
                Id = internalCase, CaseNumber = "CS2", CaseSource = CaseRules.Internal, IsActive = true, State = "Open",
                AccountId = account, ServicenowAssignedToName = "Someone In ServiceNow", OpenedAt = DateTimeOffset.UtcNow.AddDays(-1),
            },
            // Points at rows that don't exist: the names come back blank, not an error
            new SharedCase { Id = orphanCase, CaseNumber = "CS3", IsActive = true, State = "Open", AccountId = Guid.NewGuid(), ContactId = Guid.NewGuid(), OpenedAt = DateTimeOffset.UtcNow });
        db.CaseSummaries.Add(new SharedCaseSummary { CaseId = snCase, Status = "Ready", SummaryJson = """{"text":"ok"}""", GeneratedAt = DateTimeOffset.UtcNow });
        db.AccountIdentifiers.AddRange(
            new SharedAccountIdentifier { Id = Guid.NewGuid(), AccountId = account, IdentifierType = "servicenow_account_id", IdentifierValue = "sys-a", ExternalName = "Contoso SN", MappingStatus = "Mapped" },
            new SharedAccountIdentifier { Id = Guid.NewGuid(), IdentifierType = "servicenow_account_id", IdentifierValue = "sys-b", MappingStatus = "Pending" });
        db.TimelineNotes.AddRange(
            new SharedTimelineNote { Id = Guid.NewGuid(), EntityType = "Account", EntityId = account, AuthorUserId = author, Body = "by Ana", CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-1) },
            new SharedTimelineNote { Id = Guid.NewGuid(), EntityType = "Account", EntityId = account, AuthorUserId = Guid.NewGuid(), Body = "gone author" });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new NoOpMessageBus(), dispatcher);

        var cases = (await repo.GetCasesAsync()).ToDictionary(c => c.CaseNumber);
        Assert.Equal(("Contoso", "Cam Contact", "Lee Lead"), (cases["CS1"].AccountName, cases["CS1"].ContactName, cases["CS1"].AssignedUser));
        Assert.Equal("Ready", cases["CS1"].AiSummary?.Status);
        Assert.Equal(("Contoso", "", "Someone In ServiceNow"), (cases["CS2"].AccountName, cases["CS2"].ContactName, cases["CS2"].AssignedUser));
        Assert.Null(cases["CS2"].AiSummary);
        Assert.Equal(("", ""), (cases["CS3"].AccountName, cases["CS3"].ContactName));

        var mappings = (await repo.GetMappingsAsync()).ToDictionary(m => m.ServiceNowId);
        Assert.Equal("Contoso", mappings["sys-a"].MappedAccountName);
        Assert.Null(mappings["sys-b"].MappedAccountName);

        var notes = (await repo.GetNotesAsync("Account", [account.ToString()])).ToDictionary(n => n.Body);
        Assert.Equal(("Ana Author", "Consultant"), (notes["by Ana"].AuthorName, notes["by Ana"].AuthorRole));
        Assert.Equal(("SAMSync User", "ReadOnly"), (notes["gone author"].AuthorName, notes["gone author"].AuthorRole));
        // Issue #181: several records at once, and an id that isn't a record id matches nothing
        Assert.Equal(2, (await repo.GetNotesAsync(null, [account.ToString(), Guid.NewGuid().ToString()])).Count);
        Assert.Empty(await repo.GetNotesAsync("Account", ["not-a-record-id"]));
        return (repo, snCase, internalCase);
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class NoOpMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
