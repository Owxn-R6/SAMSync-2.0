using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Tests;

public sealed class NoteTimeTests
{
    [Fact]
    public async Task Saved_note_times_carry_the_utc_zone()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"note-time-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        var created = await repo.CreateNoteAsync(
            new TimelineNote { EntityType = "Account", EntityId = Guid.NewGuid().ToString(), Body = "Hi" },
            "nobody@example.test");
        var listed = Assert.Single(await repo.GetNotesAsync(null, null));

        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", created.CreatedAt);
        Assert.Equal(created.CreatedAt, listed.CreatedAt);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
