using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Controllers;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #148: set-your-password and reset links, and the emails that carry them.</summary>
public sealed class AccountLinkTests
{
    private const string NewPassword = "Brand-New-Pass-42!";

    /// <summary>Stands in for the notification engine: records each email and answers as told.</summary>
    private sealed class FakeEngine(string status = "Delivered", bool configured = true) : HttpMessageHandler
    {
        public List<JsonElement> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("http://notify.test/api/account-email", request.RequestUri!.ToString());
            if (request.Method == HttpMethod.Post) Sent.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone());
            var body = request.Method == HttpMethod.Get
                ? JsonSerializer.Serialize(new { configured })
                : JsonSerializer.Serialize(new { status, configured, detail = status == "Delivered" ? "Sent" : "mailbox unavailable" });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static ServiceProvider Services(FakeEngine? engine, Action<DbContextOptionsBuilder>? db = null, Dictionary<string, string?>? settings = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings ?? new Dictionary<string, string?>
        {
            ["SAMSYNC_SITE_URL"] = "https://sync.example.test/",
            ["NOTIFY_ENGINE_URL"] = engine is null ? null : "http://notify.test",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        var name = $"links-{Guid.NewGuid():N}";
        services.AddDbContext<SamSyncDbContext>(db ?? (o => o.UseInMemoryDatabase(name)));
        services.ForwardPlatformDbContext();
        if (engine is not null) services.AddSingleton<IHttpClientFactory>(new Factory(engine));
        return services.BuildServiceProvider();
    }

    private static SharedUser Person(string role = Roles.Consultant, bool active = true, bool retired = false) => new()
    {
        Id = Guid.NewGuid(), FullName = "Alex Example", Email = $"{Guid.NewGuid():N}@example.test", AppRole = role,
        IsActive = active, ArchivedAt = retired ? DateTimeOffset.UtcNow : null,
    };

    private static async Task<SharedUser> Seed(SamSyncDbContext db, SharedUser user)
    {
        db.Users.Add(user);
        db.LocalCredentials.Add(new SharedLocalCredential
        {
            UserId = user.Id, PasswordHash = PasswordHashing.HashPassword("Old-Password-123!"), MustChangePassword = true,
            PasswordUpdatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        });
        await db.SaveChangesAsync();
        return user;
    }

    [Theory]
    [InlineData("https://sync.example.test/", null, "https://sync.example.test")]
    [InlineData(null, null, "http://localhost:5173")]
    [InlineData(null, "ca-samsync-api-dev", null)]
    [InlineData("javascript:alert(1)", null, null)]
    [InlineData("not a url", null, null)]
    public void Links_point_at_the_configured_address_only(string? site, string? containerApp, string? expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SAMSYNC_SITE_URL"] = site, ["CONTAINER_APP_NAME"] = containerApp,
        }).Build();
        Assert.Equal(expected, AccountLinks.SiteUrl(config));
        // The token goes in the fragment, which browsers never send to a server
        Assert.Equal("https://s.test/set-password#token=abc", AccountLinks.LinkUrl("https://s.test", "abc"));
    }

    [Fact]
    public void Emails_are_plain_say_Sync_and_carry_no_password()
    {
        const string link = "https://sync.example.test/set-password#token=abc";
        foreach (var (subject, text) in new[] { AccountLinks.ResetEmail("Alex", link), AccountLinks.InviteEmail("Alex", link) })
        {
            Assert.Contains("Sync", text);
            Assert.DoesNotContain("SAMSync", text + subject);
            Assert.Contains(link, text);
            Assert.DoesNotContain("<", text); // no HTML, so no tracking images
            Assert.Single(text.Split("http").Skip(1)); // the link is the only address in it
            Assert.DoesNotContain("password:", text, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("http", AccountLinks.DeclinedEmail("Alex").Text);
    }

    [Fact]
    public async Task Only_the_hash_is_stored_and_a_new_link_replaces_the_old()
    {
        await using var provider = Services(null);
        var db = provider.GetRequiredService<SamSyncDbContext>();
        var user = await Seed(db, Person());

        var first = await AccountLinks.IssueAsync(db, user, AccountLinks.Reset, null, "samsync", default);
        var second = await AccountLinks.IssueAsync(db, user, AccountLinks.Reset, null, "samsync", default);

        Assert.NotNull(first);
        Assert.True(first.Length >= 43); // 32 random bytes
        Assert.NotEqual(first, second);
        var stored = await db.PasswordLinks.SingleAsync();
        Assert.Equal(AccountLinks.Hash(second!), stored.TokenHash);
        Assert.DoesNotContain(second!, stored.TokenHash);
        Assert.InRange(stored.ExpiresAt - stored.CreatedAt, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(61));
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "PasswordLinkIssued"));

        var invite = await AccountLinks.IssueAsync(db, user, AccountLinks.Invite, null, "samsync", default);
        var inviteRow = await db.PasswordLinks.SingleAsync();
        Assert.Equal(TimeSpan.FromHours(72), inviteRow.ExpiresAt - inviteRow.CreatedAt);
        Assert.NotNull(invite);
    }

    [Fact]
    public async Task Retired_and_switched_off_accounts_get_no_link()
    {
        await using var provider = Services(new FakeEngine());
        var db = provider.GetRequiredService<SamSyncDbContext>();
        var retired = await Seed(db, Person(retired: true));
        var off = await Seed(db, Person(active: false));

        Assert.Null(await AccountLinks.IssueAsync(db, retired, AccountLinks.Reset, null, "samsync", default));
        Assert.Null(await AccountLinks.IssueAsync(db, off, AccountLinks.Reset, null, "samsync", default));
        await AccountLinks.ForgotPasswordAsync(provider, retired.Email, "samsync", default);
        Assert.Empty(await db.PasswordLinks.ToListAsync());
    }

    [Fact]
    public async Task Forgot_password_emails_a_link_and_tells_nobody_else()
    {
        var engine = new FakeEngine();
        await using var provider = Services(engine);
        var db = provider.GetRequiredService<SamSyncDbContext>();
        var user = await Seed(db, Person());
        await Seed(db, Person(Roles.Admin));

        await AccountLinks.ForgotPasswordAsync(provider, user.Email, "samsync", default);

        var email = Assert.Single(engine.Sent);
        Assert.Equal(user.Email, email.GetProperty("to").GetString());
        var text = email.GetProperty("text").GetString()!;
        Assert.Contains("https://sync.example.test/set-password#token=", text);
        var token = text.Split("#token=")[1].Split('\n')[0];
        Assert.Equal(AccountLinks.Hash(token), (await db.PasswordLinks.SingleAsync()).TokenHash);
        Assert.Empty(await db.OutboxEvents.ToListAsync());
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "PasswordLinkEmailed" && a.EntityId == user.Id));
        Assert.DoesNotContain(await db.AuditLogs.Select(a => a.DiffJson).ToListAsync(), d => d.Contains(token));
    }

    [Fact]
    public async Task Forgot_password_for_an_unknown_email_leaves_no_trace()
    {
        var engine = new FakeEngine();
        await using var provider = Services(engine);
        var db = provider.GetRequiredService<SamSyncDbContext>();
        await Seed(db, Person(Roles.Admin));

        await AccountLinks.ForgotPasswordAsync(provider, "nobody@example.test", "samsync", default);

        Assert.Empty(engine.Sent);
        Assert.Empty(await db.PasswordLinks.ToListAsync());
        Assert.Empty(await db.AuditLogs.ToListAsync());
        Assert.Empty(await db.OutboxEvents.ToListAsync());
    }

    [Fact]
    public async Task Without_email_the_admins_are_told_but_never_see_the_link()
    {
        await using var provider = Services(new FakeEngine(status: "Skipped", configured: false));
        var db = provider.GetRequiredService<SamSyncDbContext>();
        var user = await Seed(db, Person());
        await Seed(db, Person(Roles.Admin));

        await AccountLinks.ForgotPasswordAsync(provider, user.Email, "samsync", default);

        // Issue #28: through the outbox, to the Admins, in-app only; the engine writes the notifications
        Assert.Empty(await db.Notifications.ToListAsync());
        var evt = Assert.Single(await db.OutboxEvents.ToListAsync());
        Assert.Equal(("PasswordResetRequested", "Pending"), (evt.EventType, evt.Status));
        Assert.Contains("\"recipientRoles\":[\"Admin\"]", evt.PayloadJson);
        Assert.Contains("\"inAppOnly\":true", evt.PayloadJson);
        Assert.Contains("No email connection", evt.PayloadJson);
        Assert.DoesNotContain("token", evt.PayloadJson);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "PasswordLinkEmailFailed"));
    }

    [Fact]
    public async Task Forgot_password_is_limited_per_account()
    {
        var engine = new FakeEngine();
        await using var provider = Services(engine);
        var db = provider.GetRequiredService<SamSyncDbContext>();
        var user = await Seed(db, Person());

        for (var i = 0; i < AccountLinks.ResetsPerAccountPerHour + 2; i++)
        {
            await AccountLinks.ForgotPasswordAsync(provider, user.Email, "samsync", default);
        }

        Assert.Equal(AccountLinks.ResetsPerAccountPerHour, engine.Sent.Count);
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "PasswordResetThrottled"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_answer_is_the_same_whether_or_not_the_account_exists(bool emailConnected)
    {
        await using var provider = Services(new FakeEngine(configured: emailConnected));
        var db = provider.GetRequiredService<SamSyncDbContext>();
        var user = await Seed(db, Person());
        var controller = new AuthController(provider, provider.GetRequiredService<IConfiguration>());

        async Task<string> Ask(string email) => JsonSerializer.Serialize(
            Assert.IsType<OkObjectResult>(await controller.ForgotPassword(new AuthController.ForgotPasswordRequest(email), default)).Value);

        var known = await Ask(user.Email);
        var unknown = await Ask("nobody@example.test");
        Assert.Equal(known, unknown);
        Assert.Contains(emailConnected ? "sent it a link" : "set up in Sync yet", known);
    }

    [Fact]
    public async Task The_email_says_why_it_failed_without_throwing()
    {
        await using var provider = Services(null);
        var result = await AccountLinks.SendEmailAsync(provider, "a@example.test", "s", "t", default);
        Assert.False(result.Sent);
        Assert.Contains("NOTIFY_ENGINE_URL", result.Detail);

        await using var refused = Services(new FakeEngine(status: "Failed"));
        var failed = await AccountLinks.SendEmailAsync(refused, "a@example.test", "s", "t", default);
        Assert.False(failed.Sent);
        Assert.True(failed.EmailConnected);
        Assert.Contains("mailbox unavailable", failed.Detail);
    }

    /// <summary>
    /// The link table from db/083 on real PostgreSQL: a link works once, even when used twice at the same moment; it ends every
    /// session; and it stops working when it expires, when a newer one is made, when the password changes or the account retires.
    /// Needs SAMSYNC_TEST_PG (see docs/testing.md). Fails without it.
    /// </summary>
    [Fact]
    public async Task On_real_postgres_a_link_works_once_and_only_while_it_should()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_links_{Guid.NewGuid():N}";
        var cs = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(cs, "CREATE EXTENSION IF NOT EXISTS citext");
            SamSyncDbContext Open() => new(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(cs).Options);
            await using (var setup = Open())
            {
                await setup.Database.EnsureCreatedAsync();
            }
            // The real script, not the model's guess at it
            await Execute(cs, "DROP TABLE shared.password_links;" + await File.ReadAllTextAsync(RepoFile("db", "083_password_links.sql")));

            await using var db = Open();
            var user = await Seed(db, Person());
            var versionBefore = user.SessionVersion;

            var token = (await AccountLinks.IssueAsync(db, user, AccountLinks.Reset, null, "samsync", default))!;
            Assert.Equal(0, await db.PasswordLinks.CountAsync(l => l.TokenHash == token));

            // A weak password doesn't use it up
            Assert.NotNull(await AccountLinks.RedeemAsync(db, token, "short", "samsync", default));

            // Five tries at once: exactly one wins
            var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
            {
                await using var each = Open();
                return await AccountLinks.RedeemAsync(each, token, NewPassword, "samsync", default);
            }));
            Assert.Single(results, r => r is null);
            Assert.All(results.Where(r => r is not null), r => Assert.Equal(AccountLinks.DeadLink, r));
            Assert.Equal(AccountLinks.DeadLink, await AccountLinks.RedeemAsync(db, token, NewPassword, "samsync", default));

            await using (var check = Open())
            {
                var cred = await check.LocalCredentials.AsNoTracking().SingleAsync(c => c.UserId == user.Id);
                Assert.True(PasswordHashing.VerifyPassword(cred.PasswordHash, NewPassword));
                Assert.False(cred.MustChangePassword);
                Assert.Equal(versionBefore + 1, (await check.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).SessionVersion);
                Assert.True(await check.AuditLogs.AnyAsync(a => a.Action == "PasswordSetFromLink" && a.EntityId == user.Id));
            }

            // A newer link stops the older one
            var older = (await AccountLinks.IssueAsync(db, user, AccountLinks.Reset, null, "samsync", default))!;
            var newer = (await AccountLinks.IssueAsync(db, user, AccountLinks.Reset, null, "samsync", default))!;
            Assert.Equal(AccountLinks.DeadLink, await AccountLinks.RedeemAsync(db, older, NewPassword + "a", "samsync", default));

            // A password change made another way stops it
            await db.LocalCredentials.Where(c => c.UserId == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.PasswordUpdatedAt, DateTimeOffset.UtcNow.AddMinutes(1)));
            Assert.Equal(AccountLinks.DeadLink, await AccountLinks.RedeemAsync(db, newer, NewPassword + "b", "samsync", default));

            // An expired one
            await db.LocalCredentials.Where(c => c.UserId == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.PasswordUpdatedAt, DateTimeOffset.UtcNow.AddDays(-1)));
            var expiring = (await AccountLinks.IssueAsync(db, user, AccountLinks.Reset, null, "samsync", default))!;
            await db.PasswordLinks.ExecuteUpdateAsync(s => s.SetProperty(l => l.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
            Assert.Equal(AccountLinks.DeadLink, await AccountLinks.RedeemAsync(db, expiring, NewPassword + "c", "samsync", default));

            // A retired account
            var retiring = (await AccountLinks.IssueAsync(db, user, AccountLinks.Reset, null, "samsync", default))!;
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.ArchivedAt, DateTimeOffset.UtcNow));
            Assert.Equal(AccountLinks.DeadLink, await AccountLinks.RedeemAsync(db, retiring, NewPassword + "d", "samsync", default));

            Assert.Equal(AccountLinks.DeadLink, await AccountLinks.RedeemAsync(db, "made-up", NewPassword, "samsync", default));
            Assert.True(await db.AuditLogs.CountAsync(a => a.Action == "PasswordLinkRefused") >= 4);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return Path.Combine([dir?.FullName ?? throw new InvalidOperationException("Can't find the repository root."), .. parts]);
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
