using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class CustomerEmailsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class FakeCustomerEmailEngine(string status = "Delivered", bool configured = true) : HttpMessageHandler
    {
        public List<JsonElement> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("http://notify.test/api/customer-email", request.RequestUri!.ToString());
            Assert.Equal("test-internal-key", request.Headers.GetValues(InternalKey.HeaderName).Single());

            if (request.Method == HttpMethod.Post)
            {
                Sent.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone());
            }

            var body = request.Method == HttpMethod.Get
                ? JsonSerializer.Serialize(new { configured })
                : JsonSerializer.Serialize(new { status, configured, detail = status == "Delivered" ? "Sent" : "Refused" });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private WebApplicationFactory<Program> CreateApp(
        string dbName,
        FakeCustomerEmailEngine? engine = null,
        string? demoDbName = null,
        bool isDemo = false)
        => factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PlatformDbContext>>();
            services.RemoveAll<PlatformDbContext>();
            services.AddDbContext<PlatformDbContext>(o =>
                o.UseInMemoryDatabase(isDemo ? (demoDbName ?? $"{dbName}-demo") : dbName));
            services.AddKeyedScoped(DataModes.LiveDbKey, (_, _) =>
                new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options));
            services.AddScoped(_ =>
            {
                var mode = new ActiveDataMode();
                mode.Set(isDemo ? DataModes.Demo : DataModes.Live);
                return mode;
            });
            if (engine is not null)
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new FakeHttpClientFactory(engine));
            }
            services.AddSingleton<IConfiguration>(_ => new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["NOTIFY_ENGINE_URL"] = engine is null ? null : "http://notify.test",
                    [InternalKey.Setting] = "test-internal-key",
                    ["SAMSYNC_SITE_URL"] = "https://sync.example.test",
                    ["AUTH_SIGNING_KEY"] = "test-signing-key-that-is-at-least-32-chars",
                })
                .Build());
        }));

    private static HttpClient ClientFor(WebApplicationFactory<Program> app, string role, string email)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        client.DefaultRequestHeaders.Add("X-Dev-User", email);
        return client;
    }

    [Fact]
    public async Task Get_recipients_flags_suppressed_and_invalid_email_contacts_and_returns_staff()
    {
        var dbName = $"ce-rec-{Guid.NewGuid():N}";
        var accountId = Guid.NewGuid();
        var validId = Guid.NewGuid();
        var suppressedPlainId = Guid.NewGuid();
        var suppressedHashId = Guid.NewGuid();
        var badEmailId = Guid.NewGuid();

        await using (var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso" });
            db.Contacts.AddRange(
                new SharedContact { Id = validId, AccountId = accountId, FullName = "Alice Valid", Email = "alice@contoso.test", IsLeadContact = true, JobRole = "SAM Lead" },
                new SharedContact { Id = suppressedPlainId, AccountId = accountId, FullName = "Bob OptedOut", Email = "bob@contoso.test" },
                new SharedContact { Id = suppressedHashId, AccountId = accountId, FullName = "Cara HashedOut", Email = "cara@contoso.test" },
                new SharedContact { Id = badEmailId, AccountId = accountId, FullName = "Dan NoEmail", Email = "not-an-email" });
            db.ContactSuppressions.AddRange(
                new SharedContactSuppression { Email = "bob@contoso.test" },
                new SharedContactSuppression { Email = Retention.HashEmail("cara@contoso.test") });
            db.Users.AddRange(
                new SharedUser { Id = Guid.NewGuid(), FullName = "Staff Member", Email = "staff@softcat.test", IsActive = true },
                new SharedUser { Id = Guid.NewGuid(), FullName = "Inactive Staff", Email = "inactive@softcat.test", IsActive = false });
            await db.SaveChangesAsync();
        }

        await using var app = CreateApp(dbName, new FakeCustomerEmailEngine());
        var client = ClientFor(app, Roles.Consultant, "staff@softcat.test");
        var res = await client.GetAsync($"/api/customer-emails/recipients?accountId={accountId}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        var contacts = body.GetProperty("contacts").EnumerateArray().ToDictionary(e => e.GetProperty("contactId").GetGuid());
        Assert.True(contacts[validId].GetProperty("hasValidEmail").GetBoolean());
        Assert.False(contacts[validId].GetProperty("isSuppressed").GetBoolean());
        Assert.True(contacts[validId].GetProperty("isLeadContact").GetBoolean());

        Assert.True(contacts[suppressedPlainId].GetProperty("isSuppressed").GetBoolean());
        Assert.True(contacts[suppressedHashId].GetProperty("isSuppressed").GetBoolean());
        Assert.False(contacts[badEmailId].GetProperty("hasValidEmail").GetBoolean());

        var staff = body.GetProperty("staffUsers").EnumerateArray().ToList();
        var onlyStaff = Assert.Single(staff);
        Assert.Equal("staff@softcat.test", onlyStaff.GetProperty("email").GetString());
    }

    [Fact]
    public async Task Single_account_send_with_to_cc_staff_cc_and_adhoc_logs_activity_contacts_and_safe_audit()
    {
        var dbName = $"ce-single-{Guid.NewGuid():N}";
        var accountId = Guid.NewGuid();
        var toId = Guid.NewGuid();
        var ccId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var platformLookupId = Guid.NewGuid();

        await using (var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            db.LookupCatalog.Add(new SamLookupItem { Id = platformLookupId, Category = "Platform", Code = "snow_atlas", DisplayName = "Snow Atlas" });
            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso" });
            db.AccountProfiles.Add(new SamAccountProfile { AccountId = accountId, PlatformLookupId = platformLookupId });
            db.Contacts.AddRange(
                new SharedContact { Id = toId, AccountId = accountId, FullName = "Alice Lead", Email = "alice@contoso.test", IsLeadContact = true },
                new SharedContact { Id = ccId, AccountId = accountId, FullName = "Bob CC", Email = "bob@contoso.test" });
            db.Users.AddRange(
                new SharedUser { Id = actorId, FullName = "Jordan Consultant", Email = "jordan@softcat.test", IsActive = true },
                new SharedUser { Id = staffId, FullName = "Sam Colleague", Email = "sam@softcat.test", IsActive = true });
            await db.SaveChangesAsync();
        }

        var engine = new FakeCustomerEmailEngine();
        await using var app = CreateApp(dbName, engine);
        var client = ClientFor(app, Roles.Consultant, "jordan@softcat.test");

        var res = await client.PostAsJsonAsync("/api/customer-emails/send", new
        {
            accountId,
            toContactIds = new[] { toId },
            ccContactIds = new[] { ccId },
            ccUserIds = new[] { staffId },
            additionalToEmails = new[] { "adhoc@contoso.test" },
            subject = "Action for {{customerName}} ({{platform}})",
            body = "Hi {{contactName}},\nUpdate for {{customerName}} on {{platform}}.",
            templateId,
            replyToSender = true,
            includeUnsubscribeLink = false,
        });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var result = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, result.GetProperty("sentAccountCount").GetInt32());
        Assert.Equal(4, result.GetProperty("sentRecipientCount").GetInt32());
        var activityId = Assert.Single(result.GetProperty("activityIds").EnumerateArray()).GetGuid();

        var dispatched = Assert.Single(engine.Sent);
        Assert.Equal(["alice@contoso.test", "adhoc@contoso.test"], dispatched.GetProperty("to").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(["bob@contoso.test", "sam@softcat.test"], dispatched.GetProperty("cc").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("jordan@softcat.test", dispatched.GetProperty("replyTo").GetString());
        Assert.Equal("Action for Contoso (Snow Atlas)", dispatched.GetProperty("subject").GetString());
        Assert.Contains("Hi Alice Lead,", dispatched.GetProperty("text").GetString());

        await using (var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            var activity = await db.AccountActivities.SingleAsync(a => a.Id == activityId);
            Assert.Equal("Email", activity.ActivityType);
            Assert.Equal("Sent from Sync (4 recipients)", activity.Outcome);
            Assert.StartsWith("Subject: Action for Contoso (Snow Atlas)", activity.Summary);
            Assert.Equal(actorId, activity.CreatedByUserId);

            var linkedContacts = await db.ActivityContacts.Where(l => l.ActivityId == activityId).Select(l => l.ContactId).ToListAsync();
            Assert.Equal(new[] { toId, ccId }.Order(), linkedContacts.Order());

            var audit = await db.AuditLogs.SingleAsync(l => l.Action == CustomerEmailsController.SentAction);
            Assert.Equal(activityId, audit.EntityId);
            Assert.DoesNotContain("alice@contoso.test", audit.DiffJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("bob@contoso.test", audit.DiffJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sam@softcat.test", audit.DiffJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("adhoc@contoso.test", audit.DiffJson, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Multi_account_send_enforces_mailing_list_policy_isolates_accounts_and_logs_per_account()
    {
        var dbName = $"ce-multi-{Guid.NewGuid():N}";
        var accA = Guid.NewGuid();
        var accB = Guid.NewGuid();
        var contactA = Guid.NewGuid();
        var contactB = Guid.NewGuid();
        var ccCross = Guid.NewGuid();
        var adminId = Guid.NewGuid();

        await using (var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            db.Accounts.AddRange(
                new SharedAccount { Id = accA, Name = "Acme Ltd" },
                new SharedAccount { Id = accB, Name = "Beta Corp" });
            db.Contacts.AddRange(
                new SharedContact { Id = contactA, AccountId = accA, FullName = "Alice Acme", Email = "alice@acme.test" },
                new SharedContact { Id = ccCross, AccountId = accA, FullName = "Arthur Acme", Email = "arthur@acme.test" },
                new SharedContact { Id = contactB, AccountId = accB, FullName = "Bob Beta", Email = "bob@beta.test" });
            db.Users.Add(new SharedUser { Id = adminId, FullName = "Alex Admin", Email = "admin@softcat.test", IsActive = true });
            await db.SaveChangesAsync();
        }

        var engine = new FakeCustomerEmailEngine();
        await using var app = CreateApp(dbName, engine);

        // Non-admin cannot send multi-account
        var consultantClient = ClientFor(app, Roles.Consultant, "consultant@softcat.test");
        var forbidden = await consultantClient.PostAsJsonAsync("/api/customer-emails/send", new
        {
            toContactIds = new[] { contactA, contactB },
            subject = "Notice for {{customerName}}",
            body = "Hello {{contactName}}",
            includeUnsubscribeLink = false,
        });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Empty(engine.Sent);

        // Admin cannot include CcContactIds or AdditionalToEmails in multi-account send
        var adminClient = ClientFor(app, Roles.Admin, "admin@softcat.test");
        var badCross = await adminClient.PostAsJsonAsync("/api/customer-emails/send", new
        {
            toContactIds = new[] { contactA, contactB },
            ccContactIds = new[] { ccCross },
            subject = "Notice",
            body = "Body",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badCross.StatusCode);

        // Admin multi-account send sends one isolated email per account with unsubscribe link
        var ok = await adminClient.PostAsJsonAsync("/api/customer-emails/send", new
        {
            toContactIds = new[] { contactA, contactB },
            subject = "Notice for {{customerName}}",
            body = "Hello {{contactName}}",
            includeUnsubscribeLink = false, // forced true on multi-account
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var result = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, result.GetProperty("sentAccountCount").GetInt32());
        Assert.Equal(2, result.GetProperty("activityIds").GetArrayLength());

        Assert.Equal(2, engine.Sent.Count);
        Assert.Equal(["alice@acme.test"], engine.Sent[0].GetProperty("to").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.DoesNotContain("bob@beta.test", engine.Sent[0].ToString());
        Assert.Contains("https://sync.example.test/unsubscribe#t=", engine.Sent[0].GetProperty("text").GetString());

        Assert.Equal(["bob@beta.test"], engine.Sent[1].GetProperty("to").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.DoesNotContain("alice@acme.test", engine.Sent[1].ToString());
        Assert.Contains("https://sync.example.test/unsubscribe#t=", engine.Sent[1].GetProperty("text").GetString());

        await using (var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            Assert.Equal(2, await db.AccountActivities.CountAsync(a => a.ActivityType == "Email"));
            Assert.Equal(2, await db.AuditLogs.CountAsync(l => l.Action == MailingListController.ExportedAction));
            Assert.Equal(2, await db.AuditLogs.CountAsync(l => l.Action == CustomerEmailsController.SentAction));
        }
    }

    [Fact]
    public async Task Enforces_suppressions_ServiceNow_guard_demo_mode_rejection_and_rate_limit()
    {
        var dbName = $"ce-guards-{Guid.NewGuid():N}";
        var accId = Guid.NewGuid();
        var optedOutId = Guid.NewGuid();
        var activeId = Guid.NewGuid();
        var snowId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        await using (var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            db.Accounts.Add(new SharedAccount { Id = accId, Name = "Contoso" });
            db.Contacts.AddRange(
                new SharedContact { Id = optedOutId, AccountId = accId, FullName = "Opted Out", Email = "out@contoso.test" },
                new SharedContact { Id = activeId, AccountId = accId, FullName = "Active Contact", Email = "active@contoso.test" },
                new SharedContact { Id = snowId, AccountId = accId, FullName = "Snow Bot", Email = "bot@service-now.com" });
            db.ContactSuppressions.Add(new SharedContactSuppression { Email = Retention.HashEmail("out@contoso.test") });
            db.Users.Add(new SharedUser { Id = actorId, FullName = "Jordan", Email = "jordan@softcat.test", IsActive = true });
            await db.SaveChangesAsync();
        }

        // 1. Demo mode runs the full simulated workflow against the demo database without contacting SMTP/engine or touching live DB
        var engine = new FakeCustomerEmailEngine();
        var demoDbName = $"{dbName}-demo";
        await using (var demoDb = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(demoDbName).Options))
        {
            demoDb.Accounts.Add(new SharedAccount { Id = accId, Name = "Demo Contoso" });
            demoDb.Contacts.AddRange(
                new SharedContact { Id = optedOutId, AccountId = accId, FullName = "Demo Opted Out", Email = "out@contoso.test" },
                new SharedContact { Id = activeId, AccountId = accId, FullName = "Demo Active", Email = "active@contoso.test" },
                new SharedContact { Id = snowId, AccountId = accId, FullName = "Demo Snow Bot", Email = "bot@service-now.com" });
            demoDb.ContactSuppressions.Add(new SharedContactSuppression { Email = Retention.HashEmail("out@contoso.test") });
            demoDb.Users.Add(new SharedUser { Id = actorId, FullName = "Jordan", Email = "jordan@softcat.test", IsActive = true });
            await demoDb.SaveChangesAsync();
        }

        await using (var demoApp = CreateApp(dbName, engine, demoDbName: demoDbName, isDemo: true))
        {
            var demoClient = ClientFor(demoApp, Roles.Admin, "jordan@softcat.test");
            var status = await demoClient.GetFromJsonAsync<JsonElement>("/api/customer-emails/status");
            Assert.True(status.GetProperty("canSend").GetBoolean());
            Assert.True(status.GetProperty("isDemo").GetBoolean());
            Assert.True(status.GetProperty("simulated").GetBoolean());

            var demoSnowRes = await demoClient.PostAsJsonAsync("/api/customer-emails/send", new
            {
                accountId = accId,
                toContactIds = new[] { snowId },
                subject = "Sub",
                body = "Body",
            });
            Assert.Equal(HttpStatusCode.BadRequest, demoSnowRes.StatusCode);

            var demoRes = await demoClient.PostAsJsonAsync("/api/customer-emails/send", new
            {
                accountId = accId,
                toContactIds = new[] { activeId, optedOutId },
                subject = "Demo hello {{customerName}}",
                body = "Hi {{contactName}}, testing demo send.",
                includeUnsubscribeLink = true,
            });
            Assert.Equal(HttpStatusCode.OK, demoRes.StatusCode);
            var demoBody = await demoRes.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(demoBody.GetProperty("simulated").GetBoolean());
            Assert.Equal(1, demoBody.GetProperty("sentAccountCount").GetInt32());
            Assert.Equal(1, demoBody.GetProperty("sentRecipientCount").GetInt32());
            Assert.Single(demoBody.GetProperty("skipped").EnumerateArray());
            Assert.Empty(engine.Sent);
        }

        await using (var verifyDemoDb = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(demoDbName).Options))
        {
            var act = await verifyDemoDb.AccountActivities.SingleAsync();
            Assert.Equal("Email", act.ActivityType);
            Assert.Contains("Simulated in demo mode", act.Outcome);
            Assert.Single(await verifyDemoDb.ActivityContacts.ToListAsync());
            var audit = await verifyDemoDb.AuditLogs.SingleAsync(l => l.Action == CustomerEmailsController.SentAction);
            Assert.Contains("\"simulated\":true", audit.DiffJson);
        }

        await using (var verifyLiveDb = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            Assert.Empty(await verifyLiveDb.AccountActivities.ToListAsync());
        }

        await using var app = CreateApp(dbName, engine);
        var client = ClientFor(app, Roles.Consultant, "jordan@softcat.test");

        // 2. ServiceNow contact or ad-hoc email rejected with 400
        var snowContactRes = await client.PostAsJsonAsync("/api/customer-emails/send", new
        {
            accountId = accId,
            toContactIds = new[] { snowId },
            subject = "Sub",
            body = "Body",
        });
        Assert.Equal(HttpStatusCode.BadRequest, snowContactRes.StatusCode);

        var snowAdhocRes = await client.PostAsJsonAsync("/api/customer-emails/send", new
        {
            accountId = accId,
            toContactIds = new[] { activeId },
            additionalToEmails = new[] { "x@acme.servicenowservices.com" },
            subject = "Sub",
            body = "Body",
        });
        Assert.Equal(HttpStatusCode.BadRequest, snowAdhocRes.StatusCode);
        Assert.Empty(engine.Sent);

        // 3. Opted-out contact excluded while active contact is sent
        var partialRes = await client.PostAsJsonAsync("/api/customer-emails/send", new
        {
            accountId = accId,
            toContactIds = new[] { optedOutId, activeId },
            subject = "Sub",
            body = "Body",
        });
        Assert.Equal(HttpStatusCode.OK, partialRes.StatusCode);
        var partialBody = await partialRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, partialBody.GetProperty("sentRecipientCount").GetInt32());
        var skippedItem = Assert.Single(partialBody.GetProperty("skipped").EnumerateArray());
        Assert.Equal(optedOutId, skippedItem.GetProperty("contactId").GetGuid());
        Assert.Equal("Unsubscribed", skippedItem.GetProperty("reason").GetString());
        Assert.Equal(["active@contoso.test"], Assert.Single(engine.Sent).GetProperty("to").EnumerateArray().Select(e => e.GetString()!).ToArray());

        // 4. Rate limit enforced at 30 sends/hour -> 429
        await using (var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            for (var i = 0; i < CustomerEmailsController.SendsPerHour - 1; i++)
            {
                db.AuditLogs.Add(new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    ActorUserId = actorId,
                    SourceApp = "samsync",
                    Action = CustomerEmailsController.SentAction,
                    EntitySchema = "samsync",
                    EntityTable = "account_activities",
                    OccurredAt = DateTimeOffset.UtcNow,
                });
            }
            await db.SaveChangesAsync();
        }

        var rateLimited = await client.PostAsJsonAsync("/api/customer-emails/send", new
        {
            accountId = accId,
            toContactIds = new[] { activeId },
            subject = "Sub",
            body = "Body",
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimited.StatusCode);
    }
}
