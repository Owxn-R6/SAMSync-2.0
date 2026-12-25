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
/// Issue #180 on a real PostgreSQL: an activity's contacts give each contact its "last spoke to", only the account's own current
/// contacts can be picked, and removing a contact archives it with an audited reason. Runs where SAMSYNC_TEST_PG names a throwaway
/// server (CI does); without it the test fails and says how to start one.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class StakeholderContactsPostgresTests
{
    private const string Actor = "lead@example.test";
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task Activities_set_last_spoke_to_and_a_removed_contact_is_archived_and_audited()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var (mine, other) = (Guid.NewGuid(), Guid.NewGuid());
            var (champ, dm, elsewhere) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            db.AddRange(new SharedUser { Id = Guid.NewGuid(), FullName = "Lee Lead", Email = Actor },
                new SharedAccount { Id = mine, Name = "Contoso", IsActive = true }, new SharedAccount { Id = other, Name = "Fabrikam", IsActive = true },
                new SharedContact { Id = champ, AccountId = mine, FullName = "Chris Champion", StakeholderRole = "Champion", IsLeadContact = true },
                new SharedContact { Id = dm, AccountId = mine, FullName = "Dana Decider", StakeholderRole = "Decision maker" },
                new SharedContact { Id = elsewhere, AccountId = other, FullName = "Eve Elsewhere" });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            AccountActivity Call(string date, params Guid[] contacts) => new()
            {
                AccountId = mine.ToString(), Type = "Call", Date = date, Summary = "Catch-up", ContactIds = [.. contacts.Select(c => c.ToString()), "not-a-guid"],
            };
            // Another account's contact is dropped
            var first = (await repo.CreateActivityAsync(Call("2026-11-01", champ, dm, elsewhere), Actor))!;
            Assert.Equal(new[] { champ.ToString(), dm.ToString() }.Order(), first.ContactIds.Order());
            var second = (await repo.CreateActivityAsync(Call("2026-12-01", champ), Actor))!;

            db.ChangeTracker.Clear();
            string Spoke(IEnumerable<AccountContact> list, Guid id) => list.Single(c => c.Id == id.ToString()).LastSpokeTo;
            var contacts = await repo.GetContactsAsync();
            Assert.Equal(("2026-12-01", "2026-11-01", ""), (Spoke(contacts, champ), Spoke(contacts, dm), Spoke(contacts, elsewhere)));

            // Saving replaces the list; a deleted activity no longer counts
            second.ContactIds = [dm.ToString()];
            Assert.Equal([dm.ToString()], (await repo.UpdateActivityAsync(second.Id, second, Actor))!.ContactIds);
            Assert.True(await repo.DeleteActivityAsync(first.Id, Actor));
            db.ChangeTracker.Clear();
            contacts = await repo.GetContactsAsync();
            Assert.Equal(("", "2026-12-01"), (Spoke(contacts, champ), Spoke(contacts, dm)));

            Assert.True(await repo.RemoveContactAsync(champ.ToString(), "Left the company", Actor));
            Assert.False(await repo.RemoveContactAsync(champ.ToString(), null, Actor));
            db.ChangeTracker.Clear();
            Assert.DoesNotContain(await repo.GetContactsAsync(), c => c.Id == champ.ToString());
            var removed = await db.Contacts.SingleAsync(c => c.Id == champ);
            Assert.NotNull(removed.ArchivedAt);
            Assert.False(removed.IsLeadContact);
            var audit = await db.AuditLogs.SingleAsync(a => a.Action == "ContactRemoved");
            Assert.Equal(champ, audit.EntityId);
            Assert.Contains("Left the company", audit.DiffJson);
            Assert.Contains("Champion", audit.DiffJson);

            // A removed contact can't be picked on a new activity
            var third = (await repo.CreateActivityAsync(Call("2026-12-02", champ, dm), Actor))!;
            Assert.Equal([dm.ToString()], third.ContactIds);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
