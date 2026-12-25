using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #554: the built-in "QBR Pack Ready" rule. Off to start with; once per due date, to the QBR owner else the Leads.</summary>
public sealed class QbrPackTests
{
    [Theory]
    [InlineData(null, 14)]
    [InlineData("{\"daysBefore\":7}", 7)]
    [InlineData("{\"daysBefore\":0}", 14)]
    [InlineData("{\"daysBefore\":61}", 14)]
    [InlineData("not json", 14)]
    public void Days_default_to_fourteen(string? json, int days) => Assert.Equal(days, QbrPacks.Parse(json).DaysBefore);

    [Fact]
    public async Task Tells_the_owner_once_per_due_date_and_logs_an_activity_that_is_not_a_QBR()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var rule = await db.AutomationRules.SingleAsync(r => r.JobKey == QbrPacks.JobKey);
        Assert.False(rule.IsEnabled);
        Assert.Equal("{\"daysBefore\":14}", rule.ConditionsJson);
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Olive Owner", Email = "olive@example.test", AppRole = "Consultant", IsActive = true };
        SharedAccount Account(string name) => new() { Id = Guid.NewGuid(), Name = name };
        var (contoso, fabrikam, later, overdue) = (Account("Contoso"), Account("Fabrikam"), Account("Later Ltd"), Account("Overdue Ltd"));
        db.AddRange(owner, contoso, fabrikam, later, overdue);
        db.AccountPlans.AddRange(
            // Due in about 10 days: told, to the owner
            new SamAccountPlan { AccountId = contoso.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-1).AddDays(10), QbrOwnerUserId = owner.Id },
            // Due in about a week, nobody owns it: the Leads (month lengths move these by a day or three)
            new SamAccountPlan { AccountId = fabrikam.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-1).AddDays(7) },
            // Due in 20 days: not yet
            new SamAccountPlan { AccountId = later.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-1).AddDays(20), QbrOwnerUserId = owner.Id },
            // Already overdue: the reminders rule's job, not a pack
            new SamAccountPlan { AccountId = overdue.Id, QbrCadenceMonths = 1, QbrCadenceSetOn = today.AddMonths(-2), QbrOwnerUserId = owner.Id });
        await db.SaveChangesAsync();

        await worker.RunJobAsync(QbrPacks.JobKey, "Manual", CancellationToken.None);
        var sent = await db.OutboxEvents.Where(e => e.EventType == "samsync.account_plan.qbr_pack_ready").Select(e => e.PayloadJson).ToListAsync();
        Assert.Equal(2, sent.Count);
        Assert.All(sent, p => Assert.Contains("\"channels\":[\"in_app\"]", p));
        Assert.Contains(sent, p => p.Contains("QBR pack ready: Contoso") && p.Contains($"\"recipientUserId\":\"{owner.Id}\"") && p.Contains($"/accounts/{contoso.Id}?tab=plan"));
        Assert.Contains(sent, p => p.Contains("Fabrikam") && p.Contains("\"recipientUserId\":null") && p.Contains("\"recipientRoles\":[\"Lead\"]"));

        var notes = await db.AccountActivities.Where(a => a.Summary.StartsWith("QBR pack ready")).ToListAsync();
        Assert.Equal(new[] { contoso.Id, fabrikam.Id }.Order(), notes.Select(a => a.AccountId).Order());
        Assert.All(notes, a => Assert.Equal("Other", a.ActivityType));
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "QbrPackReady"));
        // The note is not a QBR, so the next one stays where it was
        Assert.Empty(await AccountPlans.LastQbrsAsync(db, [contoso.Id, fabrikam.Id], today, CancellationToken.None));

        // Once per due date
        await worker.RunJobAsync(QbrPacks.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(2, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.account_plan.qbr_pack_ready"));
        Assert.Equal(2, await db.AccountActivities.CountAsync(a => a.Summary.StartsWith("QBR pack ready")));
    }
}
