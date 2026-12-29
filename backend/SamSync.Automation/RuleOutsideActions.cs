using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

/// <summary>
/// Issue #292: the "Then" actions outside the app, each only through an Admin console connection and audited.
/// Email goes out through the notification engine and its email connection; a webhook is called through its connection.
/// ServiceNow actions are refused by validation and never reach here: sending to ServiceNow stays off (#21).
/// </summary>
public static class RuleOutsideActions
{
    public static async Task<(string Summary, bool Notified)> RunAsync(
        SamSyncDbContext db, IMessageBus bus, IServiceProvider? services, PlatformAutomationRule rule, Guid runId,
        JsonElement action, RuleSubject? subject, bool dryRun, CancellationToken ct)
    {
        var type = Text(action, "type")?.ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        void Audit(string what, Guid connectionId, object detail) => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(), SourceApp = RuleActions.Source, Action = what, EntitySchema = "shared", EntityTable = "platform_connections",
            EntityId = connectionId, DiffJson = JsonSerializer.Serialize(new { ruleId = rule.Id, ruleName = rule.Name, runId, detail }), OccurredAt = now
        });

        if (type == "send_email")
        {
            // The notification engine sends with this connection; its old SMTP_* settings are not used for rules
            var email = await db.PlatformConnections.AsNoTracking()
                .Where(c => c.PlatformType == SmtpConnectorAdapter.Platform && c.ArchivedAt == null && c.IsEnabled)
                .OrderBy(c => c.CreatedAt).FirstOrDefaultAsync(ct);
            if (email is null) return ($"{(dryRun ? "Would skip" : "Skipped")} the email: there is no switched-on email connection in the Admin console.", false);

            var audience = Text(action, "audience")?.ToLowerInvariant() ?? "roles";
            var roles = action.TryGetProperty("roles", out var r) && r.ValueKind == JsonValueKind.Array
                ? r.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray() : [];
            if (roles.Length == 0) roles = ["Admin", "Lead"];
            SharedUser? person = audience switch
            {
                "user" when Guid.TryParse(Text(action, "userId"), out var id)
                    => await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.IsActive && u.ArchivedAt == null, ct),
                "owner" when subject is not null => await RuleActions.OwnerOfAsync(db, subject, ct),
                _ => null
            };
            if (audience is "user" or "owner" && person is null) return ($"{(dryRun ? "Would skip" : "Skipped")} the email: nobody to send it to.", false);
            var to = person?.FullName ?? string.Join(", ", roles);
            var title = Text(action, "title") ?? rule.Name;
            if (dryRun) return ($"Would email {to}: {title}", false);

            Audit("RuleEmailQueued", email.Id, new { to, title });
            // Publishing saves, so the audit row is written with the email
            await bus.PublishAsync(rule.TargetApp, "samsync.automation.email", new
            {
                recipientUserId = person?.Id,
                recipientRoles = person is null ? roles : null,
                title,
                message = Text(action, "message") ?? $"Sent by the automation rule '{rule.Name}'.",
                channels = new[] { "email" },
                causedByRuleId = rule.Id
            }, ct: ct);
            return ($"Emailed {to}: {title}", true);
        }

        if (type == "call_webhook")
        {
            var connection = Guid.TryParse(Text(action, "connectionId"), out var connectionId)
                ? await db.PlatformConnections.AsNoTracking().FirstOrDefaultAsync(
                    c => c.Id == connectionId && c.PlatformType == OutgoingWebhookConnectorAdapter.Platform && c.ArchivedAt == null, ct)
                : null;
            if (connection is null) return ($"{(dryRun ? "Would skip" : "Skipped")} the webhook: its connection no longer exists.", false);
            if (!connection.IsEnabled) return ($"{(dryRun ? "Would skip" : "Skipped")} the webhook: the connection '{connection.ConnectionName}' is switched off.", false);
            if (dryRun) return ($"Would call the webhook '{connection.ConnectionName}'.", false);
            if (services is null) throw new InvalidOperationException("The webhook could not be called here.");

            var credentials = (await AdminConnections.FindAsync(services, OutgoingWebhookConnectorAdapter.Platform, connection.Id, ct))?.Credentials;
            var url = credentials?.ApiKey?.Trim();
            var secret = credentials?.ClientSecret;
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(secret))
                throw new InvalidOperationException($"The webhook connection '{connection.ConnectionName}' has no address or signing secret.");

            var body = JsonSerializer.Serialize(new
            {
                ruleId = rule.Id, ruleName = rule.Name, runId, sentAt = now,
                record = subject is null ? null : new { entity = subject.Entity, id = subject.Id, accountId = subject.AccountId },
                message = Text(action, "message")
            });
            int? status = null;
            string? error = null;
            try
            {
                if (ServiceNowHosts.IsServiceNow(url)) throw new InvalidOperationException(ServiceNowHosts.Refused);
                // https only, no private addresses, no redirects (OutboundUrlValidator), and a short timeout
                var validated = await services.GetRequiredService<OutboundUrlValidator>().ValidateAsync(url, ct);
                using var http = services.GetRequiredService<IConnectorHttpClientFactory>().CreateClient(validated, OutgoingWebhookConnectorAdapter.Timeout);
                using var request = OutgoingWebhookConnectorAdapter.SignedPost(validated.Uri, body, secret, now);
                using var response = await http.SendAsync(request, ct);
                status = (int)response.StatusCode;
                if (!response.IsSuccessStatusCode) error = $"answered HTTP {status}";
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                error = SecretScrubber.Scrub(ex is TaskCanceledException ? "did not answer in time" : ex.Message, url, secret);
            }
            Audit("RuleWebhookCalled", connection.Id, new { status, error });
            await db.SaveChangesAsync(ct);
            if (error is not null) throw new InvalidOperationException($"The webhook '{connection.ConnectionName}' {error}.");
            return ($"Called the webhook '{connection.ConnectionName}' (HTTP {status}).", false);
        }

        return ($"{(dryRun ? "Would skip" : "Skipped")} the unknown action '{type}'.", false);
    }

    private static string? Text(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim() : null;
}
