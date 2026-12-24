using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #150: quiet cases and HOT customers go to the owner, then the Leads, once per quiet spell.</summary>
public sealed class EscalationTests
{
    [Fact]
    public void Thresholds_default_to_14_14_7_and_ignore_nonsense()
    {
        Assert.Equal(new EscalationThresholds(14, 14, 7), EscalationThresholds.Parse(null));
        Assert.Equal(new EscalationThresholds(14, 14, 7), EscalationThresholds.Parse("{\"caseStaleDays\":0,\"hotNoteDays\":\"x\"}"));
        Assert.Equal(new EscalationThresholds(3, 14, 1), EscalationThresholds.Parse("{\"caseStaleDays\":3,\"escalateAfterDays\":1}"));
    }

    [Fact]
    public async Task Owner_then_leads_once_and_a_new_note_clears_it()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var now = DateTimeOffset.UtcNow;
        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Lee", Email = "sam@example.test", AppRole = "Support" };
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        SharedCase Case(string number, int days) => new()
        {
            Id = Guid.NewGuid(), AccountId = account.Id, CaseNumber = number, AssignedUserId = owner.Id,
            OpenedAt = now.AddDays(-60), ServicenowUpdatedAt = now.AddDays(-days), UpdatedAt = now
        };
        var stale = Case("CS-STALE", 14);
        var closed = Case("CS-CLOSED", 40);
        closed.State = "Closed";
        db.Users.Add(owner);
        db.Accounts.Add(account);
        db.Cases.AddRange(stale, Case("CS-FRESH", 13), closed);
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = account.Id, IsHotCustomer = true, SamSupportUserId = owner.Id, CreatedAt = now.AddDays(-30) });
        await db.SaveChangesAsync();

        // The 13 day case's account has no note and HOT for 30 days: two items
        // A HOT customer's source is saved and matched by rules, so it stays SAMSync; Sync is only how it's shown (EscalationsReport.tsx)
        Assert.Equal("SAMSync", (await Escalations.ReadAsync(db, new EscalationThresholds(), now, CancellationToken.None)).Single(i => i.Kind == "HOT customer").Source);
        Task Run() => worker.RunJobAsync(Escalations.JobKey, "Manual", CancellationToken.None);
        Task<int> Events(string type) => db.OutboxEvents.CountAsync(e => e.EventType == type);

        await Run();
        await Run();
        Assert.Equal(1, await Events("samsync.escalation.owner"));
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == Escalations.OwnerNotified));
        Assert.Equal(0, await Events("samsync.escalation.lead"));

        // Seven days after the owner was told (their notice is moved back rather than the clock forward)
        foreach (var row in await db.AuditLogs.Where(a => a.Action == Escalations.OwnerNotified).ToListAsync()) row.OccurredAt = now.AddDays(-7);
        await db.SaveChangesAsync();
        await Run();
        await Run();
        Assert.Equal(1, await Events("samsync.escalation.lead"));

        // A note on the case is an update: both it and its HOT customer drop off
        db.TimelineNotes.Add(new SharedTimelineNote { Id = Guid.NewGuid(), EntityType = "Case", EntityId = stale.Id, Body = "Spoke to them", CreatedAt = now });
        await db.SaveChangesAsync();
        Assert.Empty(await Escalations.ReadAsync(db, new EscalationThresholds(), now, CancellationToken.None));
    }
}
