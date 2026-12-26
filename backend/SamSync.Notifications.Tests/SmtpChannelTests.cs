using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Notifications.Tests;

/// <summary>Issue #28: email through MailKit with a fake server. Nothing here opens a network connection.</summary>
public sealed class SmtpChannelTests
{
    /// <summary>Stands in for the mail server: records what it was asked, and fails when told to.</summary>
    private sealed class FakeSmtp(List<string> log) : SmtpClient
    {
        private bool _connected;
        public Exception? FailSend { get; set; }
        public bool DropBeforeNoOp { get; set; }
        public List<(string[] To, string[] Cc, string[] ReplyTo, string Subject, string? TextBody)> SentMessages { get; } = [];
        public override bool IsConnected => _connected;

        public override Task ConnectAsync(string host, int port = 0, SecureSocketOptions options = SecureSocketOptions.Auto, CancellationToken cancellationToken = default)
        {
            log.Add($"connect {host}:{port} {options}");
            _connected = true;
            return Task.CompletedTask;
        }

        public override Task NoOpAsync(CancellationToken cancellationToken = default)
        {
            log.Add("noop");
            return DropBeforeNoOp ? throw new IOException("closed by server") : Task.CompletedTask;
        }

        public override Task<SendResult> SendAsync(FormatOptions options, ISendRequest request, CancellationToken cancellationToken = default)
        {
            log.Add($"send {string.Join(",", request.Message.To.Mailboxes.Select(m => m.Address))}");
            if (FailSend is { } ex) throw ex;
            SentMessages.Add((
                request.Message.To.Mailboxes.Select(m => m.Address).ToArray(),
                request.Message.Cc.Mailboxes.Select(m => m.Address).ToArray(),
                request.Message.ReplyTo.Mailboxes.Select(m => m.Address).ToArray(),
                request.Message.Subject ?? string.Empty,
                request.Message.TextBody));
            return Task.FromResult(new SendResult("250 OK", [.. request.Message.To.Mailboxes], []));
        }
    }

    private static async Task<ServiceProvider> WithConnection(string url = "smtp://mail.example.test:587", bool enabled = true)
    {
        var services = new ServiceCollection();
        var name = $"smtp-{Guid.NewGuid():N}";
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddSingleton<IConnectorSecretStore, InMemoryConnectorSecretStore>();
        var p = services.BuildServiceProvider();
        using var scope = p.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = Guid.NewGuid(), PlatformType = "Smtp", ConnectionName = "Mail", BaseUrl = url, AuthMode = "None",
            TenantOrSiteKey = "alerts@example.test", IsEnabled = enabled,
        });
        await db.SaveChangesAsync();
        return p;
    }

    private static NotificationDispatchContext To(string email) => new(
        new PlatformNotification { Id = Guid.NewGuid(), Title = "Case updated", Message = "Case 42 changed" },
        new SharedUser { Id = Guid.NewGuid(), Email = email },
        new NotificationChannelPreferences(Email: true),
        null);

    [Fact]
    public async Task Without_an_admin_connection_nothing_is_sent_or_even_connected()
    {
        var log = new List<string>();
        using var channel = new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance, clientFactory: () => new FakeSmtp(log));
        var result = await channel.SendAsync(To("a@example.test"), default);
        Assert.Equal("Skipped", result.Status);

        await using var off = await WithConnection(enabled: false);
        using var offChannel = new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance, off.GetRequiredService<IServiceScopeFactory>(), () => new FakeSmtp(log));
        Assert.Equal("Skipped", (await offChannel.SendAsync(To("a@example.test"), default)).Status);
        Assert.Empty(log);
    }

    [Fact]
    public async Task One_connection_is_reused_and_reopened_after_the_server_drops_it()
    {
        var log = new List<string>();
        var clients = new List<FakeSmtp>();
        await using var p = await WithConnection();
        using var channel = new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance, p.GetRequiredService<IServiceScopeFactory>(),
            () => { var c = new FakeSmtp(log); clients.Add(c); return c; });

        var first = await channel.SendAsync(To("a@example.test"), default);
        await channel.SendAsync(To("b@example.test"), default);
        Assert.Equal(("Delivered", "Sent"), (first.Status, first.Detail)); // no address in what's kept
        Assert.Single(clients);

        clients[0].DropBeforeNoOp = true;
        Assert.Equal("Delivered", (await channel.SendAsync(To("c@example.test"), default)).Status);
        Assert.Equal(2, clients.Count);
        Assert.Equal(
            ["connect mail.example.test:587 StartTls", "send a@example.test", "noop", "send b@example.test", "noop",
             "connect mail.example.test:587 StartTls", "send c@example.test"], log);
    }

    [Fact]
    public async Task A_refusal_is_recorded_in_fixed_words_without_the_address_and_only_busy_is_retried()
    {
        var log = new List<string>();
        Exception? fail = null;
        await using var p = await WithConnection();
        using var channel = new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance, p.GetRequiredService<IServiceScopeFactory>(),
            () => new FakeSmtp(log) { FailSend = fail });

        fail = new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "b@example.test: no such user");
        var refused = await channel.SendAsync(To("b@example.test"), default);
        Assert.Equal(("Failed", false), (refused.Status, refused.Retryable));
        Assert.Equal("The email server refused it (SMTP 550)", refused.Detail);

        // The failure dropped the connection, so the next email opens a new one
        fail = new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.MailboxBusy, "try later");
        Assert.True((await channel.SendAsync(To("b@example.test"), default)).Retryable);
        Assert.Equal(2, log.Count(l => l.StartsWith("connect", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("smtp://mail.service-now.com:587", "a@example.test")]
    [InlineData("smtp://mail.example.test:587", "instance@service-now.com")]
    [InlineData("smtp://mail.example.test:587", "x@acme.servicenowservices.com")]
    public async Task Nothing_is_ever_sent_to_ServiceNow(string server, string to)
    {
        var log = new List<string>();
        await using var p = await WithConnection(server);
        using var channel = new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance, p.GetRequiredService<IServiceScopeFactory>(), () => new FakeSmtp(log));
        var result = await channel.SendAsync(To(to), default);
        Assert.Equal(("Failed", NotificationTargets.ServiceNowRefused), (result.Status, result.Detail));
        Assert.Empty(log);
    }

    [Theory]
    [InlineData("https://acme.service-now.com/api/x", true)]
    [InlineData("acme.servicenow.com", true)]
    [InlineData("someone@service-now.com", true)]
    [InlineData("https://hooks.example.test/x", false)]
    [InlineData("someone@example.test", false)]
    public void ServiceNow_hosts_and_addresses_are_recognised(string value, bool isServiceNow)
        => Assert.Equal(isServiceNow, NotificationTargets.IsServiceNow(value));

    [Fact]
    public async Task Direct_email_delivers_plain_text_with_multi_to_cc_and_reply_to_over_reused_connection()
    {
        var log = new List<string>();
        var clients = new List<FakeSmtp>();
        await using var p = await WithConnection();
        using var channel = new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance, p.GetRequiredService<IServiceScopeFactory>(),
            () => { var c = new FakeSmtp(log); clients.Add(c); return c; });

        var result = await channel.SendDirectEmailAsync(
            ["one@customer.test", "two@customer.test"],
            ["cc1@customer.test", "staff@softcat.test"],
            "consultant@softcat.test",
            "Vulnerability notice",
            "Please patch your estate.",
            default);

        Assert.Equal(("Delivered", "Sent"), (result.Status, result.Detail));
        Assert.Single(clients);
        var sent = Assert.Single(clients[0].SentMessages);
        Assert.Equal(["one@customer.test", "two@customer.test"], sent.To);
        Assert.Equal(["cc1@customer.test", "staff@softcat.test"], sent.Cc);
        Assert.Equal(["consultant@softcat.test"], sent.ReplyTo);
        Assert.Equal("Vulnerability notice", sent.Subject);
        Assert.Equal("Please patch your estate.", sent.TextBody);
    }

    [Theory]
    [InlineData("to@service-now.com", "cc@customer.test", "reply@softcat.test")]
    [InlineData("to@customer.test", "cc@acme.servicenow.com", "reply@softcat.test")]
    [InlineData("to@customer.test", "cc@customer.test", "reply@servicenowservices.com")]
    public async Task Direct_email_refuses_ServiceNow_on_to_cc_or_reply_to(string to, string cc, string replyTo)
    {
        var log = new List<string>();
        await using var p = await WithConnection();
        using var channel = new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance, p.GetRequiredService<IServiceScopeFactory>(), () => new FakeSmtp(log));

        var result = await channel.SendDirectEmailAsync([to], [cc], replyTo, "Subject", "Body", default);

        Assert.Equal(("Failed", NotificationTargets.ServiceNowRefused), (result.Status, result.Detail));
        Assert.Empty(log);
    }

    [Fact]
    public async Task Direct_email_returns_skipped_when_smtp_is_unconfigured()
    {
        var log = new List<string>();
        using var channel = new SmtpNotificationChannel(NullLogger<SmtpNotificationChannel>.Instance, clientFactory: () => new FakeSmtp(log));
        var result = await channel.SendDirectEmailAsync(["a@example.test"], [], null, "Subject", "Body", default);
        Assert.Equal("Skipped", result.Status);
        Assert.Empty(log);
    }
}
