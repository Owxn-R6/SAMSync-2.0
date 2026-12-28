using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;
using static SamSync.Automation.Tests.OrbitContextPostgresTests;

namespace SamSync.Automation.Tests;

/// <summary>Issue #579: with a context per schema set, an outbox event and the change it is about (#28, #203) must still be one transaction.</summary>
public sealed class OutboxTransactionPostgresTests
{
    [Fact]
    public async Task Outbox_and_domain_writes_commit_or_roll_back_together()
    {
        await WithDatabaseAsync(async connection =>
        {
            await using var provider = new ServiceCollection().AddSamSyncPostgres(connection).BuildServiceProvider();
            await Execute(connection, "ALTER TABLE platform.outbox_events ADD CONSTRAINT no_bad_events CHECK (event_type <> 'Bad')");

            Task Save(string eventType) => Run(async (db, bus) =>
            {
                db.LookupCatalog.Add(new SamLookupItem { Id = Guid.NewGuid(), Category = "c", Code = eventType, DisplayName = eventType });
                await bus.PublishAsync("Test", eventType, new { }); // the bus's own SaveChanges carries the domain row
            });
            async Task Run(Func<SamSyncDbContext, IMessageBus, Task> work)
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
                var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>(); // what a shared library is given
                Assert.Same(db, platform);
                await work(db, new PostgresOutboxMessageBus(platform));
            }

            await Assert.ThrowsAsync<DbUpdateException>(() => Save("Bad"));
            await Save("Good");

            await using var fresh = Open(connection);
            Assert.Equal("Good", (await fresh.LookupCatalog.SingleAsync()).Code);
            Assert.Equal("Good", (await fresh.OutboxEvents.SingleAsync()).EventType);
        });
    }
}
