using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using SamSyncOrbit.SharedData.Auth;
using Xunit;

namespace Admin.Api.Tests;

public sealed class AdminApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string TestSigningKey = "test-signing-key-at-least-32-chars-0123456789";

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
    public async Task Health_returns_200_in_demo_mode()
    {
        var client = factory.CreateClient();
        var res = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Admin.Api", (string?)body!["service"]);
        Assert.Equal("demo", (string?)body["mode"]);
    }

    [Theory]
    [InlineData("/api/users")]
    [InlineData("/api/api-clients")]
    [InlineData("/api/pages?app=samsync")]
    [InlineData("/api/connections")]
    [InlineData("/api/audit")]
    public async Task NonAdmin_role_receives_403_across_admin_endpoints(string path)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Demo-Role", "Consultant");

        var res = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Users_crud_and_impersonation_handoff_round_trip()
    {
        var client = factory.CreateClient();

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
        Assert.Contains("/api/auth/impersonate/consume?token=", launchUrl);

        // Archive user
        var delRes = await client.DeleteAsync($"/api/users/{userId}");
        Assert.Equal(HttpStatusCode.OK, delRes.StatusCode);
    }

    [Fact]
    public async Task ApiClients_crud_and_rotate_with_orbit_scopes()
    {
        var client = factory.CreateClient();

        var createRes = await client.PostAsJsonAsync("/api/api-clients", new
        {
            name = "ORBIT & SAMSync Automation Client",
            description = "Integration test client",
            permissions = new Dictionary<string, string>
            {
                ["accounts"] = "read",
                ["orbit_signals"] = "write",
                ["orbit_campaigns"] = "admin",
            },
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var created = await createRes.Content.ReadFromJsonAsync<JsonObject>();
        var id = (string?)created!["client"]!["id"];
        Assert.StartsWith("sam_cli_", (string?)created["clientId"]);
        Assert.StartsWith("sam_sec_", (string?)created["clientSecret"]);

        var scopes = created["client"]!["scopes"]!.AsArray().Select(s => (string?)s).ToList();
        Assert.Contains("orbit_signals:write", scopes);
        Assert.Contains("orbit_campaigns:delete", scopes);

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
    public async Task PageStudio_supports_both_samsync_and_orbit()
    {
        var client = factory.CreateClient();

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
    public async Task Connections_and_Audit_round_trip()
    {
        var client = factory.CreateClient();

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
            platformType = "SnowAtlas",
            displayName = "Test Snow Atlas",
            baseUrl = "https://eu.snowsoftware.io/api",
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
}
