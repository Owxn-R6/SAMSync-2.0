using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #180: after a silent first run, the account's owner (else the Leads) hears once when a champion or decision maker is removed, inactive in ServiceNow or quiet.</summary>
public sealed class StakeholderAlertsTests
{
    [Fact]
    public async Task First_run_is_a_baseline_then_the_owner_or_else_the_leads_hear_once_per_spell_about_champions_and_decision_makers()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var rule = await db.AutomationRules.SingleAsync(r => r.JobKey == StakeholderAlerts.JobKey);
        Assert.Null(RuleValidation.Validate(rule.Name, rule.ConditionsJson, rule.ActionsJson, rule.ScheduleCron));
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);

        var now = DateTimeOffset.UtcNow;
        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Lee", Email = "sam@example.test", AppRole = "Support" };
        var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Lee Lead", Email = "lee@example.test", AppRole = "Lead" };
        var (mine, ownerless) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" });
        db.Users.AddRange(owner, lead);
        db.Accounts.AddRange(mine, ownerless);
        db.AccountProfiles.AddRange(new SamAccountProfile { AccountId = mine.Id, SamSupportUserId = owner.Id }, new SamAccountProfile { AccountId = ownerless.Id });
        SharedContact Contact(Guid account, string name, string? role, int? quietDays = 1, DateTimeOffset? removed = null, string? sn = null) => new()
        {
            Id = Guid.NewGuid(), AccountId = account, FullName = name, StakeholderRole = role, ServicenowContactId = sn,
            // Noon, so the count of London days is exact across the clock change
            ApplicationLastActiveAt = quietDays is int d ? new DateTimeOffset(LondonClock.Today().AddDays(-d).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero) : null, ArchivedAt = removed
        };
        int Sent() => db.OutboxEvents.Count(e => e.EventType == "samsync.stakeholder.at_risk");

        // First run: what is already at risk becomes the baseline, and nobody is alerted
        db.Contacts.Add(Contact(mine.Id, "Already Quiet", "Champion", quietDays: 300));
        await db.SaveChangesAsync();
        await worker.RunJobAsync(StakeholderAlerts.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(0, Sent());
        Assert.Single(db.AuditLogs.Where(a => a.Action == StakeholderAlerts.Baseline));
        Assert.Empty(await StakeholderAlerts.FindAsync(db, now, CancellationToken.None));

        var quiet = Contact(mine.Id, "Quinn Quiet", "Champion", quietDays: 120);
        db.Contacts.AddRange(quiet,
            Contact(mine.Id, "Rae Removed", "Decision maker", removed: now.AddDays(-1)),
            Contact(mine.Id, "Sid Snow", "Decision maker", sn: "sn-1"),
            Contact(mine.Id, "Active Champion", "Champion"),
            Contact(mine.Id, "No Date Champion", "Champion", quietDays: null),
            Contact(mine.Id, "Quiet User", "User", quietDays: 200),
            Contact(mine.Id, "Long Gone", "Champion", removed: now.AddDays(-90)),
            Contact(ownerless.Id, "Olive Ownerless", "Champion", quietDays: 200));
        db.ConnectorRecords.Add(new SharedConnectorRecord
        {
            Id = Guid.NewGuid(), PlatformType = "ServiceNow", DatasetKey = "contacts", ExternalId = "sn-1",
            PayloadJson = "{\"sys_id\":\"sn-1\",\"active\":\"false\"}", SourceUpdatedAt = now.AddDays(-2)
        });
        await db.SaveChangesAsync();

        Assert.Equal(4, (await RulePreview.RunAsync(db, rule, CancellationToken.None)).Single().Items.Count);
        await worker.RunJobAsync(StakeholderAlerts.JobKey, "Manual", CancellationToken.None);
        var sent = await db.OutboxEvents.Where(e => e.EventType == "samsync.stakeholder.at_risk").ToListAsync();
        Assert.Equal(4, sent.Count);
        string To(Guid id) => $"\"recipientUserIds\":[\"{id}\"]";
        Assert.Equal(3, sent.Count(e => e.PayloadJson.Contains(To(owner.Id))));
        Assert.Contains(sent, e => e.PayloadJson.Contains("used the application for 120 days"));
        Assert.Contains(sent, e => e.PayloadJson.Contains("Rae Removed (Decision maker) at Contoso was removed"));
        Assert.Contains(sent, e => e.PayloadJson.Contains("Sid Snow (Decision maker) at Contoso is inactive in ServiceNow"));
        // No owner: the Leads (owner decision, as escalations do)
        Assert.Contains(sent, e => e.PayloadJson.Contains("Olive Ownerless") && e.PayloadJson.Contains(To(lead.Id)));

        // Nothing new: nothing sent again
        await worker.RunJobAsync(StakeholderAlerts.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(4, Sent());

        // Active again, then quiet past the limit again: a new spell, so one more alert
        quiet.ApplicationLastActiveAt = now.AddDays(-95);
        db.AuditLogs.Where(a => a.Action == StakeholderAlerts.Sent && a.EntityId == quiet.Id).ToList().ForEach(a => a.OccurredAt = now.AddDays(-100));
        await db.SaveChangesAsync();
        Assert.Single(await StakeholderAlerts.FindAsync(db, now, CancellationToken.None));
        await worker.RunJobAsync(StakeholderAlerts.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(5, Sent());
    }
}
