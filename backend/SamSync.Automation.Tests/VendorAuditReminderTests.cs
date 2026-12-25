using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #555: the built-in "Vendor Audit Milestone Reminders" rule. Off to start with; once per due date, to SAM Support else the Leads.</summary>
public sealed class VendorAuditReminderTests
{
    [Fact]
    public async Task Reminds_sam_support_once_per_overdue_key_date_of_an_open_audit()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        var rule = await db.AutomationRules.SingleAsync(r => r.JobKey == VendorAuditReminders.JobKey);
        Assert.False(rule.IsEnabled);
        Assert.Equal("0 7 * * *", rule.ScheduleCron);
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var support = new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Support", Email = "sam@example.test", AppRole = "Support", IsActive = true };
        var (contoso, fabrikam, retired) = (new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" }, new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" },
            new SharedAccount { Id = Guid.NewGuid(), Name = "Gone Ltd", RetiredAt = DateTimeOffset.UtcNow });
        SamVendorAudit Audit(SharedAccount a, string status = "DataCollection", bool deleted = false)
            => new() { Id = Guid.NewGuid(), AccountId = a.Id, Publisher = "Oracle", NoticeDate = today.AddMonths(-1), Status = status, ArchivedAt = deleted ? DateTimeOffset.UtcNow : null };
        var (open, noOwner, closed, gone, onRetired) = (Audit(contoso), Audit(fabrikam), Audit(contoso, "Closed"), Audit(contoso, deleted: true), Audit(retired));
        SamVendorAuditMilestone M(SamVendorAudit v, string title, int days, bool done = false)
            => new() { Id = Guid.NewGuid(), AuditId = v.Id, Title = title, DueDate = today.AddDays(days), DoneOn = done ? today : null };
        var late = M(open, "Data returned", -1);
        db.AddRange(support, contoso, fabrikam, retired, open, noOwner, closed, gone, onRetired,
            new SamAccountProfile { AccountId = contoso.Id, SamSupportUserId = support.Id },
            late, M(open, "Due today", 0), M(open, "Done already", -5, done: true), M(noOwner, "Scripts run", -3),
            M(closed, "Closed audit", -3), M(gone, "Deleted audit", -3), M(onRetired, "Retired customer", -3));
        await db.SaveChangesAsync();

        await worker.RunJobAsync(VendorAuditReminders.JobKey, "Manual", CancellationToken.None);
        var sent = await db.OutboxEvents.Where(e => e.EventType == "samsync.vendor_audit.milestone_overdue").Select(e => e.PayloadJson).ToListAsync();
        Assert.Equal(2, sent.Count);
        Assert.All(sent, p => Assert.Contains("\"channels\":[\"in_app\"]", p));
        Assert.Contains(sent, p => p.Contains("Data returned") && p.Contains($"\"recipientUserId\":\"{support.Id}\"") && p.Contains($"/accounts/{contoso.Id}?tab=plan"));
        Assert.Contains(sent, p => p.Contains("Scripts run") && p.Contains("\"recipientUserId\":null") && p.Contains("\"recipientRoles\":[\"Lead\"]"));

        // Once per due date, until it moves
        await worker.RunJobAsync(VendorAuditReminders.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(2, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.vendor_audit.milestone_overdue"));
        (await db.VendorAuditMilestones.SingleAsync(m => m.Id == late.Id)).DueDate = today.AddDays(-2);
        await db.SaveChangesAsync();
        await worker.RunJobAsync(VendorAuditReminders.JobKey, "Manual", CancellationToken.None);
        Assert.Equal(3, await db.OutboxEvents.CountAsync(e => e.EventType == "samsync.vendor_audit.milestone_overdue"));
    }
}
