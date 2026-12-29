using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #660: urgent types are listed but can't be saved as switched off.</summary>
public sealed class NotificationTypePreferenceTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Saving_drops_locked_and_unknown_types()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Lead");
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");

        async Task<NotificationPreferencesDto> Save(object body)
        {
            var response = await client.PutAsJsonAsync("/api/notifications/preferences", body);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<NotificationPreferencesDto>())!;
        }

        var saved = await Save(new { mutedTypes = new[] { "samsync.renewal.expired", "samsync.escalation.lead", "made.up" } });
        Assert.Equal(["samsync.renewal.expired"], saved.MutedTypes!);
        Assert.Contains(saved.Types!, t => t.Key == "samsync.escalation.lead" && t.Locked);
    }

    [Fact]
    public async Task A_save_without_the_list_keeps_what_was_saved()
    {
        await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"muted-{Guid.NewGuid():N}").Options);
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);
        var user = Guid.NewGuid();

        await repo.UpdateNotificationPreferencesAsync(user, new(MutedTypes: ["samsync.renewal.expired"]));
        await repo.UpdateNotificationPreferencesAsync(user, new(InApp: false));

        Assert.Equal(["samsync.renewal.expired"], (await repo.GetNotificationPreferencesAsync(user)).MutedTypes!);
    }
}
