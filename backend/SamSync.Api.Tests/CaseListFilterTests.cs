using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #181: GET /api/cases can leave out long-closed cases and narrow to one customer.</summary>
public sealed class CaseListFilterTests
{
    [Fact]
    public async Task Keeps_open_and_recently_closed_cases_and_filters_by_account()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"case-list-filter-{Guid.NewGuid():N}").Options);
        var account = Guid.NewGuid();
        var longAgo = DateTimeOffset.UtcNow.AddDays(-400);
        SharedCase Case(string number, bool active, DateTimeOffset? closed = null, DateTimeOffset? resolved = null, Guid? owner = null)
            => new() { Id = Guid.NewGuid(), CaseNumber = number, IsActive = active, ClosedAt = closed, ResolvedAt = resolved, UpdatedAt = longAgo, AccountId = owner };
        db.Cases.AddRange(
            Case("open-old", true, owner: account),
            Case("closed-recent", false, closed: DateTimeOffset.UtcNow.AddDays(-10)),
            Case("resolved-recent", false, resolved: DateTimeOffset.UtcNow.AddDays(-10)),
            Case("closed-old", false, closed: longAgo, owner: account),
            Case("no-dates-old", false));
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());
        async Task<string[]> Numbers(int? days, string? accountId)
            => (await repo.GetCasesAsync(days, accountId)).Select(c => c.CaseNumber).Order().ToArray();

        Assert.Equal(["closed-old", "closed-recent", "no-dates-old", "open-old", "resolved-recent"], await Numbers(null, null));
        Assert.Equal(["closed-recent", "open-old", "resolved-recent"], await Numbers(90, null));
        Assert.Equal(["closed-old", "open-old"], await Numbers(null, account.ToString()));
        Assert.Empty(await Numbers(null, "not-an-id"));
    }

    [Fact]
    public async Task Endpoint_takes_the_query_parameters_and_refuses_a_silly_number_of_days()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var client = factory.CreateClient();
        var all = (await client.GetFromJsonAsync<JsonArray>("/api/cases"))!;
        var accountId = (string)all[0]!["accountId"]!;

        var one = (await client.GetFromJsonAsync<JsonArray>($"/api/cases?accountId={accountId}"))!;
        Assert.NotEmpty(one);
        Assert.All(one, c => Assert.Equal(accountId, (string)c!["accountId"]!));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/cases?closedSinceDays=999999999")).StatusCode);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
