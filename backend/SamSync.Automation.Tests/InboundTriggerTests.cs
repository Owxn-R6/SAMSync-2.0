using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #292: the "API call comes in" trigger.</summary>
public sealed class InboundTriggerTests
{
    private const string Conditions = """{"sample":{"customerName":"Contoso","seats":1},"filter":{"field":"payload.seats","operator":"gt","value":10}}""";
    private const string Actions = """[{"type":"notify","title":"Order from {{payload.customerName}}","message":"{{ payload.seats }} seats {{payload.nothing}}"}]""";

    [Fact]
    public async Task Secret_shape_rate_and_conditions_are_enforced_and_fields_fill_the_notification()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await using var secrets = new InboundDbContext(new DbContextOptionsBuilder<InboundDbContext>().UseInMemoryDatabase($"inbound-{Guid.NewGuid():N}").Options);
        var bus = new PostgresOutboxMessageBus(db);
        var limiter = new InboundRuleLimiter();
        var rule = new PlatformAutomationRule
        {
            Id = Guid.NewGuid(), Name = "Orders", JobKey = "custom.rule", TriggerType = "Api",
            ConditionsJson = Conditions, ActionsJson = Actions, IsEnabled = false
        };
        db.AutomationRules.Add(rule);
        await db.SaveChangesAsync();

        var old = await InboundTrigger.NewSecretAsync(secrets, rule.Id, default);
        var secret = await InboundTrigger.NewSecretAsync(secrets, rule.Id, default);
        Assert.DoesNotContain(secret, (await secrets.Secrets.SingleAsync()).SecretHash);

        async Task<int> Call(string? key, string payload, Guid? id = null)
            => (await InboundTrigger.ReceiveAsync(db, secrets, bus, limiter, id ?? rule.Id, new InboundCall(key, payload), default)).Status;

        const string good = """{"customerName":"Fabrikam","seats":25,"note":"extra"}""";
        Assert.Equal(401, await Call(old, good));
        Assert.Equal(401, await Call(null, good));
        Assert.Equal(401, await Call(secret, good, Guid.NewGuid()));
        Assert.Equal(409, await Call(secret, good));
        rule.IsEnabled = true;
        await db.SaveChangesAsync();
        Assert.Equal(400, await Call(secret, "[1]"));
        Assert.Equal(400, await Call(secret, "not json"));
        Assert.Equal(422, await Call(secret, """{"customerName":"Fabrikam"}"""));
        Assert.Equal(422, await Call(secret, """{"customerName":"Fabrikam","seats":"25"}"""));
        Assert.Equal(413, await Call(secret, new string(' ', InboundPayload.MaxBytes + 1)));
        Assert.Equal(0, await db.OutboxEvents.CountAsync());

        Assert.Equal(202, await Call(secret, """{"customerName":"Small","seats":2}"""));
        Assert.Equal(0, await db.OutboxEvents.CountAsync());

        Assert.Equal(202, await Call(secret, good));
        var sent = (await db.OutboxEvents.SingleAsync()).PayloadJson;
        Assert.Contains("Order from Fabrikam", sent);
        Assert.Contains("25 seats", sent);
        var runs = await db.AutomationJobRuns.Where(r => r.RuleId == rule.Id).ToListAsync();
        Assert.Equal(2, runs.Count);
        Assert.DoesNotContain(runs, r => r.SummaryJson.Contains("Fabrikam"));

        for (var i = 0; i < InboundRuleLimiter.PerMinute; i++) await Call(secret, "[]");
        Assert.Equal(429, await Call(secret, good));
    }

    [Fact]
    public async Task Test_run_uses_the_sample_and_changes_nothing()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var rule = new PlatformAutomationRule
        {
            Name = "Orders", TriggerType = "Api", ActionsJson = Actions,
            ConditionsJson = """{"sample":{"customerName":"Contoso","seats":50}}"""
        };

        var step = Assert.Single(await RulePreview.RunAsync(db, rule, default));
        Assert.Contains("Order from Contoso", step.Summary);
        Assert.False(db.ChangeTracker.HasChanges());

        Assert.Null(RuleValidation.Validate("r", Conditions, Actions, null, isInbound: true));
        Assert.NotNull(RuleValidation.Validate("r", "{}", """[{"type":"mark_expired_renewals"}]""", null, isInbound: true));
        Assert.NotNull(RuleValidation.Validate("r", """{"filter":{"field":"payload.seats","operator":"gt","value":1}}""", Actions, null, isInbound: true));
        Assert.NotNull(RuleValidation.Validate("r", Conditions, Actions, null));
    }
}
