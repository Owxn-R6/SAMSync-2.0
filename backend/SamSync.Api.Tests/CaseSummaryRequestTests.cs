using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #141: asking for an AI summary, and the summary on each case.</summary>
public sealed class CaseSummaryRequestTests
{
    private const string Actor = "analyst@example.test";

    [Fact]
    public async Task Refresh_is_refused_when_off_queued_when_on_and_limited_per_case()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"case-summary-request-{Guid.NewGuid():N}").Options);
        var sn = new SharedCase { Id = Guid.NewGuid(), CaseSource = "ServiceNow", ServicenowCaseId = "sn-1", ServicenowUpdatedAt = DateTimeOffset.UtcNow.AddHours(-1) };
        var flexera = new SharedCase { Id = Guid.NewGuid(), CaseSource = "Flexera", IsVendorCase = true };
        db.Cases.AddRange(sn, flexera);
        db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Analyst", Email = Actor });
        var mode = new SharedAppSetting { Key = AiSummaries.ModeKey, Value = "off" };
        db.AppSettings.Add(mode);
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        Assert.Equal(409, (await repo.RequestCaseSummaryAsync(sn.Id.ToString(), Actor)).StatusCode);

        mode.Value = "manual";
        await db.SaveChangesAsync();
        Assert.Equal(400, (await repo.RequestCaseSummaryAsync(flexera.Id.ToString(), Actor)).StatusCode);
        Assert.Equal(404, (await repo.RequestCaseSummaryAsync(Guid.NewGuid().ToString(), Actor)).StatusCode);
        Assert.Equal(202, (await repo.RequestCaseSummaryAsync(sn.Id.ToString(), Actor)).StatusCode);
        Assert.Equal(429, (await repo.RequestCaseSummaryAsync(sn.Id.ToString(), Actor)).StatusCode);

        var ai = (await repo.GetCasesAsync()).Single(c => c.Id == sn.Id.ToString()).AiSummary!;
        Assert.True(ai.Queued);
        Assert.Null(ai.Summary);
        Assert.Null((await repo.GetCasesAsync()).Single(c => c.Id == flexera.Id.ToString()).AiSummary);

        // Once summarised, a later ServiceNow update marks it out of date
        var row = await db.CaseSummaries.SingleAsync();
        row.Status = "Ready";
        row.AttemptedAt = row.GeneratedAt = DateTimeOffset.UtcNow.AddHours(-2);
        row.RequestedAt = row.AttemptedAt.Value.AddMinutes(-1);
        row.SummaryJson = """{"what_has_been_done":[],"next_actions":[{"action":"Chase","priority":"High"}],"waiting_on":"Us","risk":{"level":"Low","reason":"r"},"key_facts":[]}""";
        await db.SaveChangesAsync();
        ai = (await repo.GetCasesAsync()).Single(c => c.Id == sn.Id.ToString()).AiSummary!;
        Assert.Equal(("Ready", true, false), (ai.Status, ai.Stale, ai.Queued));
        Assert.Equal("Chase", ai.Summary!.Value.GetProperty("next_actions")[0].GetProperty("action").GetString());
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
