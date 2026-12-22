using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #136: renewals have an owner, a next action with a due date, and an outcome.</summary>
public sealed class RenewalWorkbenchTests
{
    private const string Actor = "lead@example.test";

    [Fact]
    public async Task Owner_next_action_and_outcome_are_saved_and_audited()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"renewal-workbench-{Guid.NewGuid():N}").Options);
        var owner = new SharedUser { Id = Guid.NewGuid(), FullName = "Rita Owner", Email = "rita@example.test" };
        db.Users.AddRange(owner, new SharedUser { Id = Guid.NewGuid(), FullName = "Lead", Email = Actor });
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        db.Accounts.Add(account);
        var renewal = new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = account.Id, StartDate = new(2026, 1, 1), EndDate = new(2027, 1, 1) };
        db.AccountRenewals.Add(renewal);
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), null!);

        var before = (await repo.GetRenewalsAsync(null)).Single();
        Assert.Equal(("Open", "", ""), (before.Outcome, before.OwnerUserId, before.NextActionDue));

        before.OwnerUserId = owner.Id.ToString();
        before.NextAction = "Send renewal quote";
        before.NextActionDue = "2026-12-01";
        before.Outcome = "At risk";
        var saved = (await repo.UpdateRenewalAsync(before.Id, before, Actor))!;

        Assert.Equal(("Rita Owner", "At risk"), (saved.OwnerName, saved.Outcome));
        var row = await db.AccountRenewals.AsNoTracking().SingleAsync();
        Assert.Equal((owner.Id, "Send renewal quote", new DateOnly(2026, 12, 1), "At risk"), (row.OwnerUserId!.Value, row.NextAction, row.NextActionDue!.Value, row.Outcome));
        Assert.NotNull(row.OutcomeAt);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "RenewalFollowUpChanged"));

        // Saving again with nothing changed doesn't add another audit entry
        await repo.UpdateRenewalAsync(before.Id, before, Actor);
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "RenewalFollowUpChanged"));
    }

    [Theory]
    [InlineData("Won", "", "Outcome")]
    [InlineData("Open", "01/12/2026", "NextActionDue")]
    public void Bad_outcomes_and_dates_are_refused(string outcome, string due, string field)
    {
        var errors = AccountFieldOptions.ValidateRenewal(new AccountRenewal { Outcome = outcome, NextActionDue = due }, existing: null);
        Assert.True(errors.ContainsKey(field));
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
