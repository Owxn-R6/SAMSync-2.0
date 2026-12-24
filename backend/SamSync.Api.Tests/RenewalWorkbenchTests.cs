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

    [Theory]
    [InlineData("Maybe", "", "", "Answer")]
    [InlineData("", "1 December", "", "ToldOn")]
    [InlineData("", "", "11111111-1111-1111-1111-111111111111", "ServiceId")]
    public void Bad_answers_and_services_are_refused(string answer, string told, string service, string field)
    {
        var errors = AccountFieldOptions.ValidateRenewal(new AccountRenewal { Answer = answer, ToldOn = told, ServiceId = service }, existing: null, services: ["22222222-2222-2222-2222-222222222222"]);
        Assert.True(errors.ContainsKey(field));
    }

    // ORBIT records these three as well, so an edit that doesn't know about them must not wipe them
    [Fact]
    public async Task What_they_bought_and_answered_is_saved_and_an_edit_that_leaves_it_out_keeps_it()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"renewal-workbench-{Guid.NewGuid():N}").Options);
        var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Lead", Email = Actor };
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var service = new SamService { Id = Guid.NewGuid(), Name = "Made-up service", NoticeAmount = 60, NoticeUnit = "days" };
        db.AddRange(lead, account, service, new SharedAccountRenewal { Id = Guid.NewGuid(), AccountId = account.Id, StartDate = new(2027, 1, 1), EndDate = new(2027, 12, 31) });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), null!);

        var renewal = (await repo.GetRenewalsAsync(null)).Single();
        Assert.Equal(("", "", "", ""), (renewal.ServiceId, renewal.ToldOn, renewal.Answer, renewal.DecideBy));
        (renewal.ServiceId, renewal.ToldOn, renewal.Answer) = (service.Id.ToString(), "2027-09-01", "Staying");
        var saved = (await repo.UpdateRenewalAsync(renewal.Id, renewal, Actor))!;
        Assert.Equal("2027-11-01", saved.DecideBy);
        var row = await db.AccountRenewals.AsNoTracking().SingleAsync();
        Assert.Equal((service.Id, new DateOnly(2027, 9, 1), lead.Id, "Staying"), (row.ServiceId!.Value, row.ToldOn!.Value, row.ToldByUserId!.Value, row.Answer));
        Assert.NotNull(row.AnsweredOn);

        var older = new AccountRenewal { StartDate = "2027-01-01", EndDate = "2027-12-31", Outcome = "Open" };
        older.KeepOmittedProducts((await repo.GetRenewalsAsync(null)).Single());
        await repo.UpdateRenewalAsync(renewal.Id, older, Actor);
        row = await db.AccountRenewals.AsNoTracking().SingleAsync();
        Assert.Equal((service.Id, "Staying"), (row.ServiceId!.Value, row.Answer));

        older.Answer = "";
        await repo.UpdateRenewalAsync(renewal.Id, older, Actor);
        row = await db.AccountRenewals.AsNoTracking().SingleAsync();
        Assert.Equal((null, null), (row.Answer, row.AnsweredOn));
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
