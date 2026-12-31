using SamSyncOrbit.Connectors.Secrets;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Admin.Api.Auth;
using Admin.Api.Data;
using SamSyncOrbit.SharedData.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SamSyncOrbit.SharedData.Auth;
using Xunit;

namespace Admin.Api.Tests;

public sealed class AdminApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TestSigningKey = "test-signing-key-at-least-32-chars-0123456789";
    // A demo store customer: Snow Atlas, Flexera One, CCO and Xensam connections need one (issue #402)
    private const string DemoCustomer = "40000000-0000-0000-0000-000000000001";

    [Fact]
    public void ImpersonationHandoffTokens_validates_and_rejects_invalid_tokens()
    {
        var adminId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var futureExp = DateTimeOffset.UtcNow.AddSeconds(60).ToUnixTimeSeconds();

        var validPayload = new ImpersonationHandoffPayload(
            Nonce: "nonce-12345",
            AdminUserId: adminId,
            TargetUserId: targetId,
            TargetApp: "orbit",
            ImpersonationSessionId: sessionId,
            ExpiresAtUnix: futureExp);

        var token = ImpersonationHandoffTokens.CreateToken(TestSigningKey, validPayload);

        // Valid round-trip
        Assert.True(ImpersonationHandoffTokens.TryValidateToken(TestSigningKey, token, "orbit", out var decoded));
        Assert.NotNull(decoded);
        Assert.Equal(targetId, decoded!.TargetUserId);
        Assert.Equal(sessionId, decoded.ImpersonationSessionId);

        // Wrong targetApp rejected
        Assert.False(ImpersonationHandoffTokens.TryValidateToken(TestSigningKey, token, "samsync", out _));

        // Tampered signature rejected
        var parts = token.Split('.');
        var tampered = $"{parts[0]}.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        Assert.False(ImpersonationHandoffTokens.TryValidateToken(TestSigningKey, tampered, "orbit", out _));

        // Expired token rejected
        var expiredPayload = validPayload with { ExpiresAtUnix = DateTimeOffset.UtcNow.AddSeconds(-10).ToUnixTimeSeconds() };
        var expiredToken = ImpersonationHandoffTokens.CreateToken(TestSigningKey, expiredPayload);
        Assert.False(ImpersonationHandoffTokens.TryValidateToken(TestSigningKey, expiredToken, "orbit", out _));
    }

    [Fact]
    public async Task Responses_CarrySecurityHeaders()
    {
        var res = await factory.CreateClient().GetAsync("/api/health");

        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", res.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", res.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("max-age=31536000", res.Headers.GetValues("Strict-Transport-Security").Single());
        Assert.True(res.Headers.Contains("Permissions-Policy"));
        Assert.Contains("frame-ancestors 'none'", res.Headers.GetValues("Content-Security-Policy").Single());
        Assert.False(res.Headers.Contains("Content-Security-Policy-Report-Only"));
    }

    [Fact]
    public async Task Health_returns_200_in_demo_mode()
    {
        var client = factory.CreateBrowserClient();
        var res = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Admin.Api", (string?)body!["service"]);
        Assert.Equal("demo", (string?)body["mode"]);
    }

    [Fact]
    public async Task Health_tells_anyone_but_an_Admin_only_that_it_answers()
    {
        var client = factory.CreateBrowserClient();
        client.DefaultRequestHeaders.Add("X-Demo-Role", "Consultant");
        var body = await client.GetFromJsonAsync<JsonObject>("/api/health");
        Assert.Equal(["status"], body!.Select(p => p.Key));
    }

    [Fact]
    public async Task Notification_outbox_needs_the_database_and_retry_says_so_in_demo_mode()
    {
        // Issue #28
        var client = factory.CreateBrowserClient();
        var body = await client.GetFromJsonAsync<JsonObject>("/api/notification-outbox");
        Assert.False((bool)body!["available"]!);
        var retry = await client.PostAsync($"/api/notification-outbox/{Guid.NewGuid()}/retry", null);
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Probes_answer_up_without_a_sign_in_not_the_console_page(string path)
    {
        // Issue #38: Container Apps calls these. Demo mode has no database, so ready is up too.
        var res = await factory.CreateClient().GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("up", await res.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api/users")]
    [InlineData("/api/api-clients")]
    [InlineData("/api/pages?app=samsync")]
    [InlineData("/api/connections")]
    [InlineData("/api/audit")]
    [InlineData("/api/retention")]
    [InlineData("/api/notification-outbox")]
    [InlineData("/api/server-monitor/status")]
    public async Task NonAdmin_role_receives_403_across_admin_endpoints(string path)
    {
        var client = factory.CreateBrowserClient();
        client.DefaultRequestHeaders.Add("X-Demo-Role", "Consultant");

        var res = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Automation_rule_create_defaults_actions_to_array_and_rejects_wrong_shapes()
    {
        var client = factory.CreateBrowserClient();

        var created = await client.PostAsJsonAsync("/api/automation/rules", new { name = "Default form rule", conditionsJson = "{}", actionsJson = "[]", scheduleIntervalMinutes = 60, isEnabled = true });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var createdBody = (await created.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("[]", (string?)createdBody["actionsJson"]);

        var omitted = await client.PostAsJsonAsync("/api/automation/rules", new { name = "No actions", scheduleIntervalMinutes = 60 });
        Assert.Equal(HttpStatusCode.OK, omitted.StatusCode);
        Assert.Equal("[]", (string?)(await omitted.Content.ReadFromJsonAsync<JsonObject>())!["actionsJson"]);

        foreach (var bad in new[] { "{}", "[1,", "\"text\"" })
        {
            var res = await client.PostAsJsonAsync("/api/automation/rules", new { name = "Bad", actionsJson = bad });
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        var badConditions = await client.PostAsJsonAsync("/api/automation/rules", new { name = "Bad", conditionsJson = "[]" });
        Assert.Equal(HttpStatusCode.BadRequest, badConditions.StatusCode);

        var id = (string?)createdBody["id"];
        var badUpdate = await client.PutAsJsonAsync($"/api/automation/rules/{id}", new { name = "Default form rule", actionsJson = "{}" });
        Assert.Equal(HttpStatusCode.BadRequest, badUpdate.StatusCode);
    }

    [Fact]
    public async Task User_sub_role_must_belong_to_the_team_and_round_trips()
    {
        var client = factory.CreateBrowserClient();
        object User(string email, string? team, string? subRole, string role = "Support") =>
            new { fullName = "Sub Role Test", email, role, teamName = team, subRole, isActive = true };

        var created = await client.PostAsJsonAsync("/api/users", User("subrole.ok@example.com", "SAM Technical", "support analyst"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var user = (await created.Content.ReadFromJsonAsync<JsonObject>())!["user"]!;
        Assert.Equal("Support Analyst", (string?)user["subRole"]);
        Assert.Equal("Support", (string?)user["role"]); // a sub-role doesn't change the permission role
        var id = (string?)user["id"];

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/users", User("subrole.bad1@example.com", "Delivery", "Consultant"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/users", User("subrole.bad2@example.com", null, "Consultant"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/users", User("subrole.bad3@example.com", "SAM Technical", "Architect"))).StatusCode);

        var updated = await client.PutAsJsonAsync($"/api/users/{id}", User("subrole.ok@example.com", "SAM Technical", "Consultant"));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("Consultant", (string?)(await updated.Content.ReadFromJsonAsync<JsonObject>())!["subRole"]);

        var cleared = await client.PutAsJsonAsync($"/api/users/{id}", User("subrole.ok@example.com", "SAM Technical", null));
        Assert.Equal("", (string?)(await cleared.Content.ReadFromJsonAsync<JsonObject>())!["subRole"]);

        var listed = (await client.GetFromJsonAsync<JsonArray>("/api/users"))!.First(u => (string?)u!["id"] == id)!;
        Assert.Equal("", (string?)listed["subRole"]);
    }

    // Issue #486: "Can be assigned to" is on unless an admin unticks it (owner decision), and it's saved and listed
    [Fact]
    public async Task Can_be_assigned_to_starts_on_and_round_trips()
    {
        var client = factory.CreateBrowserClient();
        var created = await client.PostAsJsonAsync("/api/users", new { fullName = "Assign Test", email = "assign.test@example.com", role = "Consultant", isActive = true });
        var user = (await created.Content.ReadFromJsonAsync<JsonObject>())!["user"]!;
        Assert.True((bool)user["canBeAssigned"]!);
        var id = (string?)user["id"];

        var updated = await client.PutAsJsonAsync($"/api/users/{id}", new { fullName = "Assign Test", email = "assign.test@example.com", role = "Consultant", isActive = true, canBeAssigned = false });
        Assert.False((bool)(await updated.Content.ReadFromJsonAsync<JsonObject>())!["canBeAssigned"]!);
        var listed = (await client.GetFromJsonAsync<JsonArray>("/api/users"))!.First(u => (string?)u!["id"] == id)!;
        Assert.False((bool)listed["canBeAssigned"]!);
    }

    [Fact]
    public async Task Users_crud_and_impersonation_handoff_round_trip()
    {
        var client = factory.CreateBrowserClient();

        // Create user
        var createRes = await client.PostAsJsonAsync("/api/users", new
        {
            fullName = "Test Admin Target",
            email = $"target.{Guid.NewGuid():N}@softcat.com",
            role = "Consultant",
            teamName = "SAM Delivery",
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var created = await createRes.Content.ReadFromJsonAsync<JsonObject>();
        var userId = (string?)created!["user"]!["id"];
        Assert.False(string.IsNullOrWhiteSpace(userId));
        Assert.False(string.IsNullOrWhiteSpace((string?)created["temporaryPassword"]));

        // Issue cross-app impersonation handoff for ORBIT
        var handoffRes = await client.PostAsJsonAsync("/api/users/impersonate/handoff", new
        {
            targetUserId = userId,
            targetApp = "orbit",
            reason = "Integration test check",
        });
        Assert.Equal(HttpStatusCode.OK, handoffRes.StatusCode);

        var handoff = await handoffRes.Content.ReadFromJsonAsync<JsonObject>();
        var launchUrl = (string?)handoff!["launchUrl"];
        // The token travels in the fragment, which browsers never send to a server
        Assert.Contains("/impersonate#token=", launchUrl);
        Assert.DoesNotContain("?", launchUrl);

        // Archive user
        var delRes = await client.DeleteAsync($"/api/users/{userId}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
    }

    [Fact]
    public async Task ApiClients_crud_and_rotate()
    {
        var client = factory.CreateBrowserClient();

        var createRes = await client.PostAsJsonAsync("/api/api-clients", new
        {
            name = "ORBIT & SAMSync Automation Client",
            description = "Integration test client",
            permissions = new Dictionary<string, string>
            {
                ["releases"] = "write",
                ["accounts"] = "read",
                ["accounts_retire"] = "read",
                ["pages"] = "admin",
            },
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var created = await createRes.Content.ReadFromJsonAsync<JsonObject>();
        var id = (string?)created!["client"]!["id"];
        Assert.StartsWith("sam_cli_", (string?)created["clientId"]);
        Assert.StartsWith("sam_sec_", (string?)created["clientSecret"]);

        var scopes = created["client"]!["scopes"]!.AsArray().Select(s => (string?)s).ToList();
        Assert.Contains("releases:write", scopes);
        Assert.Contains("accounts:retire", scopes);
        Assert.Contains("pages:delete", scopes);

        // Rotate secret
        var rotateRes = await client.PostAsync($"/api/api-clients/{id}/rotate", null);
        Assert.Equal(HttpStatusCode.OK, rotateRes.StatusCode);
        var rotated = await rotateRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.NotEqual((string?)created["clientSecret"], (string?)rotated!["clientSecret"]);

        // Delete
        var delRes = await client.DeleteAsync($"/api/api-clients/{id}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
    }

    [Fact]
    public void Stored_permissions_with_retired_scopes_are_ignored()
    {
        // Clients saved before db/059 may still hold orbit_campaigns / orbit_engagement, and before #350 the other orbit_* keys.
        var perms = UnifiedApiPermissionCatalog.DeserializePermissions(
            """{"orbit_campaigns":"admin","orbit_engagement":"write","orbit_signals":"write","accounts":"read"}""");

        Assert.Equal(new Dictionary<string, string> { ["accounts"] = "read" }, perms);
        Assert.Equal(["accounts:read"], UnifiedApiPermissionCatalog.ExpandScopes(perms));
    }

    [Fact]
    public async Task PageStudio_supports_both_samsync_and_orbit()
    {
        var client = factory.CreateBrowserClient();

        foreach (var appKey in new[] { "samsync", "orbit" })
        {
            var putRes = await client.PutAsJsonAsync("/api/pages/overrides", new
            {
                appKey,
                routePath = "/",
                title = $"{appKey.ToUpperInvariant()} Custom Title",
                description = "Updated from test",
                customHtml = "<p>Banner</p>",
            });
            Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

            var getRes = await client.GetFromJsonAsync<JsonObject>($"/api/pages?app={appKey}");
            Assert.Equal($"{appKey.ToUpperInvariant()} Custom Title", (string?)getRes!["overrides"]!["/"]!["title"]);

            var cpRes = await client.PostAsJsonAsync("/api/pages/custom", new
            {
                appKey,
                slug = $"test-page-{appKey}",
                title = "Custom Test",
                description = "Desc",
                htmlContent = "<div>Hello</div>",
            });
            Assert.Equal(HttpStatusCode.OK, cpRes.StatusCode);

            var delCp = await client.DeleteAsync($"/api/pages/custom/{appKey}/test-page-{appKey}");
            Assert.Equal(HttpStatusCode.NoContent, delCp.StatusCode);
        }
    }

    [Fact]
    public async Task PageStudio_round_trips_layoutJson_and_lists_estate_health()
    {
        var client = factory.CreateBrowserClient();
        const string layoutJson = "{\"version\":1,\"columns\":2,\"density\":\"compact\",\"widgets\":[{\"id\":\"w-1\",\"title\":\"Platform Mix\",\"visualType\":\"donut\",\"dataset\":\"accounts\",\"groupBy\":\"platform\",\"aggregation\":\"count\",\"span\":6}]}";

        var badPut = await client.PutAsJsonAsync("/api/pages/overrides", new
        {
            appKey = "samsync",
            routePath = "/estate-health",
            title = "Estate Health",
            description = "Desc",
            customHtml = "",
            layoutJson = "not-valid-json",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badPut.StatusCode);

        var putRes = await client.PutAsJsonAsync("/api/pages/overrides", new
        {
            appKey = "samsync",
            routePath = "/estate-health",
            title = "Estate Health",
            description = "Combined health",
            customHtml = "",
            layoutJson,
        });
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

        var cpRes = await client.PostAsJsonAsync("/api/pages/custom", new
        {
            appKey = "samsync",
            slug = "layout-test-page",
            title = "Layout Test Page",
            description = "Custom charts",
            htmlContent = "<p>Intro</p>",
            layoutJson,
        });
        Assert.Equal(HttpStatusCode.OK, cpRes.StatusCode);

        var getRes = (await client.GetFromJsonAsync<JsonObject>("/api/pages?app=samsync"))!;
        var routes = getRes["builtInRoutes"]!.AsArray();
        Assert.Contains(routes, r => (string?)r?["routePath"] == "/estate-health");
        Assert.Equal(layoutJson, (string?)getRes["overrides"]!["/estate-health"]!["layoutJson"]);

        var customPages = getRes["customPages"]!.AsArray();
        var savedCustom = customPages.FirstOrDefault(p => (string?)p?["slug"] == "layout-test-page");
        Assert.NotNull(savedCustom);
        Assert.Equal(layoutJson, (string?)savedCustom!["layoutJson"]);

        var delCp = await client.DeleteAsync("/api/pages/custom/samsync/layout-test-page");
        Assert.Equal(HttpStatusCode.NoContent, delCp.StatusCode);
    }

    [Fact]
    public async Task Connections_and_Audit_round_trip()
    {
        var client = factory.CreateBrowserClient();

        // Reject secret ref containing spaces
        var badRes = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = "SnowAtlas",
            displayName = "Bad Secret Ref",
            baseUrl = "https://eu.snowsoftware.io/api",
            authMode = "OAuthClientCredentials",
            keyVaultSecretRef = "not a secret ref",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);

        var createRes = await client.PostAsJsonAsync("/api/connections", new
        {
            accountId = DemoCustomer,
            platformType = "SnowAtlas",
            displayName = "Test Snow Atlas",
            baseUrl = "https://westeurope.snowsoftware.io",
            tenantOrSiteKey = "test-tenant",
            authMode = "OAuthClientCredentials",
            keyVaultSecretRef = "kv-test-snow-atlas",
            isSpeShared = false,
            isEnabled = true,
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<JsonObject>();
        var connId = (string?)created!["id"];

        var toggleRes = await client.PostAsync($"/api/connections/{connId}/toggle", null);
        Assert.Equal(HttpStatusCode.OK, toggleRes.StatusCode);

        var auditRes = await client.GetFromJsonAsync<JsonObject>("/api/audit?sourceApp=admin&limit=20");
        Assert.True((int?)auditRes!["total"] >= 1);

        var delRes = await client.DeleteAsync($"/api/connections/{connId}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
    }

    [Fact]
    public async Task A_connection_of_a_retired_platform_is_listed_and_can_be_switched_off_and_archived()
    {
        var client = factory.CreateBrowserClient();
        var id = Guid.NewGuid();
        var store = factory.Services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot)
        {
            store.Connections.Add(new SharedPlatformConnection
            {
                Id = id, PlatformType = "FlexeraDocs", ConnectionName = "Old release notes", BaseUrl = "https://docs.flexera.com",
                AuthMode = "None", IsEnabled = true,
            });
        }

        var listed = await client.GetFromJsonAsync<JsonObject>("/api/connections");
        Assert.Contains(listed!["connections"]!.AsArray(), c => (string?)c!["id"] == id.ToString());
        Assert.DoesNotContain("FlexeraDocs", listed["platformTypes"]!.AsArray().Select(n => (string?)n));

        var toggled = await client.PostAsync($"/api/connections/{id}/toggle", null);
        Assert.Equal(HttpStatusCode.OK, toggled.StatusCode);
        Assert.False((bool?)(await toggled.Content.ReadFromJsonAsync<JsonObject>())!["isEnabled"]);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/connections/{id}")).StatusCode);
    }

    [Theory]
    [InlineData("FlexeraCCO", "https://api.flexera.eu", "OAuthClientCredentials")]
    [InlineData("Xensam", "https://customerapi.xupervisor.com:444", "BasicApiKey")]
    public async Task Connections_accept_CCO_and_Xensam(string platformType, string baseUrl, string authMode)
    {
        var client = factory.CreateBrowserClient();
        var createRes = await client.PostAsJsonAsync("/api/connections", new { accountId = DemoCustomer, platformType, displayName = $"{platformType} test", baseUrl, authMode, isEnabled = true });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(platformType, (string?)created!["platformType"]);

        var delRes = await client.DeleteAsync($"/api/connections/{(string?)created["id"]}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
    }

    [Fact]
    public async Task Connections_write_only_credentials_preserve_on_metadata_put_and_never_leak_secrets()
    {
        var client = factory.CreateBrowserClient();
        const string rawBearer = "super-secret-flexera-token-9876";
        const string rotatedSecret = "rotated-secret-value-new9";

        // Create FlexeraOne connection with BearerToken credentials
        var createRes = await client.PostAsJsonAsync("/api/connections", new
        {
            accountId = DemoCustomer,
            platformType = "FlexeraOne",
            displayName = "Flexera One Prod",
            baseUrl = "https://api.flexera.com/fnms/v1",
            tenantOrSiteKey = "flex-org-42",
            authMode = "BearerToken",
            rateLimitRpm = 120,
            isSpeShared = false,
            isEnabled = true,
            credentials = new
            {
                clientId = "flex-client-01",
                bearerToken = rawBearer,
            }
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var createdRaw = await createRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rawBearer, createdRaw, StringComparison.Ordinal);

        var created = JsonNode.Parse(createdRaw)!.AsObject();
        var connId = (string?)created["id"];
        Assert.False(string.IsNullOrWhiteSpace(connId));
        Assert.Equal("FlexeraOne", (string?)created["platformType"]);
        Assert.Equal("BearerToken", (string?)created["authMode"]);
        Assert.Equal(120, (int?)created["rateLimitRpm"]);
        Assert.True((bool?)created["hasCredentials"]);
        Assert.Equal("flex-client-01", (string?)created["clientIdDisplay"]);
        Assert.Equal("••••9876", (string?)created["secretHint"]);

        // Metadata-only PUT (omitting credentials) must preserve stored credentials
        var putMetaRes = await client.PutAsJsonAsync($"/api/connections/{connId}", new
        {
            accountId = DemoCustomer,
            platformType = "FlexeraOne",
            displayName = "Flexera One Prod Renamed",
            baseUrl = "https://api.flexera.com/fnms/v1",
            tenantOrSiteKey = "flex-org-42",
            authMode = "BearerToken",
            rateLimitRpm = 150,
            isSpeShared = false,
            isEnabled = true,
        });
        Assert.Equal(HttpStatusCode.OK, putMetaRes.StatusCode);
        var updatedMeta = await putMetaRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)updatedMeta!["hasCredentials"]);
        Assert.Equal("flex-client-01", (string?)updatedMeta["clientIdDisplay"]);
        Assert.Equal("••••9876", (string?)updatedMeta["secretHint"]);
        Assert.Equal(150, (int?)updatedMeta["rateLimitRpm"]);

        // Metadata PUT with empty credential fields must also preserve stored credentials
        var putBlankCredsRes = await client.PutAsJsonAsync($"/api/connections/{connId}", new
        {
            accountId = DemoCustomer,
            platformType = "FlexeraOne",
            displayName = "Flexera One Prod Renamed",
            baseUrl = "https://api.flexera.com/fnms/v1",
            authMode = "BearerToken",
            credentials = new
            {
                clientId = "",
                bearerToken = "   ",
            }
        });
        Assert.Equal(HttpStatusCode.OK, putBlankCredsRes.StatusCode);
        var afterBlankPut = await putBlankCredsRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)afterBlankPut!["hasCredentials"]);
        Assert.Equal("••••9876", (string?)afterBlankPut["secretHint"]);

        // Rotate credentials via PUT /credentials
        var putCredsRes = await client.PutAsJsonAsync($"/api/connections/{connId}/credentials", new
        {
            clientId = "flex-client-02",
            clientSecret = rotatedSecret,
            tokenUrl = "https://login.flexera.com/oauth/token",
            scope = "inventory.read",
        });
        Assert.Equal(HttpStatusCode.OK, putCredsRes.StatusCode);
        var credsRaw = await putCredsRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(rotatedSecret, credsRaw, StringComparison.Ordinal);

        var afterCredsUpdate = JsonNode.Parse(credsRaw)!.AsObject();
        Assert.True((bool?)afterCredsUpdate["hasCredentials"]);
        Assert.Equal("flex-client-02", (string?)afterCredsUpdate["clientIdDisplay"]);
        Assert.Equal("••••new9", (string?)afterCredsUpdate["secretHint"]);

        // Audit log must never contain raw secrets
        var auditRaw = await client.GetStringAsync("/api/audit?sourceApp=admin&limit=25");
        Assert.DoesNotContain(rawBearer, auditRaw, StringComparison.Ordinal);
        Assert.DoesNotContain(rotatedSecret, auditRaw, StringComparison.Ordinal);

        // Delete credentials
        var delCredsRes = await client.DeleteAsync($"/api/connections/{connId}/credentials");
        Assert.Equal(HttpStatusCode.OK, delCredsRes.StatusCode);
        var afterDelCreds = await delCredsRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.False((bool?)afterDelCreds!["hasCredentials"]);
        Assert.Null(afterDelCreds["clientIdDisplay"]);
        Assert.Null(afterDelCreds["secretHint"]);

        // Clean up
        var delRes = await client.DeleteAsync($"/api/connections/{connId}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
    }

    [Fact]
    public async Task Connections_supports_CustomRest_legacy_Basic_and_keyVaultSecretRef_validation()
    {
        var client = factory.CreateBrowserClient();

        // Invalid keyVaultSecretRef containing underscore or invalid chars rejected
        var invalidRefRes = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = "CustomRest",
            displayName = "Bad Ref",
            baseUrl = "https://custom.example.com/api",
            authMode = "Basic",
            keyVaultSecretRef = "bad_secret_ref!",
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRefRes.StatusCode);

        // BaseUrl with embedded UserInfo must be rejected with 400 BadRequest
        var userInfoPostRes = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = "CustomRest",
            displayName = "UserInfo Rejected",
            baseUrl = "https://user:pass@custom.example.com/api",
            authMode = "BasicApiKey",
        });
        Assert.Equal(HttpStatusCode.BadRequest, userInfoPostRes.StatusCode);

        var createRes = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = "CustomRest",
            displayName = "Custom Inventory REST",
            baseUrl = "https://custom.example.com/api?api_key=leak-check-123",
            authMode = "Basic",
            keyVaultSecretRef = "kv-custom-01",
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("CustomRest", (string?)created!["platformType"]);
        Assert.Equal("BasicApiKey", (string?)created["authMode"]);

        var connId = (string?)created["id"];

        // PUT with embedded UserInfo must also be rejected with 400 BadRequest
        var userInfoPutRes = await client.PutAsJsonAsync($"/api/connections/{connId}", new
        {
            platformType = "CustomRest",
            displayName = "Custom Inventory REST",
            baseUrl = "https://admin:secret@custom.example.com/api",
            authMode = "BasicApiKey",
        });
        Assert.Equal(HttpStatusCode.BadRequest, userInfoPutRes.StatusCode);

        // Audit log must scrub query-string secrets from BaseUrl
        var auditRaw = await client.GetStringAsync("/api/audit?sourceApp=admin&limit=25");
        Assert.DoesNotContain("leak-check-123", auditRaw, StringComparison.Ordinal);

        var delRes = await client.DeleteAsync($"/api/connections/{connId}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
    }

    [Fact]
    public async Task Connections_delete_archives_and_keeps_the_data_and_sign_in()
    {
        var client = factory.CreateBrowserClient();
        var createRes = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = "ServiceNow",
            displayName = "Archive me",
            baseUrl = "https://archive.service-now.com",
            authMode = "BearerToken",
            isEnabled = true,
            credentials = new { bearerToken = "kept-token-123456" },
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var connId = Guid.Parse((string)(await createRes.Content.ReadFromJsonAsync<JsonObject>())!["id"]!);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/connections/{connId}/datasets",
            new { datasetKey = "cases", pollingIntervalMinutes = 60, isEnabled = true })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/connections/{connId}")).StatusCode);

        Assert.DoesNotContain(connId.ToString(), await client.GetStringAsync("/api/connections"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/connections/{connId}")).StatusCode);
        var store = factory.Services.GetRequiredService<Admin.Api.Data.AdminInMemoryStore>();
        var kept = store.Connections.Single(c => c.Id == connId);
        Assert.NotNull(kept.ArchivedAt);
        Assert.False(kept.IsEnabled);
        Assert.Contains(store.ConnectionDatasets, d => d.ConnectionId == connId);
        using var scope = factory.Services.CreateScope();
        Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>().GetAsync(connId, kept.KeyVaultSecretRef));
    }

    // Adding ServiceNow cases to read them must not turn on write-back: only an explicit "Bidirectional" does
    [Theory]
    [InlineData(null, "Inbound")]
    [InlineData("Inbound", "Inbound")]
    [InlineData("Outbound", "Inbound")]
    [InlineData("Bidirectional", "Bidirectional")]
    public async Task Connections_two_way_dataset_is_read_only_unless_write_back_is_asked_for(string? asked, string expected)
    {
        var client = factory.CreateBrowserClient();
        var createRes = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = "ServiceNow",
            displayName = $"Read-only ServiceNow {Guid.NewGuid():N}",
            baseUrl = "https://example.service-now.com",
            authMode = "OAuthClientCredentials",
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var connId = (string?)(await createRes.Content.ReadFromJsonAsync<JsonObject>())!["id"];

        var dsCreateRes = await client.PostAsJsonAsync($"/api/connections/{connId}/datasets", new
        {
            datasetKey = "cases",
            direction = asked,
            pollingIntervalMinutes = 60,
            isEnabled = true,
        });
        Assert.Equal(HttpStatusCode.Created, dsCreateRes.StatusCode);
        var dsObj = await dsCreateRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(expected, (string?)dsObj!["direction"]);

        await client.DeleteAsync($"/api/connections/{connId}");
    }

    [Fact]
    public async Task Connections_demo_control_plane_endpoints_catalog_datasets_tests_and_outbound_retry()
    {
        var client = factory.CreateBrowserClient();

        // Catalog returns fixed mappings
        var catalogRes = await client.GetFromJsonAsync<JsonObject>("/api/connections/catalog?platformType=ServiceNow");
        var catDatasets = catalogRes!["datasets"]!.AsArray();
        Assert.True(catDatasets.Count >= 3);

        // Create a SnowAtlas connection
        var createRes = await client.PostAsJsonAsync("/api/connections", new
        {
            accountId = DemoCustomer,
            platformType = "SnowAtlas",
            displayName = "Demo Control Plane Atlas",
            baseUrl = "https://westeurope.snowsoftware.io",
            tenantOrSiteKey = "t-demo",
            authMode = "OAuthClientCredentials",
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var connId = (string?)(await createRes.Content.ReadFromJsonAsync<JsonObject>())!["id"];

        // Create dataset for connection
        var dsCreateRes = await client.PostAsJsonAsync($"/api/connections/{connId}/datasets", new
        {
            datasetKey = "technical_health",
            pollingIntervalMinutes = 30,
            isEnabled = true,
            selectedFields = new[] { "total", "reporting", "old90" },
        });
        Assert.Equal(HttpStatusCode.Created, dsCreateRes.StatusCode);
        var dsObj = await dsCreateRes.Content.ReadFromJsonAsync<JsonObject>();
        var dsId = (string?)dsObj!["id"];
        Assert.Equal("orbit", (string?)dsObj["targetSchema"]);
        Assert.Equal("platform_checks", (string?)dsObj["targetTable"]);

        // Poll single dataset & connection
        var dsPollRes = await client.PostAsync($"/api/connections/datasets/{dsId}/poll", null);
        Assert.Equal(HttpStatusCode.OK, dsPollRes.StatusCode);

        var connPollRes = await client.PostAsync($"/api/connections/{connId}/poll", null);
        Assert.Equal(HttpStatusCode.OK, connPollRes.StatusCode);

        // Force Test, Test Draft, Test All, Reset Circuit
        var forceTestRes = await client.PostAsync($"/api/connections/{connId}/test", null);
        Assert.Equal(HttpStatusCode.OK, forceTestRes.StatusCode);
        var forceTestBody = await forceTestRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((bool?)forceTestBody!["succeeded"]);

        var testDraftRes = await client.PostAsJsonAsync("/api/connections/test-draft", new
        {
            connectionId = connId,
            platformType = "SnowAtlas",
            baseUrl = "https://westeurope.snowsoftware.io",
            tenantOrSiteKey = "t-demo",
            authMode = "OAuthClientCredentials",
        });
        Assert.Equal(HttpStatusCode.OK, testDraftRes.StatusCode);

        var testAllRes = await client.PostAsJsonAsync("/api/connections/test-all", new { includeDisabled = false });
        Assert.Equal(HttpStatusCode.OK, testAllRes.StatusCode);
        var testAllBody = await testAllRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((int?)testAllBody!["total"] >= 1);

        var resetRes = await client.PostAsync($"/api/connections/{connId}/reset-circuit", null);
        Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);

        // Test logs populated
        var logsRes = await client.GetFromJsonAsync<JsonObject>($"/api/connections/test-logs?connectionId={connId}&limit=10");
        Assert.True(logsRes!["logs"]!.AsArray().Count >= 2);

        // Outbound jobs list, retry DeadLetter job, and process queue
        var jobsRes = await client.GetFromJsonAsync<JsonObject>("/api/connections/outbound-jobs?status=DeadLetter");
        var deadJobs = jobsRes!["jobs"]!.AsArray();
        Assert.NotEmpty(deadJobs);
        var deadJobId = (string?)deadJobs[0]!["id"];

        var retryRes = await client.PostAsync($"/api/connections/outbound-jobs/{deadJobId}/retry", null);
        Assert.Equal(HttpStatusCode.OK, retryRes.StatusCode);
        var retried = await retryRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Pending", (string?)retried!["status"]);

        var processRes = await client.PostAsJsonAsync("/api/connections/outbound-jobs/process", new { batchSize = 10 });
        Assert.Equal(HttpStatusCode.OK, processRes.StatusCode);
        var processed = await processRes.Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((int?)processed!["succeededCount"] >= 1);

        // Delete dataset and connection
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/connections/datasets/{dsId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/connections/{connId}")).StatusCode);
    }

    [Fact]
    public async Task ServiceNow_codes_are_saved_and_shown_on_the_not_sent_list()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        (await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@softcat.com", password = "Password123!" })).EnsureSuccessStatusCode();

        var saved = await client.PutAsJsonAsync("/api/servicenow-codes", new { mappings = new[] { new { field = "state", label = "New", code = "1" } } });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var listed = await client.GetFromJsonAsync<JsonObject>("/api/servicenow-codes");
        Assert.Equal("1", (string?)Assert.Single(listed!["mappings"]!.AsArray())!["code"]);

        foreach (var bad in new[] { new[] { new { field = "owner", label = "a", code = "1" } }, [new { field = "state", label = "New", code = " " }] })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/servicenow-codes", new { mappings = bad })).StatusCode);

        var (json, unmapped) = SamSyncOrbit.SharedData.Messaging.ServiceNowCodes.Apply(
            """{"state":"new","category":"User access","priority":"3"}""",
            [new() { Field = "state", Label = "New", Code = "1" }]);
        Assert.Contains("\"state\":\"1\"", json);
        Assert.Equal(["category: User access"], unmapped);
    }

    [Fact]
    public async Task Connections_postgres_mode_without_auto_engine_returns_503_for_proxy_endpoints()
    {
        await using var pgFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(
                "ConnectionStrings:Default",
                "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTO_ENGINE_URL", "");
            builder.UseSetting("AUTH_SIGNING_KEY", TestSigningKey);

            builder.ConfigureTestServices(services =>
            {
                // Replace SignedCookieAuth handler with a test admin auth handler
                services.ReadsLive();
                services.AddTransient<TestAdminAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(opts =>
                {
                    if (opts.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme))
                    {
                        scheme.HandlerType = typeof(TestAdminAuthHandler);
                    }
                });
            });
        });

        var client = pgFactory.CreateBrowserClient();
        var dummyId = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsync($"/api/connections/{dummyId}/test", null)).StatusCode);

        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsJsonAsync("/api/connections/test-draft", new
            {
                platformType = "SnowAtlas",
                baseUrl = "https://westeurope.snowsoftware.io",
                tenantOrSiteKey = "t-demo",
            })).StatusCode);

        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsJsonAsync("/api/connections/test-all", new { includeDisabled = false })).StatusCode);

        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsync($"/api/connections/{dummyId}/poll", null)).StatusCode);

        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsync($"/api/connections/datasets/{dummyId}/poll", null)).StatusCode);

        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsJsonAsync("/api/connections/outbound-jobs/process", new { batchSize = 10 })).StatusCode);
    }

    [Fact]
    public async Task Connections_forwards_test_testDraft_and_testAll_to_auto_engine_with_internal_key()
    {
        var recordedRequests = new List<(HttpMethod Method, string Path, string? InternalKey, string Body)>();
        var handler = new MockAutoEngineMessageHandler(req =>
        {
            var internalKey = req.Headers.TryGetValues("X-Internal-Key", out var vals) ? vals.FirstOrDefault() : null;
            var body = req.Content is null ? string.Empty : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            recordedRequests.Add((req.Method, req.RequestUri!.PathAndQuery, internalKey, body));

            object payload = req.RequestUri.AbsolutePath switch
            {
                "/api/connectors/test-all" => new
                {
                    total = 2,
                    succeeded = 2,
                    failed = 0,
                    blocked = 0,
                    testedAt = DateTimeOffset.UtcNow,
                    results = Array.Empty<object>(),
                },
                _ => new
                {
                    connectionId = Guid.Empty,
                    platformType = "ServiceNow",
                    connectionName = "Mocked Engine",
                    testMode = req.RequestUri.AbsolutePath.EndsWith("test-draft") ? "Draft" : "Saved",
                    succeeded = true,
                    status = "Succeeded",
                    httpStatusCode = 200,
                    latencyMs = 42,
                    message = "Proxied OK",
                    blockedBySsrf = false,
                    rateLimited = false,
                    circuitState = "Closed",
                    consecutiveFailures = 0,
                    testedAt = DateTimeOffset.UtcNow,
                }
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
        });

        await using var proxyFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AUTO_ENGINE_URL"] = "https://auto-engine.test",
                    ["INTERNAL_SERVICE_KEY"] = "internal-secret-123",
                });
            });

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new SingleHandlerHttpClientFactory(handler));
            });
        });

        var client = proxyFactory.CreateBrowserClient();
        var targetId = Guid.Parse("50000000-0000-0000-0000-000000000002");

        var testRes = await client.PostAsync($"/api/connections/{targetId}/test", null);
        Assert.Equal(HttpStatusCode.OK, testRes.StatusCode);

        var draftRes = await client.PostAsJsonAsync("/api/connections/test-draft", new
        {
            platformType = "ServiceNow",
            baseUrl = "https://example.service-now.com",
            authMode = "BearerToken",
            credentials = new { bearerToken = "draft-secret-xyz" },
        });
        Assert.Equal(HttpStatusCode.OK, draftRes.StatusCode);

        var allRes = await client.PostAsJsonAsync("/api/connections/test-all", new { includeDisabled = true });
        Assert.Equal(HttpStatusCode.OK, allRes.StatusCode);

        Assert.Equal(3, recordedRequests.Count);
        Assert.All(recordedRequests, r => Assert.Equal("internal-secret-123", r.InternalKey));
        Assert.Equal($"/api/connectors/{targetId}/test", recordedRequests[0].Path);
        Assert.Equal("/api/connectors/test-draft", recordedRequests[1].Path);
        Assert.Contains("draft-secret-xyz", recordedRequests[1].Body);
        Assert.Equal("/api/connectors/test-all", recordedRequests[2].Path);
    }

    private sealed class TestAdminAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()),
                new Claim(ClaimTypes.Name, "Test Admin"),
                new Claim(ClaimTypes.Email, "admin@softcat.com"),
                new Claim(ClaimTypes.Role, "Admin"),
            };
            var identity = new ClaimsIdentity(claims, AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }

    private sealed class MockAutoEngineMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class SingleHandlerHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
