using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #180: the account's owner hears once when a champion or decision maker is removed, inactive in ServiceNow or quiet.</summary>
public sealed class StakeholderAlertsTests
{
    [Fact]
    public async Task Owner_is_told_once_per_spell_through_the_outbox_and_only_about_champions_and_decision_makers()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var rule = await db.AutomationRules.SingleAsync(r => r.JobKey == StakeholderAlerts.JobKey);
        Assert.Null(RuleValidation.Validate(rule.Name, rule.ConditionsJson, rule.ActionsJson, rule.ScheduleCron));
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);

        var now = DateTimeOffset.UtcNow;
        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Lee", Email = "sam@example.test", AppRole = "Support" };
        var (mine, ownerless) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" });
        db.Users.Add(owner);
        db.Accounts.AddRange(mine, ownerless);
        db.AccountProfiles.AddRange(new SamAccountProfile { AccountId = mine.Id, SamSupportUserId = owner.Id }, new SamAccountProfile { AccountId = ownerless.Id });
        SharedContact Contact(Guid account, string name, string? role, int? quietDays = 1, DateTimeOffset? removed = null, string? sn = null) => new()
        {
            Id = Guid.NewGuid(), AccountId = account, FullName = name, StakeholderRole = role, ServicenowContactId = sn,
            ApplicationLastActiveAt = quietDays is int d ? now.AddDays(-d) : null, ArchivedAt = removed
        };
        var quiet = Contact(mine.Id, "Quinn Quiet", "Champion", quietDays: 120);
        var gone = Contact(mine.Id, "Rae Removed", "Decision maker", removed: now.AddDays(-1));
        var snOff = Contact(mine.Id, "Sid Snow", "Decision maker", sn: "sn-1");
        db.Contacts.AddRange(quiet, gone, snOff,
            Contact(mine.Id, "Active Champion", "Champion"),
            Contact(mine.Id, "No Date Champion", "Champion", quietDays: null),
            Contact(mine.Id, "Quiet User", "User", quietDays: 200),
            Contact(mine.Id, "Long Gone", "Champion", removed: now.AddDays(-90)),
            Contact(ownerless.Id, "Nobody Told", "Champion", quietDays: 200));
        db.ConnectorRecords.Add(new SharedConnectorRecord
        {
            Id = Guid.NewGuid(), PlatformType = "ServiceNow", DatasetKey = "contacts", ExternalId = "sn-1",
            PayloadJson = "{\"sys_id\":\"sn-1\",\"active\":\"false\"}", SourceUpdatedAt = now.AddDays(-2)
        });
        await db.SaveChangesAsync();

        Assert.Equal(3, (await RulePreview.RunAsync(db, rule, CancellationToken.None)).Single().Items.Count);
        await worker.RunJobAsync(StakeholderAlerts.JobKey, "Manual", CancellationToken.None);
        var sent = await db.OutboxEvents.Where(e => e.EventType == "samsync.stakeholder.at_risk").ToListAsync();
        Assert.Equal(3, sent.Count);
        Assert.All(sent, e => Assert.Contains($"\"recipientUserId\":\"{owner.Id}\"", e.PayloadJson));
        Assert.Contains(sent, e => e.PayloadJson.Contains("used the application for 120 days"));
        Assert.Contains(sent, e => e.PayloadJson.Contains("Rae Removed (Decision maker) at Contoso was removed"));
        Assert.Contains(sent, e => e.PayloadJson.Contains("Sid Snow (Decision maker) at Contoso is inactive in ServiceNow"));

        // Nothing new: nothing sent again
        await worker.RunJobAsync(StakeholderAlerts.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(3, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.stakeholder.at_risk"));

        // Active again, then quiet past the limit again: a new spell, so one more alert
        quiet.ApplicationLastActiveAt = now.AddDays(-95);
        db.AuditLogs.Where(a => a.Action == StakeholderAlerts.Sent && a.EntityId == quiet.Id).ToList().ForEach(a => a.OccurredAt = now.AddDays(-100));
        await db.SaveChangesAsync();
        Assert.Single(await StakeholderAlerts.FindAsync(db, now, CancellationToken.None));
        await worker.RunJobAsync(StakeholderAlerts.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(4, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.stakeholder.at_risk"));
    }
}
