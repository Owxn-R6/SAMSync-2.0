using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Raw connector records are for Admins only, and notification reads are only ever the signed-in person's.</summary>
public sealed class AdversarialDataAccessTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData(Roles.Lead)]
    [InlineData(Roles.Consultant)]
    [InlineData(Roles.Support)]
    [InlineData(Roles.Cjt)]
    [InlineData(Roles.ReadOnly)]
    public async Task Raw_connector_records_are_refused_to_everyone_but_admins(string role)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        var res = await client.GetAsync("/api/connector-data");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Admins_can_read_raw_connector_records()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", Roles.Admin);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/connector-data")).StatusCode);
    }

    [Fact]
    public async Task Without_a_person_no_notifications_are_read_or_changed()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"notifications-{Guid.NewGuid():N}").Options);
        var someone = Guid.NewGuid();
        var note = new PlatformNotification { Id = Guid.NewGuid(), RecipientUserId = someone, Title = "t", Message = "m" };
        db.Notifications.Add(note);
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null!);

        Assert.Empty(await repo.GetNotificationsAsync(null));
        Assert.Equal(0, (await repo.GetNotificationSummaryAsync(null)).TotalCount);
        Assert.False(await repo.MarkNotificationReadAsync(note.Id.ToString(), null));
        Assert.False(await repo.MarkNotificationReadAsync(note.Id.ToString(), Guid.NewGuid()));
        Assert.False((await db.Notifications.AsNoTracking().SingleAsync()).IsRead);

        // The recipient still sees and changes their own
        Assert.Single(await repo.GetNotificationsAsync(someone));
        Assert.True(await repo.MarkNotificationReadAsync(note.Id.ToString(), someone));
    }
}
