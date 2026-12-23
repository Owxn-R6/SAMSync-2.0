using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

// Issue #34 group D: admin broadcasts now pick recipients in the query. Runs on the in-memory provider and,
// where SAMSYNC_TEST_PG is set, on real Postgres so the role/id filters are checked as SQL too.
public sealed class AdminRepositoryAreaTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Dispatch_and_notifications_in_memory()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"admin-area-{Guid.NewGuid():N}").Options;
        await using var db = new PlatformDbContext(options);
        await RunScenario(db);
    }

    [Fact]
    public async Task Dispatch_and_notifications_on_real_postgres()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options;
            await using var db = new PlatformDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await RunScenario(db);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task RunScenario(PlatformDbContext db)
    {
        SharedUser User(string role, bool active = true, bool archived = false) => new()
        {
            Id = Guid.NewGuid(), FullName = $"{role} user", Email = $"{Guid.NewGuid():N}@example.test", AppRole = role,
            IsActive = active, ArchivedAt = archived ? DateTimeOffset.UtcNow : null,
        };
        var admin = User("Admin");
        var lead = User("Lead");
        var consultant = User("Consultant");
        var inactiveLead = User("Lead", active: false);
        var archivedLead = User("Lead", archived: true);
        db.Users.AddRange(admin, lead, consultant, inactiveLead, archivedLead);
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

        AdminNotificationDispatch Send(string audience, IReadOnlyList<Guid>? ids = null, IReadOnlyList<string>? roles = null) =>
            new(audience, ids, roles, "Title", "Message", null, "admin@example.test");

        Assert.Equal(3, await repo.DispatchDirectNotificationsAsync(Send("ALL")));
        // Case-insensitive roles, duplicate ids counted once, inactive and archived users skipped.
        Assert.Equal(1, await repo.DispatchDirectNotificationsAsync(Send("roles", roles: ["lead", "LEAD"])));
        Assert.Equal(2, await repo.DispatchDirectNotificationsAsync(Send("users", ids: [admin.Id, admin.Id, consultant.Id, archivedLead.Id])));
        Assert.Equal(0, await repo.DispatchDirectNotificationsAsync(Send("roles", roles: [])));
        Assert.Equal(0, await repo.DispatchDirectNotificationsAsync(Send("nobody")));

        Assert.Equal(new NotificationSummaryDto(2, 2), await repo.GetNotificationSummaryAsync(lead.Id));
        Assert.Equal(2, await repo.MarkAllNotificationsReadAsync(lead.Id));
        Assert.Equal(new NotificationSummaryDto(0, 2), await repo.GetNotificationSummaryAsync(lead.Id));
        Assert.Equal(2, (await repo.GetNotificationsAsync(admin.Id, unreadOnly: true)).Count);
        Assert.Empty(await db.Notifications.Where(n => n.RecipientUserId == inactiveLead.Id || n.RecipientUserId == archivedLead.Id).ToListAsync());
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
