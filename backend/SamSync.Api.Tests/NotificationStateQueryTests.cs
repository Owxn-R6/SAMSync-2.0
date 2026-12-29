using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #679: the notification stream asks for the unread count and newest id in one query, on real PostgreSQL.</summary>
public sealed class NotificationStateQueryTests
{
    [Fact]
    public async Task State_is_one_persons_unread_count_and_newest_notification()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            var options = new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options;
            await using var db = new SamSyncDbContext(options);
            await db.Database.EnsureCreatedAsync();

            var (mine, theirs, newest) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            db.Users.AddRange(
                new SharedUser { Id = mine, FullName = "Mine", Email = "mine@example.test" },
                new SharedUser { Id = theirs, FullName = "Theirs", Email = "theirs@example.test" });
            var now = DateTimeOffset.UtcNow;
            PlatformNotification Note(Guid user, int minutesAgo, bool read, Guid? id = null) => new()
            {
                Id = id ?? Guid.NewGuid(), RecipientUserId = user, SourceApp = "SAMSync", EventType = "Test",
                Title = "t", Message = "m", IsRead = read, CreatedAt = now.AddMinutes(-minutesAgo),
            };
            db.Notifications.AddRange(Note(mine, 1, true, newest), Note(mine, 2, false), Note(mine, 3, false), Note(theirs, 0, false));
            await db.SaveChangesAsync();

            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            Assert.Equal((2, newest.ToString()), await repo.GetNotificationStateAsync(mine));
            Assert.Equal((0, (string?)null), await repo.GetNotificationStateAsync(Guid.NewGuid()));
            Assert.Equal((0, (string?)null), await repo.GetNotificationStateAsync(null));
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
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
