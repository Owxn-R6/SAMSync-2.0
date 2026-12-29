using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #292: email and webhook actions go only through Admin console connections; ServiceNow is never sent.</summary>
public sealed class RuleOutsideActionsTests
{
    private const string Secret = "test-signing-secret";
    // Not hex, so it can't turn up by chance inside the audit row's random GUIDs (issue #429: "abc" did, now and then)
    private const string HookPath = "/in/private-hook-path";
    private static readonly Guid HookId = Guid.NewGuid();

    private static async Task SeedAsync(IServiceProvider services, bool emailOn = true)
    {
        var db = services.GetRequiredService<SamSyncDbContext>();
        db.PlatformConnections.AddRange(
            new SharedPlatformConnection
            {
                Id = HookId, PlatformType = OutgoingWebhookConnectorAdapter.Platform, ConnectionName = "Orders system", AuthMode = "BasicApiKey",
                BaseUrl = "https://hooks.example.test", IsEnabled = true, HasCredentials = true
            },
            new SharedPlatformConnection
            {
                Id = Guid.NewGuid(), PlatformType = SmtpConnectorAdapter.Platform, ConnectionName = "Mail", AuthMode = "BasicApiKey",
                BaseUrl = "smtp://mail.example.test:587", TenantOrSiteKey = "rules@example.test", IsEnabled = emailOn
            });
        await db.SaveChangesAsync();
        await services.GetRequiredService<IConnectorSecretStore>().SaveAsync(HookId, null,
            new ConnectorCredentials(ApiKey: "https://hooks.example.test" + HookPath, ClientSecret: Secret), null);
    }

    private static PlatformAutomationRule Rule(string actions) => new() { Id = Guid.NewGuid(), Name = "Rule", ActionsJson = actions };

    [Fact]
    public async Task Webhook_call_is_signed_audited_and_carries_no_secret()
    {
        HttpRequestMessage? sent = null;
        string? body = null;
        await using var factory = new AutomationTestHostFactory(req =>
        {
            sent = req;
            body = req.Content!.ReadAsStringAsync().Result;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });
        using var scope = factory.Services.CreateScope();
        await SeedAsync(scope.ServiceProvider);
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var rule = Rule($$"""[{"type":"call_webhook","connectionId":"{{HookId}}","message":"New order"}]""");

        await ScheduledAutomationWorker.ExecuteCustomActionsAsync(rule, Guid.NewGuid(), db, scope.ServiceProvider.GetRequiredService<IMessageBus>(),
            CancellationToken.None, new RuleSubject("Case", Guid.NewGuid()), scope.ServiceProvider);

        Assert.Equal("https://hooks.example.test" + HookPath, sent!.RequestUri!.ToString());
        var timestamp = sent.Headers.GetValues("X-SAMSync-Timestamp").Single();
        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes($"{timestamp}.{body}")));
        Assert.Equal($"sha256={expected}", sent.Headers.GetValues("X-SAMSync-Signature").Single());
        Assert.Contains("New order", body);
        Assert.DoesNotContain(Secret, body);

        var audit = await db.AuditLogs.SingleAsync();
        Assert.Equal(("RuleWebhookCalled", "automation", (Guid?)HookId), (audit.Action, audit.SourceApp, audit.EntityId));
        Assert.DoesNotContain(HookPath, audit.DiffJson);
    }

    [Fact]
    public async Task A_failed_or_redirected_call_fails_the_run()
    {
        await using var factory = new AutomationTestHostFactory(_ =>
            new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://elsewhere.example.test/") } });
        using var scope = factory.Services.CreateScope();
        await SeedAsync(scope.ServiceProvider);
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var rule = Rule($$"""[{"type":"call_webhook","connectionId":"{{HookId}}"}]""");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ScheduledAutomationWorker.ExecuteCustomActionsAsync(
            rule, Guid.NewGuid(), db, scope.ServiceProvider.GetRequiredService<IMessageBus>(), CancellationToken.None, null, scope.ServiceProvider));
        Assert.Equal("The webhook 'Orders system' answered HTTP 302.", ex.Message);
        Assert.Contains("302", (await db.AuditLogs.SingleAsync()).DiffJson);
    }

    [Fact]
    public async Task A_webhook_to_ServiceNow_is_refused_and_logged_and_no_request_is_made()
    {
        var calls = 0;
        await using var factory = new AutomationTestHostFactory(_ => { calls++; return new HttpResponseMessage(HttpStatusCode.NoContent); });
        using var scope = factory.Services.CreateScope();
        await SeedAsync(scope.ServiceProvider);
        await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>().SaveAsync(HookId, null,
            new ConnectorCredentials(ApiKey: "https://acme.service-now.com/api/x", ClientSecret: Secret), null);
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var rule = Rule($$"""[{"type":"call_webhook","connectionId":"{{HookId}}"}]""");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => ScheduledAutomationWorker.ExecuteCustomActionsAsync(
            rule, Guid.NewGuid(), db, scope.ServiceProvider.GetRequiredService<IMessageBus>(), CancellationToken.None, null, scope.ServiceProvider));

        Assert.Contains(ServiceNowHosts.Refused, ex.Message);
        Assert.Contains(ServiceNowHosts.Refused, (await db.AuditLogs.SingleAsync()).DiffJson);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Email_goes_to_the_notification_engine_only_with_a_switched_on_email_connection()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        await SeedAsync(scope.ServiceProvider);
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        var rule = Rule("""[{"type":"send_email","roles":["Lead"],"title":"Renewal due","message":"Please call"}]""");

        var preview = Assert.Single(await RulePreview.RunAsync(db, rule, CancellationToken.None));
        Assert.Equal("Would email Lead: Renewal due", preview.Summary);
        Assert.Equal(0, await db.OutboxEvents.CountAsync());

        var (_, notified) = await ScheduledAutomationWorker.ExecuteCustomActionsAsync(rule, Guid.NewGuid(), db, bus, CancellationToken.None, null, scope.ServiceProvider);
        Assert.True(notified);
        var payload = (await db.OutboxEvents.SingleAsync()).PayloadJson;
        Assert.Contains("\"email\"", payload);
        Assert.Contains("Lead", payload);
        Assert.Equal("RuleEmailQueued", (await db.AuditLogs.SingleAsync()).Action);

        foreach (var c in db.PlatformConnections.Where(c => c.PlatformType == SmtpConnectorAdapter.Platform)) c.IsEnabled = false;
        await db.SaveChangesAsync();
        Assert.StartsWith("Would skip the email", Assert.Single(await RulePreview.RunAsync(db, rule, CancellationToken.None)).Summary);
    }

    [Theory]
    [InlineData("""[{"type":"servicenow_case","title":"Look"}]""", false)]
    [InlineData("""[{"type":"servicenow_case"}]""", true)]
    [InlineData("""[{"type":"servicenow_case","title":"Look","priority":"High"}]""", true)]
    [InlineData("""[{"type":"call_webhook"}]""", false)]
    [InlineData("""[{"type":"send_email","audience":"owner"}]""", false)]
    public void Validation_refuses_incomplete_outside_actions(string actions, bool hasRecord)
        => Assert.NotNull(RuleValidation.Validate("Rule", "{}", actions, null, hasRecord: hasRecord));

    // A ServiceNow case needs the record's customer, so only an app event rule has it (#292); it only ever goes on the not sent list (#21)
    [Fact]
    public async Task A_servicenow_case_is_allowed_on_an_event_rule_and_its_dry_run_says_nothing_is_sent()
    {
        const string Actions = """[{"type":"servicenow_case","title":"Look","priority":"P2"}]""";
        Assert.Null(RuleValidation.Validate("Rule", "{}", Actions, null, eventType: "case.created"));
        Assert.NotNull(RuleValidation.Validate("Rule", """{"sample":{"a":1}}""", Actions, null, isInbound: true));

        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var preview = Assert.Single(await RulePreview.RunAsync(db, new PlatformAutomationRule { Id = Guid.NewGuid(), Name = "Rule", ActionsJson = Actions }, CancellationToken.None));
        Assert.Contains("Nothing is sent to ServiceNow", preview.Summary);
        Assert.Equal(0, await db.OutboundSyncJobs.CountAsync());
    }

    [Fact]
    public void An_api_call_rule_may_email_and_call_a_webhook()
        => Assert.Null(RuleValidation.Validate("Rule", """{"sample":{"a":1}}""",
            $$$"""[{"type":"send_email","title":"{{payload.a}}"},{"type":"call_webhook","connectionId":"{{{Guid.NewGuid()}}}"}]""", null, isInbound: true));
}
